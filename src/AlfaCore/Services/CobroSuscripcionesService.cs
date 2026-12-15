using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;
using AlfaCore.Services.MercadoPagoPoint;

namespace AlfaCore.Services;

/// <summary>
/// Cobro de suscripciones de ALFA NET: avisos por mail, link de pago de Mercado Pago y registro de
/// la confirmación. Solo para los planes marcados "cobro por adelantado". Las credenciales salen de
/// la sección <c>Billing</c> de la configuración del servidor. Ver docs/modulos/cobro-suscripciones.md.
/// </summary>
public sealed class CobroSuscripcionesService(
    IConfiguration configuration,
    IBillingService billing,
    CorreoSalienteService correo,
    MercadoPagoHttpClient mercadoPago,
    IAppEventService appEvents)
{
    private const string Modulo = "CobroSuscripciones";

    private string ConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaCentral'.");

    private string AccessToken => Cfg("Billing:MercadoPagoAccessToken");
    private string UrlPublica => Cfg("Billing:UrlPublica").TrimEnd('/');
    private string ClaveEnlaces => Cfg("Billing:ClaveEnlaces") is { Length: > 0 } clave ? clave : AccessToken;
    private string DatosTransferencia => Cfg("Billing:DatosTransferencia");

    private string Cfg(string clave) => configuration[clave]?.Trim() ?? string.Empty;

    public async Task<bool> GetCobroAdelantadoAsync(int idPlan, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await CobroSuscripcionesReglas.EsAdelantadoAsync(cn, idPlan, ct).ConfigureAwait(false);
    }

    public async Task SetCobroAdelantadoAsync(int idModulo, string codigoPlan, bool adelantado, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        if (!await CobroSuscripcionesReglas.EsquemaListoAsync(cn, ct).ConfigureAwait(false))
        {
            if (!adelantado)
                return;
            throw new AppUserFacingException(
                "El plan se grabó, pero falta correr el script 2026-12-14-002 en ALFA_CENTRAL para cobrar por adelantado.",
                "COBRO_SIN_ESQUEMA");
        }

        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.Planes SET CobroAdelantado = @Adelantado WHERE IdModulo = @IdModulo AND LTRIM(RTRIM(Codigo)) = @Codigo;",
            new { Adelantado = adelantado, IdModulo = idModulo, Codigo = (codigoPlan ?? string.Empty).Trim() }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Mail de facturación de un módulo contratado, y el usuario que se propone si todavía no tiene.
    /// Null mientras no se haya corrido el script 2026-12-14-003 en ALFA_CENTRAL.
    /// </summary>
    public async Task<string?> GetEmailFacturacionAsync(string idCliente, int idModulo, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        if (!await TieneEmailFacturacionAsync(cn, ct).ConfigureAwait(false))
            return null;

        var guardado = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT TOP (1) EmailFacturacion FROM dbo.ClienteModulos WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;",
            new { IdCliente = idCliente.Trim(), IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(guardado)
            ? guardado.Trim()
            : await EmailPorDefectoAsync(cn, idCliente, ct).ConfigureAwait(false) ?? string.Empty;
    }

    public async Task SetEmailFacturacionAsync(string idCliente, int idModulo, string email, CancellationToken ct = default)
    {
        var valor = (email ?? string.Empty).Trim();
        if (valor.Length > 0 && !CorreoSalienteService.EsMailValido(valor))
            throw new AppUserFacingException("El mail de facturación no es válido.", "COBRO_EMAIL");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        if (!await TieneEmailFacturacionAsync(cn, ct).ConfigureAwait(false))
            return;
        await cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.ClienteModulos SET EmailFacturacion = NULLIF(@Email, N'') WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;",
            new { Email = valor, IdCliente = idCliente.Trim(), IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
    }

    private static async Task<bool> TieneEmailFacturacionAsync(SqlConnection cn, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int?>(new CommandDefinition(
            "SELECT COL_LENGTH(N'dbo.ClienteModulos', N'EmailFacturacion');", cancellationToken: ct)).ConfigureAwait(false) is not null;

    /// <summary>Sin mail de facturación cargado se avisa a un solo usuario del cliente (el primero por orden alfabético).</summary>
    private static async Task<string?> EmailPorDefectoAsync(SqlConnection cn, string idCliente, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM([user])) FROM dbo.users WHERE idcliente = @IdCliente AND [user] LIKE N'%_@_%._%' ORDER BY [user];",
            new { IdCliente = idCliente.Trim() }, cancellationToken: ct)).ConfigureAwait(false);

    /// <summary>Manda el aviso de cargo nuevo y el de suspensión próxima, una sola vez cada uno.</summary>
    public async Task EnviarAvisosAsync(CancellationToken ct = default)
    {
        var cuenta = correo.CuentaAlfaNet("Alfa Net");
        if (cuenta is null)
            return;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        if (!await CobroSuscripcionesReglas.EsquemaListoAsync(cn, ct).ConfigureAwait(false))
            return;

        var columnaEmail = await TieneEmailFacturacionAsync(cn, ct).ConfigureAwait(false) ? "cm.EmailFacturacion" : "CAST(NULL AS nvarchar(200))";
        var sql = $"""
            SELECT c.Id, c.IdCliente, c.Concepto, c.Importe, c.Moneda, c.FechaVencimiento, p.DiasGracia,
                   {columnaEmail} AS EmailFacturacion,
                   ISNULL(cl.nombre, '') AS ClienteNombre,
                   LTRIM(RTRIM(m.Codigo)) AS CodigoModulo,
                   CASE WHEN c.AvisoCargoUtc IS NULL THEN 0 ELSE 1 END AS EsVencimiento
            FROM dbo.Cargos c
            JOIN dbo.ClienteModulos cm ON cm.Id = c.IdClienteModulo
            JOIN dbo.Modulos m ON m.Id = cm.IdModulo
            JOIN dbo.Planes p ON p.Id = cm.IdPlan
            LEFT JOIN dbo.Clientes cl ON cl.idcliente = c.IdCliente
            WHERE p.CobroAdelantado = 1
              AND c.Estado = N'PENDIENTE'
              AND c.Importe > 0
              AND (c.AvisoCargoUtc IS NULL
                   OR (c.AvisoVencimientoUtc IS NULL AND p.DiasGracia > 0
                       AND c.FechaVencimiento < GETUTCDATE()
                       AND c.AvisoCargoUtc < DATEADD(hour, -12, GETUTCDATE())));
            """;
        var cargos = (await cn.QueryAsync<CargoAviso>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false)).ToArray();

        foreach (var cargo in cargos)
        {
            try
            {
                var enlace = Enlace(cargo.Id, cargo.Moneda);
                if (enlace is null && DatosTransferencia.Length == 0)
                {
                    await appEvents.LogErrorAsync(Modulo, "EnviarAvisos",
                        new InvalidOperationException("Falta configurar Billing:MercadoPagoAccessToken y Billing:UrlPublica, o Billing:DatosTransferencia."),
                        "No se avisó un cargo: no hay forma de pago configurada.", new { cargo.Id }, AppEventSeverity.Warning, ct).ConfigureAwait(false);
                    return;
                }

                var email = !string.IsNullOrWhiteSpace(cargo.EmailFacturacion)
                    ? cargo.EmailFacturacion.Trim()
                    : await EmailPorDefectoAsync(cn, cargo.IdCliente, ct).ConfigureAwait(false);
                if (email is null)
                {
                    await appEvents.LogErrorAsync(Modulo, "EnviarAvisos", new InvalidOperationException("Cliente sin email."),
                        "No se avisó un cargo: el cliente no tiene un email cargado.", new { cargo.Id, cargo.IdCliente }, AppEventSeverity.Warning, ct).ConfigureAwait(false);
                    continue;
                }

                var asunto = cargo.EsVencimiento ? "Tu pago está vencido: el servicio se va a suspender" : "Tenés un pago disponible de Alfa Net";
                await correo.EnviarAsync(cn, cuenta, [email], asunto, CuerpoAviso(cargo, enlace), [], ct).ConfigureAwait(false);

                var columna = cargo.EsVencimiento ? "AvisoVencimientoUtc" : "AvisoCargoUtc";
                await cn.ExecuteAsync(new CommandDefinition(
                    $"UPDATE dbo.Cargos SET {columna} = GETUTCDATE() WHERE Id = @Id;", new { cargo.Id }, cancellationToken: ct)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await appEvents.LogErrorAsync(Modulo, "EnviarAvisos", ex, "No se pudo avisar un cargo.",
                    new { cargo.Id }, AppEventSeverity.Warning, ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Crea en Mercado Pago el pago del cargo del link y devuelve la URL a la que hay que ir. Null si el link no sirve.</summary>
    public async Task<EnlacePago?> PrepararPagoAsync(string token, CancellationToken ct = default)
    {
        var idCargo = CobroSuscripcionesReglas.LeerToken(token, ClaveEnlaces);
        if (idCargo is null || AccessToken.Length == 0 || UrlPublica.Length == 0)
            return null;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var cargo = await cn.QuerySingleOrDefaultAsync<CargoAviso>(new CommandDefinition(
            "SELECT Id, IdCliente, Concepto, Importe, Moneda, Estado FROM dbo.Cargos WHERE Id = @Id;",
            new { Id = idCargo.Value }, cancellationToken: ct)).ConfigureAwait(false);
        if (cargo is null)
            return null;
        if (cargo.Estado == CargoEstados.Pagado)
            return new EnlacePago(null, "Este pago ya está registrado. ¡Gracias!");
        if (cargo.Estado is not (CargoEstados.Pendiente or CargoEstados.Vencido) || cargo.Moneda != MonedaValores.Ars)
            return null;

        var retorno = $"{UrlPublica}/pagar/gracias";
        var body = new JsonObject
        {
            ["items"] = new JsonArray(new JsonObject
            {
                ["title"] = cargo.Concepto,
                ["quantity"] = 1,
                ["currency_id"] = "ARS",
                ["unit_price"] = cargo.Importe
            }),
            ["statement_descriptor"] = "ALFANET",
            ["external_reference"] = CobroSuscripcionesReglas.Referencia(cargo.Id),
            ["notification_url"] = $"{UrlPublica}/api/billing/mercadopago/webhook",
            ["back_urls"] = new JsonObject { ["success"] = retorno, ["pending"] = retorno, ["failure"] = retorno }
        };

        var respuesta = await mercadoPago.PostAsync("/checkout/preferences", AccessToken, body, null, ct).ConfigureAwait(false);
        var url = respuesta["init_point"]?.GetValue<string>();
        return string.IsNullOrWhiteSpace(url) ? null : new EnlacePago(url, null);
    }

    /// <summary>
    /// Procesa el aviso de un pago. Del aviso solo se usa el id: estado, importe y cargo se leen de
    /// la API de Mercado Pago con nuestra credencial.
    /// </summary>
    public async Task ProcesarPagoAsync(string idPago, CancellationToken ct = default)
    {
        if (AccessToken.Length == 0 || idPago.Length == 0 || !idPago.All(char.IsAsciiDigit))
            return;

        var pago = await mercadoPago.GetAsync($"/v1/payments/{idPago}", AccessToken, ct).ConfigureAwait(false);
        if (pago["status"]?.GetValue<string>() != "approved")
            return;

        var idCargo = CobroSuscripcionesReglas.IdCargoDeReferencia(pago["external_reference"]?.GetValue<string>());
        if (idCargo is null || pago["currency_id"]?.GetValue<string>() != "ARS")
            return;

        var importe = decimal.Parse(pago["transaction_amount"]!.ToJsonString(), CultureInfo.InvariantCulture);
        await billing.RegistrarPagoMercadoPagoAsync(idCargo.Value, idPago, importe, ct).ConfigureAwait(false);
    }

    private string? Enlace(int idCargo, string moneda)
        => moneda == MonedaValores.Ars && AccessToken.Length > 0 && UrlPublica.Length > 0
            ? $"{UrlPublica}/pagar/{CobroSuscripcionesReglas.CrearToken(idCargo, ClaveEnlaces)}"
            : null;

    private string CuerpoAviso(CargoAviso cargo, string? enlace)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        var importe = $"{cargo.Moneda} {cargo.Importe.ToString("#,##0.00", CultureInfo.GetCultureInfo("es-AR"))}";
        var suspension = cargo.FechaVencimiento.Date.AddDays(cargo.DiasGracia);
        var boton = enlace is null
            ? string.Empty
            : $"""
                <p style="margin:24px 0 8px;"><a href="{E(enlace)}" style="background:#009ee3;color:#fff;padding:12px 22px;border-radius:8px;text-decoration:none;">Pagar con Mercado Pago</a></p>
                <p style="color:#5b6b80;font-size:13px;margin:0 0 16px;">El botón te lleva a la página de pago de Mercado Pago, donde elegís cómo pagar. Si no se abre, copiá este link en el navegador: {E(enlace)}</p>
                """;
        var guia = string.Equals(cargo.CodigoModulo, ConsultasIaClaves.CodigoModuloConector, StringComparison.OrdinalIgnoreCase) && UrlPublica.Length > 0
            ? $"""<p>Cuando esté pago, conectalo a ChatGPT o Claude con esta guía: <a href="{E(UrlPublica)}/conector-ia/guia">{E(UrlPublica)}/conector-ia/guia</a>.</p>"""
            : string.Empty;
        var transferencia = DatosTransferencia.Length == 0
            ? string.Empty
            : $"<p>Si preferís transferir: <strong>{E(DatosTransferencia)}</strong>. Respondé este mail con el comprobante.</p>";

        return $"""
            <!DOCTYPE html>
            <html lang="es"><head><meta charset="utf-8" /></head>
            <body style="font-family:Segoe UI,Arial,sans-serif;color:#142133;">
              <p>Hola {E(cargo.ClienteNombre)}.</p>
              <p>{E(cargo.Concepto)}: <strong>{E(importe)}</strong>.</p>
              <p>Para que el servicio no se corte, pagalo antes del <strong>{suspension:dd/MM/yyyy}</strong>.</p>
              {boton}
              {transferencia}
              {guia}
              <p style="color:#5b6b80;font-size:13px;">Si ya lo pagaste, no hace falta que hagas nada más.</p>
            </body></html>
            """;
    }

    public sealed record EnlacePago(string? Url, string? Mensaje);

    private sealed class CargoAviso
    {
        public int Id { get; set; }
        public string IdCliente { get; set; } = string.Empty;
        public string Concepto { get; set; } = string.Empty;
        public decimal Importe { get; set; }
        public string Moneda { get; set; } = string.Empty;
        public string Estado { get; set; } = string.Empty;
        public DateTime FechaVencimiento { get; set; }
        public int DiasGracia { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string? EmailFacturacion { get; set; }
        public string? CodigoModulo { get; set; }
        public bool EsVencimiento { get; set; }
    }
}
