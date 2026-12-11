using System.Text.Json.Serialization;

namespace AlfaCore.Models;

public enum ArticuloEtiquetaModelo { Articulo, Gondola }

public sealed class ArticuloEtiquetaFormatoException(string mensaje) : InvalidOperationException(mensaje);

public sealed record ArticuloEtiquetaFormato
{
    [JsonPropertyName("ancho")] public int Ancho { get; set; } = 58;
    [JsonPropertyName("alto")] public int Alto { get; set; } = 30;
    [JsonPropertyName("rollo")] public bool Rollo { get; set; }
    [JsonPropertyName("margen")] public int Margen { get; set; } = 8;
    [JsonPropertyName("separacion")] public int Separacion { get; set; } = 2;
    [JsonPropertyName("precio")] public bool Precio { get; set; }
    [JsonPropertyName("barras")] public bool Barras { get; set; } = true;
    [JsonPropertyName("codigo")] public bool Codigo { get; set; } = true;

    public static ArticuloEtiquetaFormato Predeterminado(ArticuloEtiquetaModelo modelo)
        => modelo == ArticuloEtiquetaModelo.Gondola
            ? new() { Ancho = 75, Alto = 40, Precio = true }
            : new();

    public void Validar()
    {
        if (Ancho is < 38 or > 200 || Alto is < 24 or > 120 || Margen is < 0 or > 25 || Separacion is < 0 or > 15)
            throw new ArticuloEtiquetaFormatoException("Ingresá un ancho de 38 a 200 mm, alto de 24 a 120 mm, margen de 0 a 25 mm y separación de 0 a 15 mm.");
        if (!Rollo && Ancho + 2 * Margen > 210)
            throw new ArticuloEtiquetaFormatoException("El ancho de la etiqueta y los márgenes deben entrar en una hoja A4.");
    }
}

public sealed record ArticuloEtiquetaFiltro
{
    public string Codigo { get; set; } = "";
    public string Texto { get; set; } = "";
    public string Rubro { get; set; } = "";
    public string Marca { get; set; } = "";
    public string Proveedor { get; set; } = "";
    public bool SoloCambios { get; set; }
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    public int ClasePrecio { get; set; } = 1;
    /// <summary>Código de la lista de precios de venta; vacío = precio del maestro de artículos.</summary>
    public string Lista { get; set; } = "";
}

public sealed class ArticuloEtiquetaFila
{
    public string Codigo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string CodigoBarra { get; set; } = "";
    public decimal Precio { get; set; }
    public DateTime? UltimoCambio { get; set; }
    public bool Imprimible { get; set; }
}

public sealed record ArticuloEtiquetaLista(string Codigo, string Nombre);

/// <param name="Listas">Listas de precios de venta; vacía si la base no usa listas (UsaListasDePrecios).</param>
public sealed record ArticuloEtiquetasContexto(bool PuedeConfigurar, DateTime FechaBase,
    IReadOnlyDictionary<ArticuloEtiquetaModelo, ArticuloEtiquetaFormato> Formatos,
    IReadOnlyList<ArticuloEtiquetaLista> Listas);

public sealed record ArticuloEtiquetasPagina(IReadOnlyList<ArticuloEtiquetaFila> Filas, int Total, int Imprimibles);
