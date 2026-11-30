namespace AlfaCore.Models;

public sealed record PuntoVentaGrupoAdicional(
    int Id, string Nombre, bool EsUnico, bool EsQuitar, int Minimo, int Maximo,
    IReadOnlyList<PuntoVentaOpcionAdicional> Opciones);

public sealed record PuntoVentaOpcionAdicional(
    int Id, string Descripcion, decimal Precio, bool Predeterminado,
    string? IdArticuloVinculado, decimal? CantidadVinculada);

public sealed class PuntoVentaAdicionalAplicado
{
    public int IdLinea { get; set; }
    public int IdItem { get; set; }
    public string Grupo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Accion { get; set; } = string.Empty;
    public decimal PrecioAplicado { get; set; }
    public string? IdArticuloVinculado { get; set; }
    public decimal? CantidadVinculada { get; set; }
    public int Orden { get; set; }
    public string Texto => Accion == "QUITAR" ? $"SIN {Descripcion}" : $"+ {Descripcion}";
}
