using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Coordina preparación durable, CAE homologación y commit local recuperable sin una transacción abierta durante HTTP.</summary>
public sealed class CargaComprobantesEmisionService(CargaComprobantesPlanificador planner,
    CargaComprobantesGrabador writer, CargaComprobantesElectronicaEmisor electronica,
    IArcaConfigService config, IAppEventService events)
{
    public async Task<CargaComprobantesPlanGrabacion> ValidarAsync(SqlConnection cn, CargaComprobantesContexto ctx,
        int origenId, int talonario, IReadOnlyList<CargaComprobantesCantidad> cantidades, CancellationToken ct,
        CargaComprobantesDirecta? directa = null)
    {
        var hoy = await cn.ExecuteScalarAsync<DateTime>(new CommandDefinition("SELECT CONVERT(date,GETDATE());", cancellationToken: ct));
        var fecha = directa?.Fecha?.Date ?? hoy.Date;
        var plan = await planner.CrearAsync(cn, ctx, origenId, talonario, cantidades, fecha, ct, directa: directa);
        // WSFE (concepto productos) acepta CbteFch entre N-5 y N+5 días; proformas, presupuestos, pedidos, remitos y facturas manuales no van a ARCA.
        if (directa?.Fecha is not null && plan.UsaArca && Math.Abs((fecha - hoy.Date).TotalDays) > 5)
            throw new CargaComprobantesReglaException($"La fecha de un comprobante electrónico puede ser hasta 5 días antes o después de hoy ({hoy:dd/MM/yyyy}).");
        // Período de ventas cerrado (CIERREVENTAS, Libro de IVA): el trigger de MV_ASIENTOS rechazaría el asiento.
        // Solo los electrónicos van al libro de IVA (proformas, presupuestos, pedidos y remitos no).
        if (plan.EsElectronico && await LibroIvaService.LeerCierreAsync(cn, ct) is { } cierre && fecha.Date <= cierre)
            throw new CargaComprobantesReglaException($"Las ventas están cerradas hasta el {cierre:dd/MM/yyyy} (Libro de IVA presentado): usá una fecha posterior. No se pidió CAE.");
        // ARCA no autoriza un comprobante con fecha anterior al último del mismo tipo y punto de venta
        // (también los emitidos desde Alfa Gestión de escritorio): se avisa antes de pedir CAE.
        if (plan.UsaArca && fecha.Date < hoy.Date)
        {
            var ultima = await cn.ExecuteScalarAsync<DateTime?>(new CommandDefinition("""
                SELECT MAX(FECHA) FROM dbo.V_MV_CPTE
                WHERE LTRIM(RTRIM(TC))=@Tc AND SUCURSAL=@Sucursal AND LETRA=@Letra AND ISNULL(ANULADA,0)=0;
                """, new { plan.Tc, Sucursal = plan.PuntoVenta.ToString("0000"), plan.Letra }, cancellationToken: ct));
            if (ultima?.Date > fecha.Date)
                throw new CargaComprobantesReglaException($"La fecha {fecha:dd/MM/yyyy} es anterior al último {plan.Tc} {plan.Letra} del punto de venta {plan.PuntoVenta:0000} ({ultima:dd/MM/yyyy}); ARCA no la acepta. Usá una fecha igual o posterior.");
        }
        // Proformas, presupuestos, pedidos, remitos y facturas manuales no van a ARCA: no necesitan certificado ni emisor.
        if (!plan.UsaArca)
        {
            await EnsayarAsync(cn, ctx, plan, fecha, ct);
            plan.HuellaDatos = plan.Huella;
            plan.CuitEmisor = "";
            return plan;
        }
        ArcaEmisorConfig? emisorLeido;
        try { emisorLeido = await config.ResolveEmisorAsync(cn, plan.UnidadNegocio, ct); }
        catch (InvalidOperationException ex) { throw new CargaComprobantesReglaException(ex.Message); }
        var emisor = emisorLeido ?? throw new CargaComprobantesReglaException("Falta configurar el emisor electrónico (Configuración General > Ventas > Facturación electrónica).");
        // Validar/vista previa: ensayo revertido, no exige la emisión real habilitada (sí al pedir CAE o grabar).
        CargaComprobantesElectronicaVerificador.ValidarAmbiente(emisor, plan.PuntoVenta, exigirEmisionHabilitada: false);
        plan.AmbienteArca = emisor.Ambiente == ArcaAmbiente.Produccion ? ArcaModoEmision.Produccion : ArcaModoEmision.Homologacion;
        // La factura C la emite un monotributista (talonario solo C); la condición global CONDIVA no refleja cada unidad.
        if (plan.EsElectronico && emisor.CondicionIvaPropiaCodigo.Trim() != "1" && plan.Letra != "C")
            throw new CargaComprobantesReglaException("Este circuito inicial requiere un emisor responsable inscripto.");
        if (plan.EsElectronico && plan.Asociado is { } asociado && asociado.Cuit != emisor.Cuit)
            throw new CargaComprobantesReglaException("El emisor de la nota no coincide con el emisor de la factura asociada.");
        await EnsayarAsync(cn, ctx, plan, fecha, ct);
        plan.HuellaDatos = plan.Huella;
        plan.CuitEmisor = emisor.Cuit;
        plan.Huella = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            $"{plan.HuellaDatos}|{emisor.Cuit}|{emisor.PuntoVentaElectronico}|{emisor.CondicionIvaPropiaCodigo}|{emisor.Ambiente}|{emisor.WsaaUrl}|{emisor.WsfeUrl}")));
        return plan;
    }

    /// <summary>Ensayo de efectos reales, siempre revertido ANTES de solicitar CAE o numerar.
    /// Detecta cierres, cuentas, stock y rechazos de triggers sin consumir el documento.</summary>
    private async Task EnsayarAsync(SqlConnection cn, CargaComprobantesContexto ctx, CargaComprobantesPlanGrabacion plan, DateTime fecha, CancellationToken ct)
    {
        using var tx = cn.BeginTransaction(System.Data.IsolationLevel.Serializable);
        try { await writer.GrabarAsync(cn, tx, ctx, plan, Guid.NewGuid(), 99999998, "00000000000000", fecha, ct); }
        catch (SqlException ex) { throw new CargaComprobantesReglaException(CargaComprobantesErroresSql.Explicar(ex)); }
        finally { if (tx.Connection is not null) tx.Rollback(); }
    }

    /// <summary>Número ficticio que lleva la vista previa (se reemplaza en el documento).</summary>
    public const long NumeroVistaPrevia = 99999998;

    /// <summary>
    /// Vista previa impresa: valida, graba el comprobante en una transacción, lo arma con
    /// <paramref name="armarDocumento"/> leyendo esa misma transacción y revierte todo. Sin CAE ni efectos.
    /// </summary>
    public async Task<(CargaComprobantesPlanGrabacion Plan, DocumentRenderResult Documento)> PrevisualizarAsync(SqlConnection cn,
        CargaComprobantesContexto ctx, int origenId, int talonario, IReadOnlyList<CargaComprobantesCantidad> cantidades, CancellationToken ct,
        CargaComprobantesDirecta? directa, Func<SqlConnection, SqlTransaction, string, string, string, Task<DocumentRenderResult>> armarDocumento)
    {
        var plan = await ValidarAsync(cn, ctx, origenId, talonario, cantidades, ct, directa);
        using var tx = cn.BeginTransaction(System.Data.IsolationLevel.Serializable);
        try
        {
            // CAE vacío: el documento no muestra CAE ni QR de un comprobante que todavía no existe.
            var grabado = await writer.GrabarAsync(cn, tx, ctx, plan, Guid.NewGuid(), NumeroVistaPrevia, "", plan.Fecha, ct);
            var documento = await armarDocumento(cn, tx, grabado.Tc, grabado.Comprobante!, plan.UnidadNegocio);
            return (plan, documento);
        }
        finally { if (tx.Connection is not null) tx.Rollback(); }
    }

    public async Task<CargaComprobantesGrabacionResultado> EmitirAsync(SqlConnection cn, CargaComprobantesContexto ctx,
        int origenId, int talonario, IReadOnlyList<CargaComprobantesCantidad> cantidades, Guid operacion,
        string huellaEsperada, Action validarSesion, CancellationToken ct, CargaComprobantesDirecta? directa = null)
    {
        if (operacion == Guid.Empty) throw new CargaComprobantesReglaException("Falta la identidad de la operación.");
        var recurso = directa?.FacturaAsociadaId is { } idAsociado ? $"CargaComprobantes.Nota.{idAsociado}"
            : directa is null ? $"CargaComprobantes.Origen.{origenId}" : $"CargaComprobantes.Directa.{directa.Borrador}";
        var origenes = directa is null ? CargaComprobantesConsolidacion.Identidades(origenId, cantidades) : [];
        await using var bloqueos = await CargaComprobantesBloqueo.TomarAsync(cn,
            directa is null ? origenes.Select(x => $"CargaComprobantes.Origen.{x}") : [recurso], ct);
        var anterior = await GetAsync(cn, ctx, operacion, ct);
        if (anterior is not null)
        {
            if (anterior.OrigenId != origenId || anterior.Borrador != directa?.Borrador)
                throw new CargaComprobantesReglaException("La operación corresponde a otro origen o borrador.");
            return anterior; // Recuperación explícita: nunca modificar ni reenviar una operación ya creada.
        }
        if (directa is not null)
        {
            var previa = await cn.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                "SELECT Operacion FROM dbo.ALFACORE_VENTAS_CARGA_OPERACION WHERE Borrador=@Borrador;",
                new { directa.Borrador }, cancellationToken: ct));
            if (previa.HasValue) return (await GetAsync(cn, ctx, previa.Value, ct))!;
        }
        if (directa is null)
        {
            // OPENJSON requiere compatibilidad SQL 130. Las bases legacy conservan niveles inferiores.
            // El journal guarda pocos intentos activos; leer solo esos planes sin cambiar la base.
            var pendientes = await cn.QueryAsync<string>(new CommandDefinition(
                "SELECT PlanJson FROM dbo.ALFACORE_VENTAS_CARGA_OPERACION WHERE Estado NOT IN ('GRABADA','RECHAZADA');",
                cancellationToken:ct));
            foreach(var jsonPendiente in pendientes)
            {
                var pendiente=JsonSerializer.Deserialize<CargaComprobantesPlanGrabacion>(jsonPendiente)
                    ?? throw new CargaComprobantesReglaException("Hay una operación cuyo plan necesita revisión antes de emitir.");
                if(pendiente.Directa is null && pendiente.Partes.Any(x=>origenes.Contains(x.OrigenId)))
                    throw new CargaComprobantesReglaException("Un origen tiene una operación pendiente. Recuperala antes de generar otra factura.");
            }
        }
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.ALFACORE_VENTAS_HOMO_PRUEBA WHERE Operacion=@Operacion;",
            new { Operacion = operacion }, cancellationToken: ct)) != 0)
            throw new CargaComprobantesReglaException("La operación es una prueba fiscal anterior sin plan comercial; no puede convertirse en una factura.");
        var plan = await ValidarAsync(cn, ctx, origenId, talonario, cantidades, ct, directa);
        if (plan.Huella != huellaEsperada)
            throw new CargaComprobantesReglaException("Cambió el documento, la fecha, el cliente o la configuración desde la vista validada. Volvé a simular y validar antes de confirmar; no se pidió CAE.");
        validarSesion();
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.ALFACORE_VENTAS_CARGA_OPERACION(Operacion,OrigenId,UnidadNegocio,Usuario,Ambiente,Estado,PlanJson,Borrador,Tc,FacturaAsociadaId)
            VALUES(@Operacion,@OrigenId,@UnidadNegocio,@Usuario,@Ambiente,'PREPARADA',@Plan,@Borrador,@Tc,@FacturaAsociadaId);
            """, new { Operacion = operacion, OrigenId = origenId, plan.UnidadNegocio, plan.Usuario, Ambiente = plan.AmbienteArca,
                Plan = JsonSerializer.Serialize(plan), Borrador = directa?.Borrador, plan.Tc, FacturaAsociadaId = directa?.FacturaAsociadaId }, cancellationToken: ct));
        try
        {
            if (!plan.UsaArca) return await CompletarProformaAsync(cn, ctx, plan, operacion, validarSesion, ct);
            var cae = await electronica.EmitirAsync(cn, ctx, plan.Origen, plan.Cantidades, operacion, ct, plan.Fecha, plan.CuitEmisor, plan);
            return await CompletarAsync(cn, ctx, plan, cae, validarSesion, ct);
        }
        catch (Exception ex)
        {
            await MarcarErrorAsync(cn, operacion, ex, CancellationToken.None);
            throw;
        }
    }

    public async Task<CargaComprobantesGrabacionResultado> RecuperarAsync(SqlConnection cn, CargaComprobantesContexto ctx,
        Guid operacion, Action validarSesion, CancellationToken ct)
    {
        var actual = await GetAsync(cn, ctx, operacion, ct) ?? throw new CargaComprobantesReglaException("No se encontró esa operación.");
        if (actual.Estado is "GRABADA" or "RECHAZADA") return actual;
        var recurso = actual.FacturaAsociadaId is { } idAsociado ? $"CargaComprobantes.Nota.{idAsociado}"
            : actual.Borrador is { } borrador ? $"CargaComprobantes.Directa.{borrador}" : $"CargaComprobantes.Origen.{actual.OrigenId}";
        var json = await cn.QuerySingleAsync<string>(new CommandDefinition("SELECT PlanJson FROM dbo.ALFACORE_VENTAS_CARGA_OPERACION WHERE Operacion=@Operacion;",
            new { Operacion = operacion }, cancellationToken: ct));
        var plan = JsonSerializer.Deserialize<CargaComprobantesPlanGrabacion>(json)
            ?? throw new CargaComprobantesReglaException("No se pudo recuperar el plan de grabación.");
        await using var bloqueos = await CargaComprobantesBloqueo.TomarAsync(cn,
            plan.Directa is null ? plan.Partes.Select(x => $"CargaComprobantes.Origen.{x.OrigenId}") : [recurso], ct);
        try
        {
            actual = (await GetAsync(cn, ctx, operacion, ct))!;
            if (actual.Estado is "GRABADA" or "RECHAZADA") return actual;
            if (!plan.UsaArca) return await CompletarProformaAsync(cn, ctx, plan, operacion, validarSesion, ct);
            var prueba = await cn.QuerySingleOrDefaultAsync<CargaComprobantesElectronicaPrueba>(new CommandDefinition("""
                SELECT Operacion,OrigenId,Estado,PuntoVenta,TipoComprobante,Numero,Importe,Cae,Vencimiento
                FROM dbo.ALFACORE_VENTAS_HOMO_PRUEBA WHERE Operacion=@Operacion;
                """, new { Operacion = operacion }, cancellationToken: ct));
            if (prueba is null)
            {
                // El journal comercial se escribió antes del de envío: no hubo una solicitud de CAE.
                await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.ALFACORE_VENTAS_CARGA_OPERACION SET Estado='RECHAZADA',Mensaje=N'No se inició el envío a ARCA.' WHERE Operacion=@Operacion;",
                    new { Operacion = operacion }, cancellationToken: ct));
                return (await GetAsync(cn, ctx, operacion, ct))!;
            }
            if (prueba.Estado is "ENVIANDO" or "INCIERTA") prueba = await electronica.RecuperarAsync(cn, ctx, operacion, ct);
            return await CompletarAsync(cn, ctx, plan, prueba, validarSesion, ct);
        }
        catch (Exception ex) { await MarcarErrorAsync(cn, operacion, ex, CancellationToken.None); throw; }
    }

    private async Task<CargaComprobantesGrabacionResultado> CompletarProformaAsync(SqlConnection cn, CargaComprobantesContexto ctx,
        CargaComprobantesPlanGrabacion plan, Guid operacion, Action validarSesion, CancellationToken ct)
    {
        validarSesion();
        // Sin ARCA: no depende del certificado ni del emisor electrónico.
        CargaComprobantesGrabacionResultado resultado;
        using (var tx = cn.BeginTransaction(System.Data.IsolationLevel.Serializable))
        {
            try
            {
                // El contador legacy guarda el siguiente número. La cabecera se consulta también
                // para no reutilizar numeraciones que hayan sido consumidas por otra terminal.
                // Columna de numeración de la letra (whitelist: A/B/C/E/M/R/X).
                if (!CargaComprobantesTipos.LetraConNumeracion(plan.Letra))
                    throw new CargaComprobantesReglaException($"La letra {plan.Letra} no tiene numeración en la tabla de comprobantes.");
                var siguiente = await cn.ExecuteScalarAsync<long>(new CommandDefinition($"""
                    SELECT ISNULL({plan.Letra}_ULTIMO_NRO,1) FROM dbo.V_TA_CPTE WITH(UPDLOCK,HOLDLOCK)
                    WHERE LTRIM(RTRIM(CODIGO))=@Tc AND Talonario=@Talonario;
                    """, new { plan.Tc, plan.Talonario }, tx, cancellationToken: ct));
                var maximo = await cn.ExecuteScalarAsync<long>(new CommandDefinition("""
                    SELECT ISNULL(MAX(CONVERT(bigint,CASE WHEN NUMERO NOT LIKE '%[^0-9]%' AND NUMERO<>'' THEN NUMERO ELSE '0' END)),0)
                    FROM dbo.V_MV_CPTE WITH(UPDLOCK,HOLDLOCK) WHERE LTRIM(RTRIM(TC))=@Tc
                        AND SUCURSAL=@Sucursal AND LETRA=@Letra;
                    """, new { plan.Tc, plan.Letra, Sucursal = plan.PuntoVenta.ToString("0000") }, tx, cancellationToken: ct));
                // Manual emitida en la web de ARCA: número, CAE y vencimiento informados; si no, la numeración de la tabla.
                var manual = plan.Manual ? plan.Directa : null;
                // Modificación: conserva el número del comprobante grabado.
                long? numeroEdicion = null;
                if (plan.Directa?.EditarId is { } editarId)
                {
                    var estado = await CargaComprobantesEdicion.EvaluarAsync(cn, tx, editarId, ct, bloquear: true);
                    if (!estado.Editable) throw new CargaComprobantesReglaException(estado.Motivo);
                    numeroEdicion = long.Parse(estado.Numero);
                }
                resultado = await writer.GrabarAsync(cn, tx, ctx, plan, operacion, numeroEdicion ?? manual?.NumeroManual ?? Math.Max(Math.Max(siguiente, 1), maximo + 1),
                    manual?.CaeManual?.Trim() ?? "", manual?.VtoCaeManual?.Date ?? plan.Fecha, ct);
                if (plan.Directa is { EsPedidoPortal: true, PedidoPortalAReemplazarId: > 0 } pedido)
                    await PedidoPortalSql.AnularEditableAsync(cn, tx, pedido.Cliente, pedido.PedidoPortalAReemplazarId.Value, ct);
                await GuardarResultadoAsync(cn, tx, resultado, ct);
                validarSesion(); tx.Commit();
            }
            catch { if (tx.Connection is not null) tx.Rollback(); throw; }
        }
        await events.LogAuditAsync("CargaComprobantes", CargaComprobantesTipos.EsProforma(plan.Tc) ? "ProformaGrabada" : "ComprobanteGrabado",
            "V_MV_CPTE", resultado.FacturaId!.Value.ToString(),
            plan.Directa?.EditarId is not null ? $"{CargaComprobantesTipos.Descripcion(plan.Tc)} modificado (mismo número)." : plan.Manual ? $"{CargaComprobantesTipos.Descripcion(plan.Tc)} manual grabado con asiento y libro de IVA, sin pedir CAE a ARCA."
                : $"{CargaComprobantesTipos.Descripcion(plan.Tc)} grabado {(plan.GeneraAsiento ? "con" : "sin")} asiento, sin libro de IVA ni CAE.",
            new { resultado.Operacion, resultado.Comprobante, resultado.NumeroAsiento, PedidoReemplazado = plan.Directa?.PedidoPortalAReemplazarId }, CancellationToken.None);
        return resultado;
    }

    private static Task GuardarResultadoAsync(SqlConnection cn, SqlTransaction tx, CargaComprobantesGrabacionResultado resultado, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.ALFACORE_VENTAS_CARGA_OPERACION SET Estado='GRABADA',FacturaId=@FacturaId,Comprobante=@Comprobante,
                NumeroAsiento=@NumeroAsiento,Mensaje=NULL,FechaActualizacion=SYSUTCDATETIME() WHERE Operacion=@Operacion;
            """, resultado, tx, cancellationToken: ct));

    private async Task<CargaComprobantesGrabacionResultado> CompletarAsync(SqlConnection cn, CargaComprobantesContexto ctx,
        CargaComprobantesPlanGrabacion plan, CargaComprobantesElectronicaPrueba cae, Action validarSesion, CancellationToken ct)
    {
        var estado = cae.Estado == "APROBADA" ? "PENDIENTE_GRABACION" : cae.Estado;
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.ALFACORE_VENTAS_CARGA_OPERACION SET Estado=@Estado,Cae=@Cae,Vencimiento=@Vencimiento,
                FechaActualizacion=SYSUTCDATETIME() WHERE Operacion=@Operacion;
            """, new { Estado = estado, cae.Cae, cae.Vencimiento, cae.Operacion }, cancellationToken: CancellationToken.None));
        if (cae.Estado != "APROBADA")
        {
            // Qué tiene que hacer el usuario: corregir y reemitir (rechazada) o recuperar (sin confirmar).
            var mensaje = cae.Estado == "RECHAZADA" ? await ExplicarRechazoAsync(cn, cae.Operacion) : CargaComprobantesRechazos.Incierta;
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.ALFACORE_VENTAS_CARGA_OPERACION SET Mensaje=@Mensaje WHERE Operacion=@Operacion;",
                new { Mensaje = mensaje.Length > 1000 ? mensaje[..1000] : mensaje, cae.Operacion }, cancellationToken: CancellationToken.None));
            return (await GetAsync(cn, ctx, cae.Operacion, ct))!;
        }
        if (cae.PuntoVenta != plan.PuntoVenta || cae.TipoComprobante != plan.TipoArca ||
            cae.Importe != decimal.Round(plan.Liquidacion.Total, 2) || string.IsNullOrWhiteSpace(cae.Cae) || cae.Vencimiento is null)
            throw new CargaComprobantesReglaException("La autorización fiscal no coincide con el plan; quedó pendiente de conciliación.");
        var emisorActual = await config.ResolveEmisorAsync(cn, plan.UnidadNegocio, ct)
            ?? throw new CargaComprobantesReglaException("Falta el emisor de la operación aprobada.");
        CargaComprobantesElectronicaVerificador.ValidarAmbiente(emisorActual, plan.PuntoVenta);
        if (emisorActual.Cuit != plan.CuitEmisor)
            throw new CargaComprobantesReglaException("Cambió el emisor después de autorizar; la factura quedó pendiente de conciliación.");
        validarSesion();
        CargaComprobantesGrabacionResultado resultado;
        using (var tx = cn.BeginTransaction(System.Data.IsolationLevel.Serializable))
        {
            try
            {
                resultado = await writer.GrabarAsync(cn, tx, ctx, plan, cae.Operacion, cae.Numero, cae.Cae, cae.Vencimiento.Value, ct);
                await GuardarResultadoAsync(cn, tx, resultado, ct);
                validarSesion();
                tx.Commit();
            }
            catch { if (tx.Connection is not null) tx.Rollback(); throw; }
        }
        await events.LogAuditAsync("CargaComprobantes", plan.AmbienteArca == ArcaModoEmision.Produccion ? "FacturaRealGrabada" : "FacturaHomologacionGrabada",
            "V_MV_CPTE", resultado.FacturaId!.Value.ToString(),
            plan.AmbienteArca == ArcaModoEmision.Produccion ? "Factura con CAE de producción grabada con efectos comerciales." : "Factura de homologación grabada con efectos comerciales.", new { resultado.Operacion, resultado.Comprobante, resultado.NumeroAsiento }, CancellationToken.None);
        return resultado;
    }

    public async Task<CargaComprobantesGrabacionResultado?> GetAsync(SqlConnection cn, CargaComprobantesContexto ctx, Guid operacion, CancellationToken ct)
    {
        var row = await cn.QuerySingleOrDefaultAsync<CargaComprobantesGrabacionResultado>(new CommandDefinition("""
            SELECT Operacion,OrigenId,Borrador,Tc,FacturaAsociadaId,UnidadNegocio,Estado,FacturaId,Comprobante,NumeroAsiento,Cae,Vencimiento,ISNULL(Mensaje,'') Mensaje
            FROM dbo.ALFACORE_VENTAS_CARGA_OPERACION WHERE Operacion=@Operacion;
            """, new { Operacion = operacion }, cancellationToken: ct));
        if (row is not null && !ctx.AdminCentral && row.UnidadNegocio.Trim() != ctx.UnidadNegocio.Trim())
            throw new CargaComprobantesReglaException("La operación pertenece a otra unidad de negocio.");
        return row;
    }

    public async Task<CargaComprobantesGrabacionResultado?> ConsultarDirectaAsync(SqlConnection cn, CargaComprobantesContexto ctx,
        Guid borrador, Guid operacion, CancellationToken ct)
    {
        var encontrada = await cn.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            "SELECT Operacion FROM dbo.ALFACORE_VENTAS_CARGA_OPERACION WHERE Borrador=@Borrador;",
            new { Borrador = borrador }, cancellationToken: ct));
        var resultado = await GetAsync(cn, ctx, encontrada ?? operacion, ct);
        if (resultado is not null)
        {
            if (resultado.Borrador != borrador) throw new CargaComprobantesReglaException("La operación pertenece a otro borrador.");
            return resultado;
        }
        // Ausencia verificada antes de desbloquear una carga cuyo envío falló en preparación.
        // Si hay rastro fiscal, nunca interpretar ausencia de journal comercial como ausencia de CAE.
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.ALFACORE_VENTAS_HOMO_PRUEBA WHERE Operacion=@Operacion;",
            new { Operacion = operacion }, cancellationToken: ct)) != 0)
            throw new CargaComprobantesReglaException("Existe una operación fiscal sin plan comercial; requiere revisión antes de emitir otra vez.");
        return null;
    }

    private static async Task<string> ExplicarRechazoAsync(SqlConnection cn, Guid operacion)
    {
        var fila = await cn.QuerySingleOrDefaultAsync<(string? Respuesta, string? Solicitud)>(new CommandDefinition(
            "SELECT CONVERT(nvarchar(max),Respuesta) Respuesta, CONVERT(nvarchar(max),Solicitud) Solicitud FROM dbo.ALFACORE_VENTAS_HOMO_PRUEBA WHERE Operacion=@Operacion;",
            new { Operacion = operacion }, cancellationToken: CancellationToken.None));
        ArcaCaeResultadoDto? respuesta = null; string? documento = null;
        try { if (fila.Respuesta is { Length: > 0 } r) respuesta = JsonSerializer.Deserialize<ArcaCaeResultadoDto>(r); } catch (JsonException) { }
        try { if (fila.Solicitud is { Length: > 0 } s) documento = JsonSerializer.Deserialize<ArcaCaeSolicitudDto>(s)?.DocNro; } catch (JsonException) { }
        return CargaComprobantesRechazos.Explicar(respuesta, documento);
    }

    private async Task MarcarErrorAsync(SqlConnection cn, Guid operacion, Exception error, CancellationToken ct)
    {
        var code = await events.LogErrorAsync("CargaComprobantes", "Grabacion", error,
            "La operación quedó guardada para recuperación; no reenviar el CAE.", new { Operacion = operacion }, ct: ct);
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.ALFACORE_VENTAS_CARGA_OPERACION SET Mensaje=@Mensaje,FechaActualizacion=SYSUTCDATETIME()
            WHERE Operacion=@Operacion AND Estado<>'GRABADA';
            """, new { Operacion = operacion, Mensaje = $"No se completó la operación. Código: {code}. Usá Recuperar operación; no emitas otra factura." }, cancellationToken: ct));
    }
}
