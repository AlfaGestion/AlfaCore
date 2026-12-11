using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Equivalente web de FrmAsistenteConfig.frm (solapas Datos empresa / Logo y Estilo). Ver
/// ConfiguracionGeneralService para el detalle de qué clave de TA_CONFIGURACION corresponde a
/// cada campo -- son las mismas que usa el form de escritorio, verificadas contra el .frm y
/// contra datos reales, no inventadas.
/// </summary>
public interface IConfiguracionGeneralService
{
    Task<ConfiguracionEmpresaDto> GetEmpresaAsync(CancellationToken ct = default);

    Task SaveEmpresaAsync(ConfiguracionEmpresaDto dto, string? usuarioAccion, CancellationToken ct = default);

    Task<IReadOnlyList<ConfiguracionCondIvaOptionDto>> GetCondicionesIvaAsync(CancellationToken ct = default);

    Task<ConfiguracionLogoDto> GetLogoInfoAsync(CancellationToken ct = default);

    Task SaveLogoOpcionesAsync(ConfiguracionLogoDto dto, CancellationToken ct = default);

    /// <summary>Bytes del logo actual (TA_LOGOS.IMAGEN), o null si no hay logo cargado.</summary>
    Task<byte[]?> GetLogoBytesAsync(CancellationToken ct = default);

    /// <summary>
    /// Logo actual como data URL, leído con la conexión de la sesión activa (la misma con la que se guarda).
    /// Las pantallas lo usan en lugar de /api/configuracion-general/logo, que se pide por HTTP fuera del circuito
    /// y puede resolver otra base. Null si no hay logo.
    /// </summary>
    Task<string?> GetLogoDataUrlAsync(CancellationToken ct = default);

    Task SaveLogoAsync(byte[] contenido, CancellationToken ct = default);

    Task DeleteLogoAsync(CancellationToken ct = default);

    /// <summary>Correo saliente general de la empresa (una sola cuenta para toda la instalación,
    /// salvo que un usuario tenga la suya propia en Usuarios → Email propio).</summary>
    Task<ConfiguracionEmailDto> GetEmailAsync(CancellationToken ct = default);

    Task SaveEmailAsync(ConfiguracionEmailDto dto, CancellationToken ct = default);

    /// <summary>Qué secciones del Portal Cliente están habilitadas (Inicio y Mi cuenta son fijas,
    /// no se leen acá). También contiene el email interno que recibe los avisos de nuevos pedidos.
    /// Se lee tanto desde la administración (Configuración General → Ventas)
    /// como, de forma anónima vía SetWebhookOverride, desde el propio Portal Cliente público.</summary>
    Task<ConfiguracionVentasPortalClienteDto> GetVentasPortalClienteAsync(CancellationToken ct = default);

    Task SaveVentasPortalClienteAsync(ConfiguracionVentasPortalClienteDto dto, CancellationToken ct = default);

    /// <summary>Catálogo de claves "Cfg" que usa el maestro de Artículos (MVP). Ver
    /// ConfiguracionArticulosDto para el detalle de qué controla cada una.</summary>
    Task<ConfiguracionArticulosDto> GetArticulosAsync(CancellationToken ct = default);

    Task SaveArticulosAsync(ConfiguracionArticulosDto dto, CancellationToken ct = default);
}
