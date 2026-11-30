namespace AlfaCore.Models;

public sealed class GrupoAdicionalConfiguracion
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Tipo { get; set; } = "UNICA";
    public string Modo { get; set; } = "AGREGAR";
    public int Minimo { get; set; }
    public int Maximo { get; set; } = 1;
    public bool Activo { get; set; } = true;
    public string Version { get; set; } = string.Empty;
    public List<OpcionAdicionalConfiguracion> Opciones { get; set; } = [];
    public List<ArticuloAdicionalConfiguracion> Articulos { get; set; } = [];
}

public sealed class OpcionAdicionalConfiguracion
{
    public int Id { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public decimal Precio { get; set; }
    public bool Predeterminado { get; set; }
    public bool Activo { get; set; } = true;
    public string? ArticuloVinculado { get; set; }
    public decimal? CantidadVinculada { get; set; }
}

public sealed class ArticuloAdicionalConfiguracion
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public short Orden { get; set; }
}

public sealed class GrupoAdicionalListado
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Modo { get; set; } = string.Empty;
    public bool Activo { get; set; }
    public int Opciones { get; set; }
    public int Articulos { get; set; }
}

public sealed record VistaAdicionales(IReadOnlyList<string> Columnas, bool AgruparPorModo)
{
    public static IReadOnlyList<string> ColumnasDisponibles { get; } = ["nombre", "modo", "opciones", "articulos", "estado"];
}
