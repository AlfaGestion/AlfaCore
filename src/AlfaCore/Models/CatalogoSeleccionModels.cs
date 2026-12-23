namespace AlfaCore.Models;

/// <summary>Artículo y cantidad elegidos en el catálogo cuando se usa como selector desde otra pantalla (p. ej. la carga de comprobantes).</summary>
public sealed record CatalogoSeleccionLinea(string IdArticulo, decimal Cantidad);
