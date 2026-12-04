using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>Qué sabe la IA del envío de emails en esta consulta (sale de la configuración de la base y del permiso del usuario).</summary>
internal enum EmailEnPrompt
{
    /// <summary>La base eligió "No se mandan emails".</summary>
    NoHabilitado,
    /// <summary>La base permite emails pero el usuario no tiene el permiso.</summary>
    SinPermiso,
    /// <summary>Solo el botón "Enviar por email": la IA lo indica, no prepara nada.</summary>
    SoloBoton,
    /// <summary>La IA puede preparar el email (preparar_email); sale cuando el usuario lo confirma.</summary>
    Ia
}

/// <summary>
/// Envío de emails desde Consultas con IA. Dos caminos, según elija el cliente en la configuración:
///   - el botón "Enviar por email" de cada tabla (el usuario escribe destinatario, asunto y mensaje);
///   - la IA prepara el email (herramienta preparar_email) y queda en la respuesta como pendiente: sale recién cuando el
///     usuario lo revisa y toca Enviar. La IA nunca manda nada por su cuenta.
/// Se usa la misma cuenta de correo que el resto del sistema (<see cref="CorreoSalienteService"/>), las tablas van en Excel
/// y cada envío queda en V_MA_EMAILMOV y en la auditoría.
/// </summary>
public sealed partial class ConsultasIaService
{
    internal const int MaxDestinatarios = 10;
    internal const int MaxLargoAsunto = 200;
    internal const int MaxLargoMensaje = 5000;

    internal static EmailEnPrompt EmailParaLaIa(string modoBase, bool enviaEmails) => ConsultasIaEmailModo.Normalizar(modoBase) switch
    {
        ConsultasIaEmailModo.No => EmailEnPrompt.NoHabilitado,
        _ when !enviaEmails => EmailEnPrompt.SinPermiso,
        ConsultasIaEmailModo.Ia => EmailEnPrompt.Ia,
        _ => EmailEnPrompt.SoloBoton
    };

