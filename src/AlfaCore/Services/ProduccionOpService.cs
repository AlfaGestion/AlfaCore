using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IProduccionOpService
{
    /// <summary>Crea las órdenes del plan (una por sector) con lo que hay para producir. Devuelve los números de orden.</summary>
    /// <remarks>Después reparte las órdenes entre los pedidos que entregan hasta <paramref name="diasAnticipo"/> días de la fecha.</remarks>
    Task<IReadOnlyList<int>> CrearDesdePlanAsync(DateTime fecha, IReadOnlyList<ProduccionPlanLinea> lineas, int diasAnticipo = 0, string turno = "", CancellationToken ct = default, DateTime? planCalculadoEn = null);
    /// <summary>Reparte stock y órdenes abiertas entre los pedidos sin generar órdenes; devuelve cuántos pedidos avanzaron.</summary>
    Task<int> VincularPedidosAsync(DateTime fecha, int diasAnticipo, CancellationToken ct = default);
    Task<IReadOnlyList<OpResumen>> ListarAsync(OpFiltro filtro, CancellationToken ct = default);
    Task<OpDetalle> GetAsync(int idOp, CancellationToken ct = default);
    /// <summary>Las órdenes del filtro con sus líneas, en dos consultas y sin calcular insumos ni destinos (lo que necesita el obrador).</summary>
    Task<IReadOnlyList<OpDetalle>> ListarConLineasAsync(OpFiltro filtro, CancellationToken ct = default);
    Task IniciarAsync(int idOp, string? responsable, CancellationToken ct = default);
    /// <summary>Confirma la orden con la cantidad real de cada artículo: ingresa el producto y, si está configurado, descuenta las materias primas.</summary>
    Task<OpResumen> ConfirmarAsync(int idOp, IReadOnlyDictionary<string, decimal> reales, CancellationToken ct = default);
    Task AnularAsync(int idOp, CancellationToken ct = default);
    /// <summary>Planificado contra real por artículo en las órdenes confirmadas del período.</summary>
    Task<IReadOnlyList<OpRendimiento>> RendimientoAsync(DateTime? desde, DateTime? hasta, CancellationToken ct = default);
}

