namespace AlfaCore.Models;

public sealed class ProduccionSectorRubro
{
    public string Rubro { get; set; } = "";
    public string Descripcion { get; set; } = "";
    /// <summary>Artículos activos del rubro.</summary>
    public int Articulos { get; set; }
    /// <summary>De esos, cuántos tienen la marca de producción (los que entran al plan).</summary>
    public int DeProduccion { get; set; }
    public string Sector { get; set; } = "";
}

public sealed class ProduccionSectoresConfig
{
    public List<string> Sectores { get; set; } = [];
    public List<ProduccionSectorRubro> Rubros { get; set; } = [];
}
