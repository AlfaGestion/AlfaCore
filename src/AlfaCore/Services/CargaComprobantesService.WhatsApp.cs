using System.Globalization;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Compartir un comprobante por WhatsApp (Ver comprobantes → Compartir): plantilla aprobada por Meta con
/// encabezado DOCUMENT, la factura en PDF como adjunto, desde un número de Conversaciones. Mismo camino que
/// Reclamo de saldos y Cierre de caja (CreateOrGetWhatsAppConversationAsync + SendTemplateMessageAsync), así
/// la conversación y las respuestas del cliente quedan en Conversaciones. El envío se registra también en
/// V_MA_EMAILMOV (Para = «WhatsApp +549...») para que la columna «Último envío» muestre los dos canales.
/// </summary>
public sealed partial class CargaComprobantesService
{
    private const string ClaveWaNumero = "VENTAS-WA-COMPROBANTE-NUMERO";
    private const string ClaveWaPlantilla = "VENTAS-WA-COMPROBANTE-PLANTILLA";
    private const string ClaveWaPrueba = "VENTAS-WA-COMPROBANTE-PRUEBA";
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    public Task<IReadOnlyList<ReclamoNumeroWhatsApp>> NumerosWhatsAppAsync(CancellationToken ct = default)
        => ExecuteAsync<IReadOnlyList<ReclamoNumeroWhatsApp>>("NumerosWhatsApp", async (_, _, token) =>
            conversacionesConfig is null ? [] :
            (await conversacionesConfig.GetWhatsAppNumerosAsync(token)).Where(n => n.Activo && !string.IsNullOrWhiteSpace(n.PhoneNumberId))
                .Select(n => new ReclamoNumeroWhatsApp(n.IdNumero, n.Nombre.Length > 0 ? n.Nombre : n.PhoneNumberId)).ToList(), ct);

    public Task<IReadOnlyList<ComprobanteWhatsAppPlantilla>> PlantillasWhatsAppComprobanteAsync(int idNumero, CancellationToken ct = default)
        => ExecuteAsync<IReadOnlyList<ComprobanteWhatsAppPlantilla>>("PlantillasWhatsApp", async (_, _, token) =>
            (await PlantillasConDocumentoAsync(await NumeroWhatsAppEfectivoAsync(idNumero, token), token))
                .Select(p => new ComprobanteWhatsAppPlantilla { IdPlantilla = p.IdPlantilla, Nombre = NombrePlantilla(p), Cuerpo = p.CuerpoTexto }).ToList(), ct);

    public Task<ComprobanteWhatsAppBorrador> PrepararWhatsAppComprobanteAsync(string tc, string idComprobante, CancellationToken ct = default)
        => ExecuteAsync("PrepararWhatsApp", async (cn, ctx, token) =>
        {
            var datos = await DatosMailAsync(cn, ctx, tc, idComprobante, token);
            var config = await LeerMailConfigAsync(cn, token);
            var borrador = new ComprobanteWhatsAppBorrador
            {
                Tc = datos.Tc, IdComprobante = datos.IdComprobante, Cliente = datos.Nombre,
                Telefono = await TelefonoNotaPedidoAsync(cn, datos.Tc, datos.IdComprobante, token)
                    ?? await TelefonoClienteAsync(cn, datos.Cuenta, token),
                TelefonoPrueba = config.WhatsAppPrueba.Length > 0 ? config.WhatsAppPrueba : null
            };
            if (conversaciones is null || conversacionesConfig is null)
            {
                borrador.Problema = "WhatsApp no está disponible en este servidor.";
                return borrador;
            }
            var numero = await NumeroWhatsAppEfectivoAsync(config.IdNumeroWhatsApp, token);
            if (numero is null && !(await conversacionesConfig.GetWhatsAppNumerosAsync(token)).Any(n => n.Activo && !string.IsNullOrWhiteSpace(n.PhoneNumberId)))
            {
                borrador.Problema = "No hay ningún número de WhatsApp activo en Conversaciones.";
                return borrador;
            }
            var plantillas = await PlantillasConDocumentoAsync(numero, token);
            if (plantillas.Count == 0)
            {
                borrador.Problema = "No hay plantillas de WhatsApp aprobadas con un PDF en el encabezado. Creá una con «Crear plantilla para facturas», enviala a aprobación y, cuando Meta la apruebe, ya se puede compartir.";
                borrador.FaltaPlantilla = true;
                return borrador;
            }
            var forma = (await CorreoSalienteService.LeerConfigAsync(cn, $"FormaDePago_UN_{datos.Unidad}", token)).Trim();
            borrador.Plantillas = plantillas.Select(p => new ComprobanteWhatsAppPlantilla { IdPlantilla = p.IdPlantilla, Nombre = NombrePlantilla(p), Cuerpo = p.CuerpoTexto }).ToList();
            borrador.Valores = plantillas.ToDictionary(p => p.IdPlantilla, p => ValoresWhatsAppComprobante(p, datos, forma));
            borrador.IdPlantilla = plantillas.Any(p => p.IdPlantilla == config.IdPlantillaWhatsApp) ? config.IdPlantillaWhatsApp : plantillas[0].IdPlantilla;
            return borrador;
        }, ct);