/// <summary>
/// Órdenes de producción propias (PROD_OP). Al confirmar graba el stock con el motor de Movimientos de stock: ingreso del
/// producto (IR) y, con PROD_DESCUENTA_INSUMOS = SI, salida de las materias primas de la fórmula (VS). Cada movimiento usa un
/// identificador de operación fijo por orden, así un reintento no duplica el stock.
/// Cada cambio de la orden actualiza los pedidos vinculados (<see cref="ProduccionVinculos"/>); si eso falla, la orden
/// queda igual y el error se registra: el stock no depende del tablero.
/// </summary>
public sealed class ProduccionOpService(
    ISessionService sessionService, IAppUserSessionService appUserSession, IPermissionService permissions,
    IAppEventService events, IStockMovimientosService stock, IPedidoListoAvisoService aviso) : IProduccionOpService
{
    public const string MenuKey = "D80-PRODOP";
    public const string ClaveDescuentaInsumos = "PROD_DESCUENTA_INSUMOS";
    public const string TcIngreso = "IR";
    public const string TcSalida = "VS";
    private const string Modulo = "ProduccionOp";

    public Task<IReadOnlyList<int>> CrearDesdePlanAsync(DateTime fecha, IReadOnlyList<ProduccionPlanLinea> lineas, int diasAnticipo = 0, string turno = "", CancellationToken ct = default, DateTime? planCalculadoEn = null)
        => EjecutarAsync<IReadOnlyList<int>>("Crear", async (cn, token) =>
        {
            var aProducir = (lineas ?? []).Where(x => x.AProducir > 0).ToList();
            if (aProducir.Count == 0) throw new CargaComprobantesReglaException("No hay nada para producir: poné cantidades en «A producir».");
            await ValidarTablasAsync(cn, token);
            var usuario = appUserSession.GetCurrentUserName().Trim();
            var turnoOp = ProduccionPlanService.NormalizarTurno(turno);
            // Candado contra duplicados: si desde que se calculó el plan alguien ya generó órdenes abiertas de esos artículos, el plan está viejo.
            if (planCalculadoEn is { } calculado)
            {
                var articulos = aProducir.Select(x => x.Articulo.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var yaGeneradas = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                    SELECT COUNT(DISTINCT o.IdOp) FROM dbo.PROD_OP o JOIN dbo.PROD_OP_LINEA l ON l.IdOp = o.IdOp
                    WHERE o.Estado IN (0, 1) AND o.FechaAlta > @Calculado AND o.Fecha = @Fecha
                      AND (@Turno = N'' OR LTRIM(RTRIM(ISNULL(o.Turno, N''))) = @Turno)
                      AND LTRIM(RTRIM(l.Articulo)) IN @Articulos;
                    """, new { Calculado = calculado, Fecha = fecha.Date, Turno = turnoOp, Articulos = articulos }, cancellationToken: token));
                if (yaGeneradas > 0)
                    throw new CargaComprobantesReglaException("Ya se generaron órdenes para estos artículos desde que se calculó este plan. Actualizá el plan para ver lo que falta producir.");
            }
            var ids = new List<int>();
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            foreach (var g in aProducir.GroupBy(x => (x.Sector ?? "").Trim(), StringComparer.OrdinalIgnoreCase))
            {
                var id = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                    INSERT INTO dbo.PROD_OP (Fecha, Sector, Turno, Estado, UsuarioAlta) VALUES (@Fecha, @Sector, @Turno, 0, @Usuario);
                    SELECT CONVERT(int, SCOPE_IDENTITY());
                    """, new { Fecha = fecha.Date, Sector = g.Key, Turno = turnoOp, Usuario = usuario }, tx, cancellationToken: token));
                foreach (var l in g)
                    await cn.ExecuteAsync(new CommandDefinition("""
                        INSERT INTO dbo.PROD_OP_LINEA (IdOp, Articulo, Descripcion, Unidad, CantidadPlan) VALUES (@IdOp, @Articulo, @Descripcion, @Unidad, @Cantidad);
                        """, new { IdOp = id, Articulo = l.Articulo.Trim(), Descripcion = Recortar(l.Descripcion, 150), Unidad = Recortar(l.Unidad, 10), Cantidad = l.AProducir }, tx, cancellationToken: token));
                ids.Add(id);
            }
            await tx.CommitAsync(token);
            await events.LogAuditAsync(Modulo, "Crear", "PROD_OP", string.Join(",", ids), $"Se crearon {ids.Count} órdenes de producción para el {fecha:dd/MM/yyyy}{(turnoOp.Length > 0 ? " (" + turnoOp + ")" : "")}.",
                new { Usuario = usuario, Ordenes = ids }, token);
            await ActualizarPedidosAsync(cn, "Vincular", () => VincularAsync(cn, fecha, diasAnticipo, token), token);
            return ids;
        }, ct);

    public Task<int> VincularPedidosAsync(DateTime fecha, int diasAnticipo, CancellationToken ct = default)
        => EjecutarAsync("Vincular", async (cn, token) =>
        {
            await ValidarTablasAsync(cn, token);
            if (!await ProduccionVinculos.DisponibleAsync(cn, token))
                throw new CargaComprobantesReglaException("Falta actualizar la base para vincular pedidos con órdenes.");
            var cambios = await VincularAsync(cn, fecha, diasAnticipo, token);
            return cambios.Count;
        }, ct);

    private async Task<List<PedidoAvanzado>> VincularAsync(SqlConnection cn, DateTime fecha, int diasAnticipo, CancellationToken ct)
    {
        var atrasados = int.TryParse((await ConfigAsync(cn, ProduccionPlanService.ClaveDiasAtrasados, ct)).Trim(), out var n) && n is >= 0 and <= 90 ? n : 7;
        return await ProduccionVinculos.VincularAsync(cn, fecha, Math.Clamp(diasAnticipo, 0, 30), atrasados, appUserSession.GetCurrentUserName().Trim(), ct);
    }

    public Task<IReadOnlyList<OpResumen>> ListarAsync(OpFiltro filtro, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<OpResumen>>("Listar", async (cn, token) =>
        {
            if (!await ExisteAsync(cn, "dbo.PROD_OP", token)) return [];
            return (await cn.QueryAsync<OpResumen>(new CommandDefinition("""
                SELECT TOP (300) o.IdOp, o.Fecha, LTRIM(RTRIM(o.Sector)) AS Sector, LTRIM(RTRIM(ISNULL(o.Turno, N''))) AS Turno, CONVERT(int, o.Estado) AS Estado, o.Responsable,
                       ISNULL(o.Observaciones, N'') AS Observaciones, o.UsuarioAlta, o.FechaAlta, o.FechaInicio, o.FechaFin,
                       ISNULL(o.CpteIngreso, N'') AS CpteIngreso, ISNULL(o.CpteEgreso, N'') AS CpteEgreso,
                       (SELECT COUNT(1) FROM dbo.PROD_OP_LINEA l WHERE l.IdOp = o.IdOp) AS Items,
                       CONVERT(decimal(18,4), ISNULL((SELECT SUM(l.CantidadPlan) FROM dbo.PROD_OP_LINEA l WHERE l.IdOp = o.IdOp), 0)) AS TotalPlan
                FROM dbo.PROD_OP o
                WHERE ((@Abiertas = 1 AND o.Estado IN (0, 1)) OR (@Abiertas = 0 AND (@Estado IS NULL OR o.Estado = @Estado)))
                  AND (@Desde IS NULL OR o.Fecha >= @Desde) AND (@Hasta IS NULL OR o.Fecha < DATEADD(day, 1, @Hasta))
                  AND (@Turno = N'' OR LTRIM(RTRIM(ISNULL(o.Turno, N''))) = @Turno)
                ORDER BY o.Fecha, CASE LTRIM(RTRIM(ISNULL(o.Turno, N''))) WHEN N'Tarde' THEN 1 ELSE 0 END, o.IdOp;
                """, new { Abiertas = filtro.SoloAbiertas, Estado = filtro.Estado is { } e ? (int?)e : null, Desde = filtro.Desde?.Date, Hasta = filtro.Hasta?.Date, Turno = ProduccionPlanService.NormalizarTurno(filtro.Turno) },
                commandTimeout: 60, cancellationToken: token))).AsList();
        }, ct);

    public Task<IReadOnlyList<OpRendimiento>> RendimientoAsync(DateTime? desde, DateTime? hasta, CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<OpRendimiento>>("Rendimiento", async (cn, token) =>
        {
            if (!await ExisteAsync(cn, "dbo.PROD_OP", token)) return [];
            return (await cn.QueryAsync<OpRendimiento>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(l.Articulo)) AS Articulo, MAX(LTRIM(RTRIM(l.Descripcion))) AS Descripcion, MAX(LTRIM(RTRIM(l.Unidad))) AS Unidad,
                       COUNT(DISTINCT o.IdOp) AS Ordenes,
                       CONVERT(decimal(18,4), SUM(l.CantidadPlan)) AS Planificado,
                       CONVERT(decimal(18,4), SUM(ISNULL(l.CantidadReal, l.CantidadPlan))) AS [Real]
                FROM dbo.PROD_OP o
                JOIN dbo.PROD_OP_LINEA l ON l.IdOp = o.IdOp
                WHERE o.Estado = 2
                  AND (@Desde IS NULL OR o.Fecha >= @Desde) AND (@Hasta IS NULL OR o.Fecha < DATEADD(day, 1, @Hasta))
                GROUP BY LTRIM(RTRIM(l.Articulo))
                ORDER BY ABS(SUM(ISNULL(l.CantidadReal, l.CantidadPlan)) - SUM(l.CantidadPlan)) DESC, MAX(LTRIM(RTRIM(l.Descripcion)));
                """, new { Desde = desde?.Date, Hasta = hasta?.Date }, commandTimeout: 60, cancellationToken: token))).AsList();
        }, ct);

    public async Task<IReadOnlyList<OpDetalle>> ListarConLineasAsync(OpFiltro filtro, CancellationToken ct = default)
    {
        var cabeceras = await ListarAsync(filtro, ct);
        if (cabeceras.Count == 0) return [];
        return await EjecutarAsync<IReadOnlyList<OpDetalle>>("Listar con líneas", async (cn, token) =>
        {
            var lineas = (await cn.QueryAsync<(int IdOp, string Articulo, string Descripcion, string Unidad, decimal CantidadPlan, decimal? CantidadReal)>(new CommandDefinition("""
                SELECT IdOp, LTRIM(RTRIM(Articulo)), LTRIM(RTRIM(Descripcion)), LTRIM(RTRIM(Unidad)), CantidadPlan, CantidadReal
                FROM dbo.PROD_OP_LINEA WHERE IdOp IN @Ids ORDER BY IdOp, IdOpLinea;
                """, new { Ids = cabeceras.Select(c => c.IdOp).ToArray() }, commandTimeout: 60, cancellationToken: token)))
                .ToLookup(x => x.IdOp);
            return cabeceras.Select(c =>
            {
                var l = lineas[c.IdOp].Select(x => new OpLinea { Articulo = x.Articulo, Descripcion = x.Descripcion, Unidad = x.Unidad, CantidadPlan = x.CantidadPlan, CantidadReal = x.CantidadReal }).ToList();
                return new OpDetalle { Cabecera = c, Lineas = l };
            }).ToList();
        }, ct);
    }

    public Task<OpDetalle> GetAsync(int idOp, CancellationToken ct = default)
        => EjecutarAsync("Detalle", async (cn, token) =>
        {
            var d = await LeerAsync(cn, idOp, null, token);
            d.Insumos = (await InsumosAsync(cn, d.Lineas.Select(l => (l.Articulo, ProduccionOpCalculo.CantidadAConfirmar(l))).ToList(), token))
                .Select(x => new ProduccionPlanInsumo { Articulo = x.Insumo, Descripcion = x.Descripcion, Unidad = x.UnidadFormula, Necesario = x.Cantidad, Stock = x.Stock }).ToList();
            d.Destinos = await ProduccionVinculos.DestinosAsync(cn, idOp, token);
            return d;
        }, ct);

    public Task IniciarAsync(int idOp, string? responsable, CancellationToken ct = default)
        => EjecutarAsync("Iniciar", async (cn, token) =>
        {
            var n = await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.PROD_OP SET Estado = 1, FechaInicio = GETDATE(), Responsable = CASE WHEN @Resp = N'' THEN Responsable ELSE @Resp END
                WHERE IdOp = @Id AND Estado = 0;
                """, new { Id = idOp, Resp = Recortar((responsable ?? "").Trim(), 60) }, cancellationToken: token));
            if (n == 0) throw new CargaComprobantesReglaException("La orden no existe o ya no está planificada.");
            await events.LogAuditAsync(Modulo, "Iniciar", "PROD_OP", idOp.ToString(), $"Orden {idOp} en producción.", new { Usuario = appUserSession.GetCurrentUserName().Trim() }, token);
            await ActualizarPedidosDeOrdenAsync(cn, idOp, retroceder: false, $"Empezó la orden {idOp}", token);
            return true;
        }, ct);

    public Task AnularAsync(int idOp, CancellationToken ct = default)
        => EjecutarAsync("Anular", async (cn, token) =>
        {
            var n = await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_OP SET Estado = 3 WHERE IdOp = @Id AND Estado IN (0, 1);", new { Id = idOp }, cancellationToken: token));
            if (n == 0) throw new CargaComprobantesReglaException("La orden no existe o ya está confirmada o anulada.");
            await events.LogAuditAsync(Modulo, "Anular", "PROD_OP", idOp.ToString(), $"Orden {idOp} anulada.", new { Usuario = appUserSession.GetCurrentUserName().Trim() }, token);
            await ActualizarPedidosDeOrdenAsync(cn, idOp, retroceder: true, $"Se anuló la orden {idOp}", token);
            return true;
        }, ct);

    public Task<OpResumen> ConfirmarAsync(int idOp, IReadOnlyDictionary<string, decimal> reales, CancellationToken ct = default)
        => EjecutarAsync("Confirmar", async (cn, token) =>
        {
            var d = await LeerAsync(cn, idOp, null, token);
            var cab = d.Cabecera;
            if (!ProduccionOpCalculo.PuedeConfirmar(cab.Estado))
                throw new CargaComprobantesReglaException($"La orden está {ProduccionOpCalculo.Texto(cab.Estado).ToLowerInvariant()}: no se puede confirmar.");
            foreach (var l in d.Lineas)
                if (reales.TryGetValue(l.Articulo, out var r)) l.CantidadReal = Math.Max(r, 0m);
            var lineas = d.Lineas.Where(l => ProduccionOpCalculo.CantidadAConfirmar(l) > 0).ToList();
            if (lineas.Count == 0) throw new CargaComprobantesReglaException("No hay cantidades para confirmar.");

            var descuenta = string.Equals((await ConfigAsync(cn, ClaveDescuentaInsumos, token)).Trim(), "SI", StringComparison.OrdinalIgnoreCase);
            List<InsumoCalc> insumos = [];
            if (descuenta)
            {
                insumos = await InsumosAsync(cn, lineas.Select(l => (l.Articulo, ProduccionOpCalculo.CantidadAConfirmar(l))).ToList(), token);
                var distintas = insumos.Where(i => !string.IsNullOrWhiteSpace(i.UnidadFormula) && !string.Equals(i.UnidadFormula, i.UnidadArticulo, StringComparison.OrdinalIgnoreCase)).ToList();
                if (distintas.Count > 0)
                    throw new CargaComprobantesReglaException("No se puede descontar las materias primas: la unidad de la fórmula difiere de la del artículo en "
                        + string.Join(", ", distintas.Take(5).Select(i => $"{i.Descripcion.Trim()} ({i.UnidadFormula} vs {i.UnidadArticulo})"))
                        + ". Corregí la fórmula o desactivá PROD_DESCUENTA_INSUMOS.");
            }

            await GuardarRealesAsync(cn, idOp, lineas, token);
            var contexto = await stock.GetContextoAsync(token);
            var unidad = string.IsNullOrWhiteSpace(contexto.UnidadNegocio) ? (contexto.UnidadesNegocio.FirstOrDefault()?.Codigo ?? "") : contexto.UnidadNegocio;
            var fecha = DateTime.Today;
            var obs = Recortar($"OP {idOp}", 50);
            var depositoDefault = (await ConfigAsync(cn, StockComprobanteReglas.ClaveDepositoDefault, token)).Trim();

            if (string.IsNullOrEmpty(cab.CpteIngreso))
            {
                var r = await stock.GrabarAsync(Borrador(contexto, TcIngreso, unidad, depositoDefault, fecha, obs,
                    lineas.Select(l => new StockMovimientoLinea { Articulo = l.Articulo, Cantidad = ProduccionOpCalculo.CantidadAConfirmar(l) }).ToList()),
                    ProduccionOpCalculo.Operacion(idOp, "I"), token);
                cab.CpteIngreso = $"{r.Tc} {r.Comprobante}".Trim();
                await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_OP SET CpteIngreso = @C WHERE IdOp = @Id;", new { C = cab.CpteIngreso, Id = idOp }, cancellationToken: token));
            }
            if (descuenta && insumos.Count > 0 && string.IsNullOrEmpty(cab.CpteEgreso))
            {
                var r = await stock.GrabarAsync(Borrador(contexto, TcSalida, unidad, depositoDefault, fecha, obs,
                    insumos.Where(i => i.Cantidad > 0).Select(i => new StockMovimientoLinea { Articulo = i.Insumo, Cantidad = i.Cantidad }).ToList()),
                    ProduccionOpCalculo.Operacion(idOp, "E"), token);
                cab.CpteEgreso = $"{r.Tc} {r.Comprobante}".Trim();
                await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_OP SET CpteEgreso = @C WHERE IdOp = @Id;", new { C = cab.CpteEgreso, Id = idOp }, cancellationToken: token));
            }

            await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_OP SET Estado = 2, FechaFin = GETDATE() WHERE IdOp = @Id AND Estado IN (0, 1);", new { Id = idOp }, cancellationToken: token));
            await events.LogAuditAsync(Modulo, "Confirmar", "PROD_OP", idOp.ToString(), $"Orden {idOp} confirmada: ingreso {cab.CpteIngreso}{(cab.CpteEgreso.Length > 0 ? ", salida " + cab.CpteEgreso : "")}.",
                new { Usuario = appUserSession.GetCurrentUserName().Trim(), cab.CpteIngreso, cab.CpteEgreso, Lineas = lineas.Count }, token);
            var avisoPedidos = await ActualizarPedidosDeOrdenAsync(cn, idOp, retroceder: false, $"Se confirmó la orden {idOp}", token);
            var cabecera = (await LeerAsync(cn, idOp, null, token)).Cabecera;
            cabecera.Aviso = avisoPedidos;
            return cabecera;
        }, ct);

    private Task<string> ActualizarPedidosDeOrdenAsync(SqlConnection cn, int idOp, bool retroceder, string nota, CancellationToken ct)
        => ActualizarPedidosAsync(cn, "ActualizarPedidos", async () =>
        {
            if (!retroceder) await ProduccionVinculos.RecortarAsync(cn, idOp, ct);
            var ids = await ProduccionVinculos.PedidosDeOrdenAsync(cn, idOp, ct);
            return await ProduccionVinculos.SincronizarAsync(cn, ids, retroceder, appUserSession.GetCurrentUserName().Trim(), nota, ct);
        }, ct);

    /// <summary>Actualiza los pedidos y avisa a los que quedaron Listos. Nunca corta la operación de la orden.</summary>
    private async Task<string> ActualizarPedidosAsync(SqlConnection cn, string accion, Func<Task<List<PedidoAvanzado>>> actualizar, CancellationToken ct)
    {
        try
        {
            if (!await ProduccionVinculos.DisponibleAsync(cn, ct)) return "";
            var avisos = new List<string>();
            foreach (var p in (await actualizar()).Where(x => x.Estado == PedidoEstado.Listo))
                if (await aviso.AvisarAsync(cn, p.IdComprobante, p.Cliente, p.Telefono, p.FechaEntrega, ct) is { Length: > 0 } texto)
                    avisos.Add(texto);
            return string.Join(" · ", avisos);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            const string mensaje = "La orden se guardó, pero no se pudieron actualizar sus pedidos. Revisalos en Preparación de pedidos.";
            var code = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            return $"{mensaje} ({code})";
        }
    }

    private StockMovimientoBorrador Borrador(StockMovimientosContexto ctx, string tc, string unidad, string depositoDefault, DateTime fecha, string obs, List<StockMovimientoLinea> lineas)
    {
        var tipo = StockMovimientosCalculo.TipoPara(ctx.Tipos, tc, unidad)
            ?? throw new CargaComprobantesReglaException($"El comprobante {tc} existe pero no como comprobante de Stock para la unidad de negocio {unidad}. Revisalo en la tabla de comprobantes.");
        var deposito = ProduccionOpCalculo.Deposito(ctx.Depositos, unidad, tipo.IdDeposito.Trim(), depositoDefault);
        if (deposito.Length == 0) throw new CargaComprobantesReglaException($"No hay depósito para el movimiento {tc} en la unidad {unidad}.");
        return new StockMovimientoBorrador { Tc = tc, UnidadNegocio = unidad, Fecha = fecha, Deposito = deposito, Motivo = ctx.MotivoDefault, Observaciones = obs, Lineas = lineas };
    }

    private sealed record InsumoCalc(string Articulo, string Insumo, string Descripcion, string UnidadFormula, string UnidadArticulo, decimal Cantidad, decimal Stock);

    /// <summary>Materias primas de las cantidades indicadas (un nivel de fórmula), agrupadas por insumo.</summary>
    private static async Task<List<InsumoCalc>> InsumosAsync(SqlConnection cn, List<(string Articulo, decimal Cantidad)> producir, CancellationToken ct)
    {
        var cant = producir.Where(x => x.Cantidad > 0).GroupBy(x => x.Articulo.Trim()).ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad));
        if (cant.Count == 0) return [];
        var filas = (await cn.QueryAsync<(string Articulo, string Insumo, decimal Formula, string UnidadFormula, string Descripcion, string UnidadArticulo, decimal Stock)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(ins.IdArticulo)), LTRIM(RTRIM(ins.IdArticuloInsumo)), CONVERT(decimal(18,6), ISNULL(ins.Cantidad, 0)),
                   LTRIM(RTRIM(ISNULL(ins.IdUnidadInsumo, ''))), LTRIM(RTRIM(ISNULL(ar.DESCRIPCION, ''))), LTRIM(RTRIM(ISNULL(ar.IDUNIDAD, ''))),
                   CONVERT(decimal(18,4), ISNULL((SELECT SUM(ISNULL(s.CantidadUD, 0)) FROM dbo.V_MV_STOCK s
                                                  WHERE ISNULL(s.Anulado, 0) = 0 AND LTRIM(RTRIM(s.IDArticulo)) = LTRIM(RTRIM(ins.IdArticuloInsumo))), 0))
            FROM dbo.V_MA_INSUMOS ins
            LEFT JOIN dbo.V_MA_ARTICULOS ar ON LTRIM(RTRIM(ar.IDARTICULO)) = LTRIM(RTRIM(ins.IdArticuloInsumo))
            WHERE LTRIM(RTRIM(ins.IdArticulo)) IN @Ids AND ISNULL(ins.Cantidad, 0) <> 0;
            """, new { Ids = cant.Keys.ToArray() }, commandTimeout: 120, cancellationToken: ct))).AsList();
        return filas.GroupBy(x => x.Insumo).Select(g => new InsumoCalc(string.Join(",", g.Select(x => x.Articulo).Distinct()), g.Key, g.First().Descripcion,
            g.First().UnidadFormula, g.First().UnidadArticulo, Math.Round(g.Sum(x => x.Formula * cant[x.Articulo]), 4), g.First().Stock)).ToList();
    }

    private static async Task GuardarRealesAsync(SqlConnection cn, int idOp, List<OpLinea> lineas, CancellationToken ct)
    {
        foreach (var l in lineas)
            await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_OP_LINEA SET CantidadReal = @R WHERE IdOp = @Id AND Articulo = @A;",
                new { R = ProduccionOpCalculo.CantidadAConfirmar(l), Id = idOp, A = l.Articulo }, cancellationToken: ct));
    }

    private static async Task<OpDetalle> LeerAsync(SqlConnection cn, int idOp, SqlTransaction? tx, CancellationToken ct)
    {
        var cab = await cn.QuerySingleOrDefaultAsync<OpResumen>(new CommandDefinition("""
            SELECT o.IdOp, o.Fecha, LTRIM(RTRIM(o.Sector)) AS Sector, LTRIM(RTRIM(ISNULL(o.Turno, N''))) AS Turno, CONVERT(int, o.Estado) AS Estado, o.Responsable,
                   ISNULL(o.Observaciones, N'') AS Observaciones, o.UsuarioAlta, o.FechaAlta, o.FechaInicio, o.FechaFin,
                   ISNULL(o.CpteIngreso, N'') AS CpteIngreso, ISNULL(o.CpteEgreso, N'') AS CpteEgreso, 0 AS Items, CONVERT(decimal(18,4), 0) AS TotalPlan
            FROM dbo.PROD_OP o WHERE o.IdOp = @Id;
            """, new { Id = idOp }, tx, cancellationToken: ct)) ?? throw new CargaComprobantesReglaException("No se encontró la orden de producción.");
        var lineas = (await cn.QueryAsync<OpLinea>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(Articulo)) AS Articulo, LTRIM(RTRIM(Descripcion)) AS Descripcion, LTRIM(RTRIM(Unidad)) AS Unidad, CantidadPlan, CantidadReal
            FROM dbo.PROD_OP_LINEA WHERE IdOp = @Id ORDER BY IdOpLinea;
            """, new { Id = idOp }, tx, cancellationToken: ct))).AsList();
        cab.Items = lineas.Count; cab.TotalPlan = lineas.Sum(l => l.CantidadPlan);
        return new OpDetalle { Cabecera = cab, Lineas = lineas };
    }

    private static async Task ValidarTablasAsync(SqlConnection cn, CancellationToken ct)
    {
        if (!await ExisteAsync(cn, "dbo.PROD_OP", ct) || !await ExisteAsync(cn, "dbo.PROD_OP_LINEA", ct))
            throw new CargaComprobantesReglaException("La base activa no tiene las tablas de órdenes de producción. Aplicá el update 2026-12-11-006.");
    }

    private static async Task<bool> ExisteAsync(SqlConnection cn, string objeto, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(@O, N'U') IS NULL THEN 0 ELSE 1 END;", new { O = objeto }, cancellationToken: ct)) == 1;

    private static async Task<string> ConfigAsync(SqlConnection cn, string clave, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(varchar(max), ValorAux), ''), VALOR))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = clave.ToUpperInvariant() }, cancellationToken: ct)) ?? "";

    private static string Recortar(string? s, int max) { s = (s ?? "").Trim(); return s.Length <= max ? s : s[..max]; }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, CancellationToken, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessionService, appUserSession, out _))
            throw new CargaComprobantesReglaException("Ingresá con un usuario autorizado en la base activa.");
        var user = appUserSession.GetCurrentUserName().Trim();
        var system = appUserSession.CurrentUser?.SystemCode ?? string.Empty;
        try
        {
            await using var cn = new SqlConnection(sessionService.GetConnectionString());
            await cn.OpenAsync(ct);
            if (!await permissions.HasAccessAsync(MenuKey, ct))
            {
                var restringido = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                    SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.TA_TAREAS
                        WHERE UPPER(LTRIM(RTRIM(USUARIO)))=UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(SISTEMA)))=UPPER(@Sistema) AND ISNULL(TAREA,'')<>'')
                        OR EXISTS(SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB
                        WHERE UPPER(LTRIM(RTRIM(USUARIO)))=UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(SISTEMA)))=UPPER(@Sistema) AND ISNULL(Clave,'')<>'')
                        THEN 1 ELSE 0 END;
                    """, new { Usuario = user, Sistema = system }, commandTimeout: 5, cancellationToken: ct));
                if (restringido != 0) throw new CargaComprobantesReglaException("Tu usuario no tiene acceso a las órdenes de producción.");
            }
            return await operacion(cn, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (CargaComprobantesReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudo completar la operación de la orden de producción. Volvé a intentar.";
            var code = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            throw new AppUserFacingException(mensaje, code, ex);
        }
    }
}
