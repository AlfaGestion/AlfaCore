using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Criterio con el que se ordenan y detectan los artículos más vendidos.</summary>
public static class PuntoVentaTopCriterio
{
    /// <summary>Clave de TA_CONFIGURACION con el criterio elegido.</summary>
    public const string Clave = "PV_TOP_CRITERIO";
    /// <summary>En cuántos comprobantes se vendió (no distorsiona por kilos o fracciones).</summary>
    public const string Frecuencia = "FRECUENCIA";
    public const string Cantidad = "CANTIDAD";
    public const string Importe = "IMPORTE";

    public static readonly IReadOnlyList<string> Todos = [Frecuencia, Cantidad, Importe];

    /// <summary>Normaliza el texto; cualquier valor desconocido o vacío vuelve a FRECUENCIA.</summary>
    public static string Normalizar(string? valor)
    {
        var v = (valor ?? string.Empty).Trim().ToUpperInvariant();
        return v is Cantidad or Importe ? v : Frecuencia;
    }

    public static string Etiqueta(string criterio) => Normalizar(criterio) switch
    {
        Cantidad => "Cantidad vendida",
        Importe => "Importe vendido",
        _ => "Frecuencia (comprobantes)"
    };

    /// <summary>Ordena de mayor a menor según el criterio; los empates se desempatan con los otros dos y por descripción.</summary>
    public static IOrderedEnumerable<T> Ordenar<T>(IEnumerable<T> items, string? criterio, Func<T, decimal> frecuencia, Func<T, decimal> cantidad, Func<T, decimal> importe, Func<T, string> descripcion)
    {
        var c = Normalizar(criterio);
        var primero = c switch { Cantidad => cantidad, Importe => importe, _ => frecuencia };
        var segundo = c == Frecuencia ? cantidad : frecuencia;
        return items.OrderByDescending(primero).ThenByDescending(segundo).ThenByDescending(importe)
            .ThenBy(descripcion, StringComparer.CurrentCultureIgnoreCase);
    }

    public static IOrderedEnumerable<PuntoVentaArticuloVendibleDto> Ordenar(IEnumerable<PuntoVentaArticuloVendibleDto> items, string? criterio)
        => Ordenar(items, criterio, x => x.Frecuencia, x => x.CantidadVendida, x => x.TotalVendido, x => x.Descripcion);
}

public sealed record PuntoVentaCatalogoSubgrupo(string Clave, string Titulo, IReadOnlyList<PuntoVentaArticuloVendibleDto> Items);

public sealed record PuntoVentaCatalogoGrupo(string Clave, string Titulo, IReadOnlyList<PuntoVentaCatalogoSubgrupo> Subgrupos)
{
    public int Total => Subgrupos.Sum(x => x.Items.Count);
}

/// <summary>Agrupa los artículos vendibles por Familia → Rubro (o Rubro → Familia), cada grupo ordenado por más vendidos.</summary>
public static class PuntoVentaCatalogoAgrupado
{
    public static IReadOnlyList<PuntoVentaCatalogoGrupo> Agrupar(IEnumerable<PuntoVentaArticuloVendibleDto> items, bool porFamiliaPrimero, string? criterio, string? texto = null)
    {
        var filtro = (texto ?? string.Empty).Trim();
        var palabras = filtro.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var lista = items
            .Where(x => palabras.Length == 0 || palabras.All(p =>
                x.Descripcion.Contains(p, StringComparison.OrdinalIgnoreCase)
                || x.IdArticulo.Contains(p, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        string Primero(PuntoVentaArticuloVendibleDto x) => porFamiliaPrimero ? Etiqueta(x.Familia, "Sin familia") : Etiqueta(x.Rubro, "Sin rubro");
        string Segundo(PuntoVentaArticuloVendibleDto x) => porFamiliaPrimero ? Etiqueta(x.Rubro, "Sin rubro") : Etiqueta(x.Familia, "Sin familia");

        return lista
            .GroupBy(Primero, StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(g => g.Key.StartsWith("Sin ", StringComparison.Ordinal) ? 1 : 0)
            .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new PuntoVentaCatalogoGrupo(
                g.Key, g.Key,
                g.GroupBy(Segundo, StringComparer.CurrentCultureIgnoreCase)
                    .OrderBy(s => s.Key.StartsWith("Sin ", StringComparison.Ordinal) ? 1 : 0)
                    .ThenBy(s => s.Key, StringComparer.CurrentCultureIgnoreCase)
                    .Select(s => new PuntoVentaCatalogoSubgrupo(
                        $"{g.Key}|{s.Key}", s.Key,
                        PuntoVentaTopCriterio.Ordenar(s, criterio).ToList()))
                    .ToList()))
            .ToList();
    }

    private static string Etiqueta(string? valor, string vacio)
        => string.IsNullOrWhiteSpace(valor) ? vacio : valor.Trim();
}
