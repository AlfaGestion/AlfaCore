using AlfaCore.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace AlfaCore.Services;

/// <summary>Datos para armar enlaces al Portal Cliente. <see cref="Problema"/> no vacío = no se puede generar.</summary>
public sealed record PortalClienteEnlaceContexto(string UrlPortal, string IdWeb, int IdBase, string Problema);

/// <summary>
/// Enlace personal al Portal Cliente sin usuario ni clave (autologin reutilizable con vencimiento), para la
/// marca &lt;PORTAL&gt; de los mails: Reclamo de saldos y mail de facturación. La URL pública sale de
/// Conversaciones → Configuración y la empresa/base de ALFA_CENTRAL según la sesión activa.
/// </summary>
public sealed class PortalClienteEnlaceService(ISessionService sessions, IConversacionesConfigService conversacionesConfig,
    ICentralBasesService centralBases, ICentralClientesService centralClientes, IPortalClienteAutoLoginService portalAutoLogin)
{
    public const string Marca = "<PORTAL>";

    public async Task<PortalClienteEnlaceContexto> ResolverAsync(CancellationToken ct = default)
    {
        var baseUrl = ((await conversacionesConfig.GetWhatsAppConfigAsync(ct)).PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (baseUrl.Length == 0)
            return new("", "", 0, $"Falta la URL pública del sistema (Conversaciones → Configuración): {Marca} se envía vacío.");
        var idBase = sessions.GetActiveSession()?.BaseId ?? 0;
        var baseCentral = idBase > 0 ? await centralBases.GetByIdAsync(idBase, ct) : null;
        var cliente = baseCentral is { IdCliente.Length: > 0 } ? await centralClientes.GetByIdClienteAsync(baseCentral.IdCliente, ct) : null;
        var idWeb = cliente?.IdWeb?.Trim() ?? string.Empty;
        if (idBase <= 0 || idWeb.Length == 0)
            return new("", "", 0, $"No se pudo resolver la empresa/base para el enlace del portal: {Marca} se envía vacío.");
        return new($"{baseUrl}/{Uri.EscapeDataString(idWeb)}/{idBase}/portal-cliente", idWeb, idBase, "");
    }

    /// <summary>Crea el enlace (escribe el token en la base): usar solo al enviar de verdad, nunca en vistas previas.</summary>
    public Task<string> GenerarAsync(PortalClienteEnlaceContexto contexto, string cuenta, string nombre, string emails, int dias, CancellationToken ct = default)
    {
        var email = (emails ?? string.Empty).Split(';', ',')[0].Trim();
        return portalAutoLogin.GenerarEnlaceAsync(new PortalClienteGenerarAutoLoginRequestDto
        {
            CodigoCliente = cuenta.Trim(), RazonSocial = nombre, Email = email, IdWeb = contexto.IdWeb, IdBase = contexto.IdBase,
            UrlBasePortal = email.Length == 0 ? contexto.UrlPortal : QueryHelpers.AddQueryString(contexto.UrlPortal, "email", email),
            ExpiracionMinutos = Math.Max(1, dias) * 24 * 60, Reutilizable = true
        }, ct);
    }

    /// <summary>Enlace de ejemplo para vistas previas y simulaciones (no crea ningún token).</summary>
    public static string Ejemplo(PortalClienteEnlaceContexto contexto) => contexto.UrlPortal + "/acceso?token=SE-GENERA-AL-ENVIAR";
}
