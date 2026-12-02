using System.Net;
using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface ISolicitudBajaService
{
    Task<SolicitudBajaResultado> RegistrarAsync(SolicitudBajaRequest request, CancellationToken ct = default);

    /// <summary>Pedidos para Administrar → Bajas. <paramref name="estado"/> vacío = todos. Más nuevos primero.</summary>
    Task<IReadOnlyList<SolicitudBajaDto>> ListarAsync(string? estado, CancellationToken ct = default);

    /// <summary>Marca un pedido como PROCESADA o RECHAZADA (o lo vuelve a PENDIENTE) con una observación.</summary>
    Task CambiarEstadoAsync(string codigo, string estado, string? observaciones, string usuario, CancellationToken ct = default);
}

/// <summary>
/// Botón de baja y botón de arrepentimiento de la web pública (Defensa del Consumidor). Registra el
/// pedido en ALFA_CENTRAL.dbo.SOLICITUD_BAJA_WEB con un código de trámite, se lo manda al cliente por
/// email y avisa a ALFA NET (VentaOnline:EmailAvisosBaja) para que lo procese a mano.
/// No da de baja nada automáticamente. Ver docs/modulos/venta-online.md.
/// </summary>
public sealed class SolicitudBajaService(
    IConfiguration configuration,
    IHttpContextAccessor httpContextAccessor,
    CorreoSalienteService correo,
    IAppEventService appEvents) : ISolicitudBajaService
{
    private const string ModuleName = "VentaOnline";
    private const int MaximoPorIpPorHora = 5;
    // Sin letras ni números que se confundan al dictarlos (0/O, 1/I/L).
    private const string AlfabetoCodigo = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private string CentralConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaCentral'.");

    public async Task<SolicitudBajaResultado> RegistrarAsync(SolicitudBajaRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        SolicitudBajaRequest datos;
        try
        {
            datos = Normalizar(request);
        }
        catch (InvalidOperationException ex)
        {
            return new SolicitudBajaResultado { Success = false, Message = ex.Message };
        }

        var codigo = GenerarCodigo(datos.Tipo, DateTime.UtcNow);

        // Robot que completó el campo oculto: se le responde como si nada, sin guardar ni mandar mails.
        if (datos.Trampa.Length > 0)
            return new SolicitudBajaResultado { Success = true, Codigo = codigo };

        var ip = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
        try
        {
            await using var central = new SqlConnection(CentralConnectionString);
            await central.OpenAsync(ct);

            if (await central.ExecuteScalarAsync<int>(new CommandDefinition(CentralSolicitudesBajaSchema.VerificacionSql, cancellationToken: ct)) == 0)
                await central.ExecuteAsync(new CommandDefinition(CentralSolicitudesBajaSchema.Script, commandTimeout: 120, cancellationToken: ct));

            if (!string.IsNullOrWhiteSpace(ip))
            {
                var recientes = await central.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(1) FROM dbo.SOLICITUD_BAJA_WEB WHERE Ip = @Ip AND FechaUtc >= DATEADD(HOUR, -1, GETUTCDATE());",
                    new { Ip = ip }, cancellationToken: ct));
                if (recientes >= MaximoPorIpPorHora)
                    return new SolicitudBajaResultado
                    {
                        Success = false,
                        Message = "Recibimos varios pedidos desde esta conexión. Esperá un rato o escribinos por WhatsApp."
                    };
            }

            await central.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.SOLICITUD_BAJA_WEB (Codigo, Tipo, Nombre, Email, Cuit, Telefono, Servicio, Motivo, Ip)
                VALUES (@Codigo, @Tipo, @Nombre, @Email, @Cuit, @Telefono, @Servicio, @Motivo, @Ip);
                """, new
            {
                Codigo = codigo,
                datos.Tipo,
                datos.Nombre,
                datos.Email,
                Cuit = NullSiVacio(datos.Cuit),
                Telefono = NullSiVacio(datos.Telefono),
                Servicio = NullSiVacio(datos.Servicio),
                Motivo = NullSiVacio(datos.Motivo),
                Ip = ip
            }, cancellationToken: ct));

            await appEvents.LogAuditAsync(ModuleName, $"Solicitud{datos.Tipo}", "ALFA_CENTRAL.SOLICITUD_BAJA_WEB", codigo,
                $"Pedido de {Titulo(datos.Tipo).ToLowerInvariant()} recibido desde la web.",
                new { datos.Nombre, datos.Email, datos.Servicio }, ct);

            var emailEnviado = await EnviarEmailsAsync(central, datos, codigo, ct);
            if (emailEnviado)
                await central.ExecuteAsync(new CommandDefinition(
                    "UPDATE dbo.SOLICITUD_BAJA_WEB SET AvisoEnviado = 1 WHERE Codigo = @Codigo;", new { Codigo = codigo }, cancellationToken: ct));

            return new SolicitudBajaResultado { Success = true, Codigo = codigo, EmailEnviado = emailEnviado };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var incidente = await appEvents.LogErrorAsync(ModuleName, $"Solicitud{datos.Tipo}", ex,
                "No se pudo registrar el pedido de baja o arrepentimiento.", new { datos.Email, datos.Tipo }, ct: ct);
            return new SolicitudBajaResultado
            {
                Success = false,
                IncidentId = incidente,
                Message = "No pudimos registrar tu pedido. Probá de nuevo en unos minutos o escribinos por WhatsApp."
            };
        }
    }

    public async Task<IReadOnlyList<SolicitudBajaDto>> ListarAsync(string? estado, CancellationToken ct = default)
    {
        var filtro = (estado ?? string.Empty).Trim().ToUpperInvariant();
        await using var central = new SqlConnection(CentralConnectionString);
        await central.OpenAsync(ct);
        if (await central.ExecuteScalarAsync<int>(new CommandDefinition(CentralSolicitudesBajaSchema.VerificacionSql, cancellationToken: ct)) == 0)
            return [];

        var filas = await central.QueryAsync<SolicitudBajaDto>(new CommandDefinition("""
            SELECT TOP (500) Codigo, Tipo, Nombre, Email, Cuit, Telefono, Servicio, Motivo, Estado, AvisoEnviado,
                   FechaUtc, ProcesadaPor, FechaProceso, Observaciones
            FROM dbo.SOLICITUD_BAJA_WEB
            WHERE @Estado = '' OR Estado = @Estado
            ORDER BY FechaUtc DESC;
            """, new { Estado = filtro }, cancellationToken: ct));
        return filas.ToList();
    }

    public async Task CambiarEstadoAsync(string codigo, string estado, string? observaciones, string usuario, CancellationToken ct = default)
    {
        var nuevo = (estado ?? string.Empty).Trim().ToUpperInvariant();
        if (!SolicitudBajaEstado.EsValido(nuevo))
            throw new InvalidOperationException("El estado no es válido.");

        await using var central = new SqlConnection(CentralConnectionString);
        await central.OpenAsync(ct);
        var filas = await central.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.SOLICITUD_BAJA_WEB
            SET Estado = @Estado,
                Observaciones = @Observaciones,
                ProcesadaPor = CASE WHEN @Estado = 'PENDIENTE' THEN NULL ELSE @Usuario END,
                FechaProceso = CASE WHEN @Estado = 'PENDIENTE' THEN NULL ELSE GETDATE() END
            WHERE Codigo = @Codigo;
            """, new
        {
            Codigo = (codigo ?? string.Empty).Trim().ToUpperInvariant(),
            Estado = nuevo,
            Observaciones = NullSiVacio(Recortar(observaciones, 1000)),
            Usuario = Recortar(usuario, 100)
        }, cancellationToken: ct));
        if (filas == 0)
            throw new InvalidOperationException("No se encontró ese pedido.");

        await appEvents.LogAuditAsync(ModuleName, "SolicitudBajaEstado", "ALFA_CENTRAL.SOLICITUD_BAJA_WEB", codigo,
            $"Pedido marcado {nuevo}.", new { observaciones }, ct);
    }

    /// <summary>Mail al cliente con el código y aviso a ALFA NET. Si falla, el pedido igual queda registrado.</summary>
    private async Task<bool> EnviarEmailsAsync(SqlConnection central, SolicitudBajaRequest datos, string codigo, CancellationToken ct)
    {
        var cuenta = correo.CuentaAlfaNet("ALFA NET");
        if (cuenta is null)
        {
            await appEvents.LogErrorAsync(ModuleName, "SolicitudBajaEmail",
                new InvalidOperationException("Falta configurar RegistroPublico:Email* en el servidor."),
                "El pedido quedó registrado pero no se pudo mandar el email.", new { codigo }, AppEventSeverity.Warning, ct);
            return false;
        }

        try
        {
            await correo.EnviarAsync(central, cuenta, [datos.Email], $"{Titulo(datos.Tipo)}: código de trámite {codigo}",
                ArmarEmailCliente(datos, codigo), [], ct);

            var aviso = (configuration["VentaOnline:EmailAvisosBaja"] ?? string.Empty).Trim();
            if (CorreoSalienteService.EsMailValido(aviso))
                await correo.EnviarAsync(central, cuenta, [aviso], $"[Web] {Titulo(datos.Tipo)} {codigo} — {datos.Nombre}",
                    ArmarEmailAviso(datos, codigo), [], ct);

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await appEvents.LogErrorAsync(ModuleName, "SolicitudBajaEmail", ex,
                "El pedido quedó registrado pero no se pudo mandar el email.", new { codigo }, AppEventSeverity.Warning, ct);
            return false;
        }
    }

    internal static SolicitudBajaRequest Normalizar(SolicitudBajaRequest r)
    {
        var tipo = (r.Tipo ?? string.Empty).Trim().ToUpperInvariant();
        if (!SolicitudBajaTipo.EsValido(tipo))
            throw new InvalidOperationException("El tipo de pedido no es válido.");

        var nombre = Recortar(r.Nombre, 150);
        if (nombre.Length < 3)
            throw new InvalidOperationException("Escribí tu nombre y apellido, o el nombre del negocio.");

        var email = Recortar(r.Email, 150).ToLowerInvariant();
        if (!CorreoSalienteService.EsMailValido(email))
            throw new InvalidOperationException("Revisá el email: ahí te mandamos el código de trámite.");

        var cuit = ArcaPadronSoap.SoloDigitos(r.Cuit);
        if (cuit.Length is not (0 or 11))
            throw new InvalidOperationException("El CUIT tiene que tener 11 números (o dejalo vacío).");

        return new SolicitudBajaRequest
        {
            Tipo = tipo,
            Nombre = nombre,
            Email = email,
            Cuit = cuit,
            Telefono = Recortar(r.Telefono, 40),
            Servicio = Recortar(r.Servicio, 100),
            Motivo = Recortar(r.Motivo, 1000),
            Trampa = (r.Trampa ?? string.Empty).Trim()
        };
    }

    /// <summary>Ej. "BAJ-261130-K7Q2M" o "ARR-261130-…". La fecha ayuda a ubicarlo; el final lo hace único.</summary>
    internal static string GenerarCodigo(string tipo, DateTime fechaUtc)
    {
        var prefijo = tipo == SolicitudBajaTipo.Arrepentimiento ? "ARR" : "BAJ";
        Span<char> sufijo = stackalloc char[5];
        for (var i = 0; i < sufijo.Length; i++)
            sufijo[i] = AlfabetoCodigo[RandomNumberGenerator.GetInt32(AlfabetoCodigo.Length)];
        return $"{prefijo}-{fechaUtc:yyMMdd}-{new string(sufijo)}";
    }

    internal static string Titulo(string tipo) => tipo == SolicitudBajaTipo.Arrepentimiento ? "Arrepentimiento" : "Baja";

    private static string ArmarEmailCliente(SolicitudBajaRequest d, string codigo)
    {
        var esArrep = d.Tipo == SolicitudBajaTipo.Arrepentimiento;
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Arial,sans-serif;font-size:15px;color:#10233d;max-width:560px\">");
        sb.Append($"<p>Hola {H(d.Nombre)}:</p>");
        sb.Append(esArrep
            ? "<p>Recibimos tu pedido de <strong>arrepentimiento</strong> (revocación de la contratación).</p>"
            : "<p>Recibimos tu pedido de <strong>baja</strong> del servicio.</p>");
        sb.Append($"<p style=\"font-size:18px\">Tu código de trámite es <strong>{H(codigo)}</strong>.</p>");
        sb.Append(esArrep
            ? "<p>Si contrataste hace 10 días corridos o menos, te devolvemos lo que pagaste por el mismo medio de pago. Te escribimos para confirmarlo.</p>"
            : "<p>No se te va a cobrar el período siguiente. Si queda algo pendiente para cerrar la baja, te escribimos.</p>");
        sb.Append("<p>Guardá este email. Si nos consultás por tu pedido, mencioná el código.</p>");
        sb.Append("<p>ALFA NET — Soluciones Informáticas</p></div>");
        return sb.ToString();
    }

    private static string ArmarEmailAviso(SolicitudBajaRequest d, string codigo)
    {
        var sb = new StringBuilder();
        sb.Append("<div style=\"font-family:Arial,sans-serif;font-size:14px;color:#10233d\">");
        sb.Append($"<p><strong>{H(Titulo(d.Tipo))}</strong> pedido desde la web. Código <strong>{H(codigo)}</strong>.</p><ul>");
        sb.Append($"<li>Nombre: {H(d.Nombre)}</li><li>Email: {H(d.Email)}</li>");
        sb.Append($"<li>CUIT: {H(d.Cuit.Length > 0 ? d.Cuit : "—")}</li><li>Teléfono: {H(d.Telefono.Length > 0 ? d.Telefono : "—")}</li>");
        sb.Append($"<li>Servicio: {H(d.Servicio.Length > 0 ? d.Servicio : "—")}</li><li>Motivo: {H(d.Motivo.Length > 0 ? d.Motivo : "—")}</li></ul>");
        sb.Append("<p>Queda en ALFA_CENTRAL.dbo.SOLICITUD_BAJA_WEB como PENDIENTE. Procesarlo y marcar el estado.</p></div>");
        return sb.ToString();
    }

    private static string H(string valor) => WebUtility.HtmlEncode(valor);

    private static string Recortar(string? valor, int max)
    {
        var t = (valor ?? string.Empty).Trim();
        return t.Length > max ? t[..max] : t;
    }

    private static string? NullSiVacio(string valor) => valor.Length == 0 ? null : valor;
}
