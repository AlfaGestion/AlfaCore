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

/// <summary>Un sector del maestro PROD_SECTOR. El resto de producción guarda el sector por su descripción.</summary>
public sealed class ProduccionSectorMaestro
{
    /// <summary>Hasta 4 caracteres. Numérico se alinea a la derecha y alfanumérico a la izquierda (CodigoPk). Vacío al dar de alta = el siguiente número.</summary>
    public string Codigo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    /// <summary>Orden en que se ofrecen los sectores (menor primero).</summary>
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Artículos y rubros que lo usan (solo informativo; no se graba).</summary>
    public int EnUso { get; set; }
}
