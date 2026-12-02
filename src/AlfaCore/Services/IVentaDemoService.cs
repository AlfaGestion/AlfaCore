using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Demos públicas de la página de venta (/demo/{rubro}). Lee ALFA_CENTRAL.dbo.VentaDemos.
/// Ver docs/modulos/venta-online.md.
/// </summary>
public interface IVentaDemoService
{
    /// <summary>Demo activa de la familia, o null si no hay (tabla vacía, inactiva o sin script aplicado).</summary>
    Task<VentaDemoDto?> GetDemoActivaAsync(string familia, CancellationToken ct = default);

    /// <summary>Demo a la que pertenece el usuario central, o null si no es un usuario demo.</summary>
    Task<VentaDemoDto?> GetDemoPorLoginAsync(string? centralLogin, CancellationToken ct = default);

    /// <summary>
    /// Clave del usuario demo: primero la configuración del servidor (VentaDemo:Claves:{Familia}) y, si no
    /// está, la que guardó Administrar → Demos en VentaDemos. Nunca desde el repositorio.
    /// </summary>
    string? GetClaveDemo(VentaDemoDto demo);

    /// <summary>¿La base es una demo de venta? Para frenar envíos reales (emails) desde la demo.</summary>
    Task<bool> EsBaseDemoAsync(int idBase, CancellationToken ct = default);

    /// <summary>Olvida el cache (después de crear o cambiar una demo).</summary>
    void LimpiarCache();
}
