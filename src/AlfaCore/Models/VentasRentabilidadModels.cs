namespace AlfaCore.Models;

/// <summary>Agrupaciones de la pantalla de rentabilidad de ventas (whitelist: cada clave tiene su SQL fijo).</summary>
public static class VentasRentabilidadAgrupaciones
{
    public const string Articulo = "articulo";
    public const string Rubro = "rubro";
    public const string Familia = "familia";
    public const string Marca = "marca";
    public const string Proveedor = "proveedor";
    public const string Cliente = "cliente";
    public const string Vendedor = "vendedor";
    public const string Categoria = "categoria";
    public const string Zona = "zona";

    public static readonly IReadOnlyList<(string Clave, string Titulo)> Todas =
    [
        (Articulo, "Artículo"), (Rubro, "Rubro"), (Familia, "Familia"), (Marca, "Marca"),
        (Proveedor, "Proveedor"), (Cliente, "Cliente"), (Categoria, "Categoría de cliente"), (Zona, "Zona"), (Vendedor, "Vendedor")
    ];

    public static string Normalizar(string? clave)
        => Todas.Any(x => string.Equals(x.Clave, clave, StringComparison.OrdinalIgnoreCase)) ? clave!.ToLowerInvariant() : Articulo;

    public static string Titulo(string? clave)
        => Todas.FirstOrDefault(x => x.Clave == Normalizar(clave)).Titulo;
}

/// <summary>Contra qué período se compara cada fila de la rentabilidad.</summary>
public static class VentasRentabilidadComparaciones
{
    public const string Anterior = "anterior";
    public const string Anio = "anio";

    public static string? Normalizar(string? clave)
        => string.Equals(clave, Anterior, StringComparison.OrdinalIgnoreCase) ? Anterior
         : string.Equals(clave, Anio, StringComparison.OrdinalIgnoreCase) ? Anio
         : null;

    /// <summary>Variación relativa (null si no hay base para comparar).</summary>
    public static decimal? Variacion(decimal actual, decimal anterior)
        => anterior == 0 ? null : (actual - anterior) / Math.Abs(anterior);
}

public sealed class VentasRentabilidadFilaDto
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public decimal Cantidad { get; init; }
    /// <summary>Venta neta sin IVA por renglón (misma base que la pantalla Artículos).</summary>
    public decimal Venta { get; init; }
    /// <summary>Venta de los renglones con costo (guardado o estimado): base de la utilidad y del margen.</summary>
    public decimal VentaConCosto { get; init; }
    public decimal Costo { get; init; }
    public decimal VentaCostoEstimado { get; init; }
    public decimal VentaSinCosto { get; init; }
    public int Comprobantes { get; init; }

    public decimal Utilidad => VentaConCosto - Costo;
    /// <summary>Margen sobre la venta (utilidad / venta con costo).</summary>
    public decimal? MargenVenta => VentaConCosto == 0 ? null : Utilidad / VentaConCosto;
    /// <summary>Recargo sobre el costo (utilidad / costo).</summary>
    public decimal? MarkupCosto => Costo == 0 ? null : Utilidad / Costo;
    public decimal Participacion { get; set; }

    // Período comparado (0 si no se pidió comparación).
    public decimal VentaAnterior { get; init; }
    public decimal VentaConCostoAnterior { get; init; }
    public decimal CostoAnterior { get; init; }
    public decimal UtilidadAnterior => VentaConCostoAnterior - CostoAnterior;
    public decimal DiferenciaVenta => Venta - VentaAnterior;
    public decimal? VariacionVenta => VentasRentabilidadComparaciones.Variacion(Venta, VentaAnterior);
    public decimal? VariacionUtilidad => VentasRentabilidadComparaciones.Variacion(Utilidad, UtilidadAnterior);
}

public sealed class VentasRentabilidadDto
{
    public string Agrupacion { get; init; } = VentasRentabilidadAgrupaciones.Articulo;
    /// <summary>Nivel de familia agrupado (0 = familia completa del artículo).</summary>
    public int NivelFamilia { get; init; }
    /// <summary>Cantidad de niveles de familia de la base (2 dígitos por nivel).</summary>
    public int NivelesFamilia { get; init; }
    public IReadOnlyList<VentasRentabilidadFilaDto> Filas { get; init; } = [];
    /// <summary>true si había más filas que el máximo devuelto (los totales igual son del período completo).</summary>
    public bool Recortado { get; init; }

    public decimal Venta { get; init; }
    public decimal VentaConCosto { get; init; }
    public decimal Costo { get; init; }
    public decimal VentaCostoEstimado { get; init; }
    public decimal VentaSinCosto { get; init; }
    public decimal Utilidad => VentaConCosto - Costo;
    public decimal? MargenVenta => VentaConCosto == 0 ? null : Utilidad / VentaConCosto;
    public decimal? MarkupCosto => Costo == 0 ? null : Utilidad / Costo;

    /// <summary>"anterior", "anio" o null si no se comparó.</summary>
    public string? Comparacion { get; init; }
    public DateTime? ComparadoDesde { get; init; }
    public DateTime? ComparadoHasta { get; init; }
    public decimal VentaAnterior { get; init; }
    public decimal VentaConCostoAnterior { get; init; }
    public decimal CostoAnterior { get; init; }
    public decimal UtilidadAnterior => VentaConCostoAnterior - CostoAnterior;
    public decimal? VariacionVenta => VentasRentabilidadComparaciones.Variacion(Venta, VentaAnterior);
    public decimal? VariacionUtilidad => VentasRentabilidadComparaciones.Variacion(Utilidad, UtilidadAnterior);
}