    public Task<ComprobanteMailResultado> EnviarWhatsAppComprobanteAsync(string tc, string idComprobante, string telefono, long idPlantilla, CancellationToken ct = default)
        => ExecuteAsync("EnviarWhatsApp", async (cn, ctx, token) =>
        {
            if (conversaciones is null || conversacionesConfig is null)
                return new ComprobanteMailResultado { Enviado = false, Mensaje = "WhatsApp no está disponible en este servidor." };
            var datos = await DatosMailAsync(cn, ctx, tc, idComprobante, token);
            var config = await LeerMailConfigAsync(cn, token);
            var destinoCliente = ReclamoSaldosPlantilla.NormalizarTelefono(telefono);
            if (destinoCliente.Length == 0)
                return new ComprobanteMailResultado { Enviado = false, Mensaje = "El celular no es válido. Escribilo con código de país y de área (ej. +5492944123456)." };
            var destino = config.WhatsAppPrueba.Length > 0 ? config.WhatsAppPrueba : destinoCliente;
            var archivo = $"{datos.Tc}_{datos.IdComprobante}.pdf";
            var para = $"WhatsApp {destino}";
            var asunto = "WhatsApp";
            var texto = string.Empty;
            try
            {
                var numero = await NumeroWhatsAppEfectivoAsync(config.IdNumeroWhatsApp, token);
                var plantilla = (await PlantillasConDocumentoAsync(numero, token)).FirstOrDefault(p => p.IdPlantilla == idPlantilla)
                    ?? throw new InvalidOperationException("La plantilla elegida ya no está aprobada o no lleva un PDF en el encabezado. Elegí otra.");
                asunto = $"WhatsApp: {NombrePlantilla(plantilla)}";
                var forma = (await CorreoSalienteService.LeerConfigAsync(cn, $"FormaDePago_UN_{datos.Unidad}", token)).Trim();
                var valores = ValoresWhatsAppComprobante(plantilla, datos, forma);
                texto = ReclamoSaldosPlantilla.RellenarPlantilla(plantilla.CuerpoTexto, valores);
                var pdf = await documents.GeneratePdfAsync(datos.Tc, datos.IdComprobante, datos.Unidad.Length == 0 ? null : datos.Unidad, token);
                var conv = await conversaciones.CreateOrGetWhatsAppConversationAsync(new ConversacionCrearWhatsAppRequest
                { TelefonoWhatsApp = destino, IdNumeroWhatsApp = numero, UsuarioAccion = ctx.Usuario }, token);
                var msg = await conversaciones.SendTemplateMessageAsync(new ConversacionPlantillaSendRequest
                {
                    IdConversacion = conv.IdConversacion, IdPlantilla = plantilla.IdPlantilla, NombreMeta = plantilla.NombreMeta, Idioma = plantilla.Idioma,
                    EsMetaRemota = plantilla.EsMetaRemota, UsuarioAccion = ctx.Usuario, ValoresVariables = [.. valores],
                    EncabezadoArchivoNombre = archivo, EncabezadoArchivoMime = "application/pdf", EncabezadoArchivoContenido = pdf
                }, token);
                await RegistrarEnvioAsync(cn, ctx, datos, null, para, asunto, texto, archivo, "OK", token);
                var resumen = config.WhatsAppPrueba.Length > 0
                    ? $"Enviado por WhatsApp en modo prueba a {destino} (iba a {destinoCliente})."
                    : $"Enviado por WhatsApp a {destino}.";
                return new ComprobanteMailResultado { Enviado = true, Para = destino, Mensaje = $"{resumen} Estado: {msg.EstadoEnvio}. La conversación queda en Conversaciones." };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // ExecuteLoggedAsync de Conversaciones envuelve la causa real en AppUserFacingException: mostrar la causa y el código.
                var motivo = ex is AppUserFacingException { InnerException: { } causa } uf ? $"{causa.Message} (incidente {uf.ErrorCode})"
                    : ex is AppUserFacingException u ? u.UserMessage : ex.Message;
                await events.LogErrorAsync("CargaComprobantes", "EnviarWhatsApp", ex, "No se pudo compartir el comprobante por WhatsApp.",
                    new { datos.Tc, datos.IdComprobante }, ct: CancellationToken.None);
                await RegistrarEnvioAsync(cn, ctx, datos, null, para, asunto, texto, archivo, $"ERROR: {motivo}", token);
                return new ComprobanteMailResultado { Enviado = false, Para = destino, Mensaje = motivo };
            }
        }, ct);