    /// <summary>
    /// Arma el email pedido por la IA (sin mandarlo). Devuelve lo que se le contesta a la IA y el email preparado (null si no
    /// se pudo leer). Las direcciones inválidas se descartan y se avisa; el usuario igual las ve y corrige antes de enviar.
    /// </summary>
    internal static (string ParaModelo, ConsultasIaEmailDto? Email) PrepararEmail(string argumentosJson)
    {
        JsonElement args;
        try { args = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentosJson) ? "{}" : argumentosJson).RootElement.Clone(); }
        catch (JsonException) { return (JsonSerializer.Serialize(new { error = "Los datos del email no se pudieron leer. Volvé a intentarlo." }), null); }

        string Texto(string nombre) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? string.Empty).Trim() : string.Empty;
        var adjuntar = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("adjuntar_tablas", out var adj) && adj.ValueKind == JsonValueKind.True;

        var (validos, invalidos) = CorreoSalienteService.SepararMails(Texto("para"));
        var email = new ConsultasIaEmailDto
        {
            Para = string.Join("; ", validos.Take(MaxDestinatarios)),
            Asunto = Cortar(Texto("asunto"), MaxLargoAsunto),
            Mensaje = Cortar(Texto("mensaje"), MaxLargoMensaje),
            AdjuntarTablas = adjuntar,
            Estado = ConsultasIaEmailDto.Pendiente
        };
        var avisos = new List<string>();
        if (invalidos.Count > 0) avisos.Add($"Se descartaron direcciones inválidas: {string.Join(", ", invalidos)}.");
        if (validos.Count == 0) avisos.Add("Falta el destinatario: pedile al usuario que lo complete antes de enviar.");
        if (validos.Count > MaxDestinatarios) avisos.Add($"Se dejaron los primeros {MaxDestinatarios} destinatarios.");
        return (JsonSerializer.Serialize(new
        {
            estado = "preparado_sin_enviar",
            aviso = "El email NO se envió. Quedó en pantalla para que el usuario lo revise, lo corrija si hace falta y toque 'Enviar'. Decíselo así.",
            advertencias = avisos
        }), email);
    }

    /// <summary>
    /// Fija qué tablas se adjuntan al email preparado: las de esta respuesta o, si no consultó datos, las de la última
    /// respuesta de la conversación que tenga tablas. Si no hay ninguna, va sin adjunto.
    /// </summary>
    private async Task CompletarAdjuntosAsync(SqlConnection cn, ConsultasIaEmailDto email, IReadOnlyList<ConsultasIaLlamadaDto> propias, int idConversacion, CancellationToken ct)
    {
        if (!email.AdjuntarTablas) return;
        var tablas = TablasDe(propias);
        if (tablas.Count == 0)
        {
            var anteriores = await cn.QueryAsync<(int IdMensaje, string? HerramientasJson)>(new CommandDefinition("""
                SELECT TOP (6) IdMensaje, HerramientasJson FROM dbo.CONSULTAS_IA_MENSAJE
                WHERE IdConversacion = @Id AND Error IS NULL ORDER BY IdMensaje DESC;
                """, new { Id = idConversacion }, cancellationToken: ct));
            foreach (var (id, json) in anteriores)
                if (TablasDe(Leer(json)) is { Count: > 0 } previas) { tablas = previas; email.AdjuntoDeMensaje = id; break; }
        }
        email.AdjuntarTablas = tablas.Count > 0;
        email.Adjuntos = NombresAdjuntos(tablas, DateTime.Now);
    }

    /// <summary>Las tablas que se muestran (y se adjuntan) de una respuesta: sin las búsquedas intermedias si hubo otra herramienta.</summary>
    internal static List<ConsultasIaLlamadaDto> TablasDe(IEnumerable<ConsultasIaLlamadaDto> llamadas)
    {
        var ok = llamadas.Where(h => h.Error is null && h.Columnas.Count > 0).ToList();
        return ok.Any(h => !h.EsBusqueda) ? ok.Where(h => !h.EsBusqueda).ToList() : ok;
    }

    internal static List<string> NombresAdjuntos(IReadOnlyList<ConsultasIaLlamadaDto> tablas, DateTime ahora)
    {
        var nombres = new List<string>();
        foreach (var t in tablas)
        {
            var baseNombre = new string((string.IsNullOrWhiteSpace(t.Titulo) ? t.Herramienta : t.Titulo).Trim()
                .Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : ch == ' ' ? '-' : '\0').Where(ch => ch != '\0').Take(60).ToArray());
            if (baseNombre.Length == 0) baseNombre = "consulta";
            var nombre = $"{baseNombre}-{ahora:yyyyMMdd-HHmm}.xlsx";
            for (var i = 2; nombres.Contains(nombre, StringComparer.OrdinalIgnoreCase); i++)
                nombre = $"{baseNombre}-{ahora:yyyyMMdd-HHmm}-{i}.xlsx";
            nombres.Add(nombre);
        }
        return nombres;
    }

    // ---- envío -------------------------------------------------------------------------------------------------------

    public async Task<ConsultasIaEmailResultado> EnviarEmailAsync(ConsultasIaEnvioEmailDto envio, IReadOnlyList<ConsultasIaLlamadaDto> tablas,
        CancellationToken ct = default)
    {
        await ControlarPermisoEmailAsync(ct);
        await using var cn = await AbrirAsync(ct);
        return await MandarAsync(cn, envio, TablasDe(tablas), "Boton", null, ct);
    }

    public async Task<ConsultasIaEmailResultado> ConfirmarEmailAsync(int idMensaje, ConsultasIaEnvioEmailDto envio, CancellationToken ct = default)
    {
        await ControlarPermisoEmailAsync(ct);
        await using var cn = await AbrirAsync(ct);
        if (!await ConsultasIaConfigService.TieneEmailAsync(cn, ct)) throw new InvalidOperationException(ConsultasIaConfigService.FaltaActualizacionEmail);
        var (email, json) = await LeerEmailDeMensajeAsync(cn, idMensaje, ct);
        if (email.Estado != ConsultasIaEmailDto.Pendiente)
            throw new InvalidOperationException(email.Estado == ConsultasIaEmailDto.Enviado ? "Este email ya se envió." : "Este email se descartó.");

        var tablas = new List<ConsultasIaLlamadaDto>();
        if (email.AdjuntarTablas)
        {
            var origen = email.AdjuntoDeMensaje ?? idMensaje;
            var jsonTablas = origen == idMensaje ? json : await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
                SELECT m.HerramientasJson FROM dbo.CONSULTAS_IA_MENSAJE m
                JOIN dbo.CONSULTAS_IA_CONVERSACION c ON c.IdConversacion = m.IdConversacion
                WHERE m.IdMensaje = @Id AND c.Usuario = @Usuario;
                """, new { Id = origen, Usuario }, cancellationToken: ct));
            tablas = TablasDe(Leer(jsonTablas));
        }

        var r = await MandarAsync(cn, envio, tablas, "IA", idMensaje, ct);
        email.Para = envio.Para.Trim();
        email.Asunto = envio.Asunto.Trim();
        email.Mensaje = envio.Mensaje.Trim();
        email.Resultado = r.Mensaje;
        if (r.Enviado) { email.Estado = ConsultasIaEmailDto.Enviado; email.FechaEnvio = DateTime.Now; }
        await GuardarEmailAsync(cn, idMensaje, email, ct);
        return r;
    }

    public async Task DescartarEmailAsync(int idMensaje, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct);
        if (!await ConsultasIaConfigService.TieneEmailAsync(cn, ct)) return;
        var (email, _) = await LeerEmailDeMensajeAsync(cn, idMensaje, ct);
        if (email.Estado != ConsultasIaEmailDto.Pendiente) return;
        email.Estado = ConsultasIaEmailDto.Descartado;
        await GuardarEmailAsync(cn, idMensaje, email, ct);
    }

    private async Task ControlarPermisoEmailAsync(CancellationToken ct)
    {
        await ControlarModuloAsync(ct);
        var permisos = await config.GetPermisosAsync(ct);
        if (!permisos.PuedeUsar)
            throw new InvalidOperationException("Tu usuario no tiene habilitadas las consultas con IA.");
        if (await config.GetEmailModoAsync(ct) == ConsultasIaEmailModo.No)
            throw new InvalidOperationException("En esta base no está habilitado el envío de emails desde Consultas con IA (Consultas IA > Configuración).");
        if (!permisos.EnviaEmails)
            throw new InvalidOperationException("Tu usuario no tiene permiso para enviar emails desde Consultas con IA. Pedíselo a quien administra el sistema.");
    }

    private async Task<(ConsultasIaEmailDto Email, string? HerramientasJson)> LeerEmailDeMensajeAsync(SqlConnection cn, int idMensaje, CancellationToken ct)
    {
        var fila = await cn.QuerySingleOrDefaultAsync<(string? EmailJson, string? HerramientasJson)>(new CommandDefinition("""
            SELECT m.EmailJson, m.HerramientasJson FROM dbo.CONSULTAS_IA_MENSAJE m
            JOIN dbo.CONSULTAS_IA_CONVERSACION c ON c.IdConversacion = m.IdConversacion
            WHERE m.IdMensaje = @Id AND c.Usuario = @Usuario AND c.Baja = 0;
            """, new { Id = idMensaje, Usuario }, cancellationToken: ct));
        return (LeerEmail(fila.EmailJson) ?? throw new InvalidOperationException("Esta respuesta no tiene un email preparado."), fila.HerramientasJson);
    }

    private static Task GuardarEmailAsync(SqlConnection cn, int idMensaje, ConsultasIaEmailDto email, CancellationToken ct) =>
        cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.CONSULTAS_IA_MENSAJE SET EmailJson = @Json WHERE IdMensaje = @Id;",
            new { Json = JsonSerializer.Serialize(email, Json), Id = idMensaje }, cancellationToken: ct));

    /// <summary>Valida, arma los Excel y manda. Un problema de correo no lanza: vuelve en el resultado y queda registrado.</summary>
    private async Task<ConsultasIaEmailResultado> MandarAsync(SqlConnection cn, ConsultasIaEnvioEmailDto envio, IReadOnlyList<ConsultasIaLlamadaDto> tablas,
        string origen, int? idMensaje, CancellationToken ct)
    {
        var (validos, invalidos) = CorreoSalienteService.SepararMails(envio.Para);
        if (invalidos.Count > 0)
            return new(false, $"Revisá el destinatario: {string.Join(", ", invalidos)} no es un email válido.");
        if (validos.Count == 0) return new(false, "Escribí a quién se lo mandás (podés poner varios separados por «;»).");
        if (validos.Count > MaxDestinatarios) return new(false, $"Se puede mandar a {MaxDestinatarios} destinatarios como máximo.");
        var asunto = (envio.Asunto ?? string.Empty).Trim();
        if (asunto.Length == 0) return new(false, "Escribí el asunto.");
        if (asunto.Length > MaxLargoAsunto) return new(false, $"El asunto es muy largo (máximo {MaxLargoAsunto} caracteres).");
        var mensaje = (envio.Mensaje ?? string.Empty).Trim();
        if (mensaje.Length > MaxLargoMensaje) return new(false, $"El mensaje es muy largo (máximo {MaxLargoMensaje} caracteres).");

        var ahora = DateTime.Now;
        var nombres = NombresAdjuntos(tablas, ahora);
        var adjuntos = tablas.Select((t, i) => new CorreoSalienteService.Adjunto(nombres[i], ExportarExcel(t),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")).ToList();
        var html = "<div style=\"font-family:Arial,sans-serif;font-size:14px\">" +
                   WebUtility.HtmlEncode(mensaje).Replace("\r\n", "\n").Replace("\n", "<br />") + "</div>";
        var usuarioActual = Usuario;
        var para = string.Join(";", validos);
        var listaAdjuntos = string.Join(", ", nombres);

        CorreoSalienteService.CuentaCorreo? cuenta = null;
        try
        {
            cuenta = await correo.ResolverAsync(cn, usuarioActual, ct);
            await correo.EnviarAsync(cn, cuenta, validos, asunto, html, adjuntos, ct);
            await CorreoSalienteService.RegistrarEnvioAsync(cn, cuenta, usuarioActual, string.Empty, string.Empty, string.Empty, para, asunto, mensaje, listaAdjuntos, "OK");
            await events.LogAuditAsync(Modulo, "EnviarEmail", "CONSULTAS_IA_MENSAJE", idMensaje?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                $"Email enviado desde Consultas con IA ({(origen == "IA" ? "preparado por la IA y confirmado por el usuario" : "botón Enviar por email")}).",
                new { Origen = origen, Para = para, Asunto = asunto, Adjuntos = nombres }, CancellationToken.None);
            return new(true, $"Enviado a {string.Join(", ", validos)}" + (nombres.Count > 0 ? $" con {listaAdjuntos}." : "."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or SmtpException or FormatException)
        {
            var motivo = ex is SmtpException smtp ? MotivoSmtp(smtp) : ex.Message;
            await CorreoSalienteService.RegistrarEnvioAsync(cn, cuenta, usuarioActual, string.Empty, string.Empty, string.Empty, para, asunto, mensaje, listaAdjuntos,
                Cortar($"ERROR: {motivo}", 300));
            if (ex is SmtpException)
                await events.LogErrorAsync(Modulo, "EnviarEmail", ex, motivo, new { Origen = origen, Para = para }, ct: CancellationToken.None);
            return new(false, motivo);
        }
    }

    private static string MotivoSmtp(SmtpException smtp)
    {
        var texto = smtp.InnerException?.Message ?? smtp.Message;
        if (smtp.StatusCode is SmtpStatusCode.MailboxUnavailable or SmtpStatusCode.MailboxNameNotAllowed)
            return "El servidor de correo rechazó el destinatario. Revisá la dirección.";
        if (texto.Contains("auth", StringComparison.OrdinalIgnoreCase) || texto.Contains("5.7", StringComparison.OrdinalIgnoreCase))
            return "El servidor de correo no aceptó el usuario o la clave de la cuenta de envío. Revisá la cuenta de correo de tu usuario.";
        return $"No se pudo enviar el email: {texto} Revisá la cuenta de correo (servidor, puerto, usuario y clave).";
    }

    internal static ConsultasIaEmailDto? LeerEmail(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ConsultasIaEmailDto>(json, Json); }
        catch (JsonException) { return null; }
    }

    private static string Cortar(string texto, int max) => texto.Length <= max ? texto : texto[..max];
}