    /// <summary>Número que envía: el configurado si sigue activo; si hay uno solo, ese; si no, null (el predeterminado de Conversaciones).</summary>
    private async Task<int?> NumeroWhatsAppEfectivoAsync(int configurado, CancellationToken ct)
    {
        if (conversacionesConfig is null) return null;
        var activos = (await conversacionesConfig.GetWhatsAppNumerosAsync(ct)).Where(n => n.Activo && !string.IsNullOrWhiteSpace(n.PhoneNumberId)).ToList();
        if (configurado > 0 && activos.Any(n => n.IdNumero == configurado)) return configurado;
        return activos.Count == 1 ? activos[0].IdNumero : null;
    }

    /// <summary>Plantillas aprobadas de la cuenta del número que envía, con encabezado DOCUMENT y sin componentes que AlfaCore no completa.</summary>
    private async Task<List<ConversacionPlantillaDto>> PlantillasConDocumentoAsync(int? numero, CancellationToken ct)
    {
        if (conversaciones is null) return [];
        var lista = await conversaciones.GetTemplatesAsync(new ConversacionPlantillaFilters { EstadoMeta = "APPROVED", IdNumeroWhatsApp = numero }, ct);
        var salida = new List<ConversacionPlantillaDto>();
        foreach (var p in lista.Where(p => p.Activa && string.Equals(p.EstadoMeta, "APPROVED", StringComparison.OrdinalIgnoreCase)
                     && WhatsAppTemplateValidation.RequiereDocumento(p)
                     && WhatsAppTemplateValidation.UnsupportedReason(p, documentoDisponible: true).Length == 0))
            // El listado no trae qué variable va en cada {{N}}: se lee el detalle.
            salida.Add(await conversaciones.GetTemplateAsync(p.IdPlantilla, ct) ?? p);
        return salida.OrderBy(NombrePlantilla).ToList();
    }

    private static string NombrePlantilla(ConversacionPlantillaDto p) => p.NombreVisible.Length > 0 ? p.NombreVisible : p.NombreMeta;

    /// <summary>Detalle de una línea del comprobante, para la variable factura.detalle.</summary>
    public static string DetalleComprobanteWhatsApp(string tc, string idComprobante, DateTime fecha, decimal importe)
        => $"{tc} {idComprobante} del {fecha.ToString("dd/MM/yyyy", Ar)} por {ReclamoSaldosPlantilla.Dinero(importe)}";

    private static IReadOnlyList<string> ValoresWhatsAppComprobante(ConversacionPlantillaDto pl, DatosComprobanteMail d, string forma)
        => ValoresWhatsAppComprobante(pl, d.Nombre, d.Cuenta, DetalleComprobanteWhatsApp(d.Tc, d.IdComprobante, d.Fecha, d.Importe), forma);

    /// <summary>
    /// Valores {{1}}..{{N}}: por la variable asignada a cada posición en la plantilla; sin asignar, el orden por defecto
    /// nombre del cliente, detalle del comprobante, forma de pago. Meta rechaza valores vacíos: se completa con «-».
    /// </summary>
    public static IReadOnlyList<string> ValoresWhatsAppComprobante(ConversacionPlantillaDto pl, string nombre, string cuenta, string detalle, string forma)
    {
        var n = ReclamoSaldosPlantilla.ContarVariablesPlantilla(pl.CuerpoTexto);
        var porKey = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [WhatsAppTemplateVariableCatalog.ClienteNombre] = nombre.Trim(),
            [WhatsAppTemplateVariableCatalog.ContactName] = nombre.Trim(),
            [WhatsAppTemplateVariableCatalog.ClienteCodigo] = cuenta.Trim(),
            [WhatsAppTemplateVariableCatalog.FacturaDetalle] = detalle,
            [WhatsAppTemplateVariableCatalog.PagoFormaPago] = ReclamoSaldosPlantilla.LimpiarParaWhatsApp(forma),
            [WhatsAppTemplateVariableCatalog.FechaHoy] = DateTime.Today.ToString("dd/MM/yyyy", Ar),
            [WhatsAppTemplateVariableCatalog.MesActual] = DateTime.Today.ToString("MMMM 'de' yyyy", Ar),
            [WhatsAppTemplateVariableCatalog.AnioActual] = DateTime.Today.ToString("yyyy", Ar)
        };
        string[] orden = [WhatsAppTemplateVariableCatalog.ClienteNombre, WhatsAppTemplateVariableCatalog.FacturaDetalle, WhatsAppTemplateVariableCatalog.PagoFormaPago];
        var valores = new List<string>(n);
        for (var i = 1; i <= n; i++)
        {
            var key = pl.VariableMappings.TryGetValue(i, out var k) ? k : i <= orden.Length ? orden[i - 1] : string.Empty;
            if (PlantillaNombre.EsVariableDeNombre(key) && PlantillaNombre.Valor(pl.CuerpoTexto, i, nombre) is { Length: > 0 } persona) valores.Add(ReclamoSaldosPlantilla.LimpiarParaWhatsApp(persona));
            else valores.Add(porKey.TryGetValue(key, out var v) && v.Length > 0 ? ReclamoSaldosPlantilla.LimpiarParaWhatsApp(v) : "-");
        }
        return valores;
    }

    /// <summary>
    /// Celular para WhatsApp: el de un contacto encargado de pagos/cobranzas del cliente (como el Reclamo de saldos),
    /// si no el del cliente (campo FAX, donde Alfa Gestión guarda el celular), si no el de cualquier contacto del cliente.
    /// </summary>
    /// <summary>
    /// Una nota de pedido guarda el teléfono de contacto que se cargó al tomar el pedido (la cuenta suele ser
    /// Consumidor Final). Si es utilizable, se prefiere al del cliente; si no, null y se usa el de la cuenta.
    /// </summary>
    private static async Task<string?> TelefonoNotaPedidoAsync(SqlConnection cn, string tc, string idComprobante, CancellationToken ct)
    {
        if (!string.Equals(tc?.Trim(), "NP", StringComparison.OrdinalIgnoreCase)) return null;
        var telefono = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(TELEFONO, '')))
            FROM dbo.V_MV_CPTE
            WHERE LTRIM(RTRIM(TC)) = 'NP' AND LTRIM(RTRIM(IDCOMPROBANTE)) = @Id
            ORDER BY ID DESC;
            """, new { Id = idComprobante.Trim() }, cancellationToken: ct));
        return PuntoVentaNpValidacion.ContarDigitos(telefono) >= PuntoVentaNpValidacion.TelefonoMinDigitosPorDefecto ? telefono : null;
    }

    private static async Task<string> TelefonoClienteAsync(SqlConnection cn, string cuenta, CancellationToken ct)
    {
        if (cuenta.Length == 0) return string.Empty;
        var candidatos = await cn.QueryAsync<string>(new CommandDefinition("""
            SELECT Tel FROM (
                SELECT 1 Orden, LTRIM(RTRIM(ISNULL(Celular,''))) Tel FROM dbo.MA_CONTACTOS
                    WHERE ISNULL(mailPGCB,0)=1 AND LTRIM(RTRIM(CuentaRel)) = @Cuenta
                UNION ALL
                SELECT 1, LTRIM(RTRIM(ISNULL(b.Celular,''))) FROM dbo.MA_CONTACTOS_CUENTAS a JOIN dbo.MA_CONTACTOS b ON a.idcontacto=b.idcontacto
                    WHERE ISNULL(b.mailPGCB,0)=1 AND LTRIM(RTRIM(a.Cuenta)) = @Cuenta
                UNION ALL
                SELECT 2, LTRIM(RTRIM(ISNULL(FAX,''))) FROM dbo.Vt_Clientes WHERE LTRIM(RTRIM(CODIGO)) = @Cuenta
                UNION ALL
                SELECT 3, LTRIM(RTRIM(ISNULL(Celular,''))) FROM dbo.MA_CONTACTOS WHERE LTRIM(RTRIM(CuentaRel)) = @Cuenta
            ) t WHERE Tel <> '' ORDER BY Orden;
            """, new { Cuenta = cuenta.Trim() }, cancellationToken: ct));
        return candidatos.Select(ReclamoSaldosPlantilla.NormalizarTelefono).FirstOrDefault(t => t.Length > 0) ?? string.Empty;
    }
}
