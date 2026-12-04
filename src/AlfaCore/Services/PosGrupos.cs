namespace AlfaCore.Services;

/// <summary>Grupo de la botonera ("Panadería", "Cafetería"): un nombre y los rubros que reúne. Es propio del punto de venta.</summary>
public sealed record PosGrupo(string Id, string Nombre, int? Color, IReadOnlyList<string> Rubros);

/// <summary>
/// Navegación por grupos y rubros. Los grupos solo organizan la botonera: no cambian la familia ni el rubro de
/// ningún artículo. El orden de los grupos, de los rubros de cada uno y de sus artículos es el de la botonera.
/// </summary>
public static class PosGrupos
{
    /// <summary>Clave de distribución de la fila de grupos.</summary>
    public const string Barra = "@GRUPOS@";
    /// <summary>Rubros del puesto que no están en ningún grupo: se muestran juntos para que nada desaparezca.</summary>
    public const string IdOtros = "@OTROS";
    public const string NombreOtros = "Otros";
    public const int LargoId = 12;

    private static readonly StringComparer Comparador = StringComparer.OrdinalIgnoreCase;

    /// <summary>Clave de distribución de la fila de rubros de un grupo.</summary>
    public static string Clave(string idGrupo) => "@G:" + idGrupo.Trim();

    /// <summary>
    /// Grupos a mostrar: cada uno con sus rubros que el puesto vende (en el orden del puesto), sin los vacíos y
    /// con «Otros» al final si quedó algún rubro sin grupo. Sin grupos configurados devuelve una lista vacía.
    /// </summary>
    public static List<PosGrupo> Efectivos(IReadOnlyList<PosGrupo> configurados, IReadOnlyList<string> rubrosDelPuesto)
    {
        if (configurados.Count == 0)
            return [];

        var rubros = rubrosDelPuesto.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(Comparador).ToList();
        var libres = rubros.ToHashSet(Comparador);
        var resultado = new List<PosGrupo>();
        foreach (var grupo in configurados)
        {
            var propios = grupo.Rubros.Select(x => x.Trim()).ToHashSet(Comparador);
            var visibles = rubros.Where(x => propios.Contains(x) && libres.Remove(x)).ToList();
            if (visibles.Count > 0)
                resultado.Add(grupo with { Rubros = visibles });
        }
        var sueltos = rubros.Where(libres.Contains).ToList();
        if (sueltos.Count > 0)
            resultado.Add(new PosGrupo(IdOtros, NombreOtros, null, sueltos));
        return resultado;
    }

    /// <summary>
    /// Propone grupos a partir de las familias: cada rubro va entero a la familia donde tiene más artículos.
    /// Los artículos sin familia no opinan; un rubro sin ninguno con familia queda sin grupo.
    /// </summary>
    public static List<PosGrupo> DesdeFamilias(IReadOnlyList<string> rubrosDelPuesto,
        IEnumerable<(string IdRubro, string IdFamilia, string Familia)> articulos)
    {
        var porRubro = articulos
            .Where(x => !string.IsNullOrWhiteSpace(x.IdRubro) && !string.IsNullOrWhiteSpace(x.IdFamilia))
            .GroupBy(x => x.IdRubro.Trim(), Comparador)
            .ToDictionary(g => g.Key, g => g
                .GroupBy(x => x.IdFamilia.Trim(), Comparador)
                .OrderByDescending(f => f.Count()).ThenBy(f => f.Key, Comparador)
                .Select(f => (Id: f.Key, Nombre: f.Select(x => x.Familia?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n))))
                .First(), Comparador);

        return rubrosDelPuesto.Select(x => x.Trim())
            .Where(porRubro.ContainsKey)
            .GroupBy(x => porRubro[x].Id, Comparador)
            .OrderBy(g => g.Key, Comparador)
            .Select(g => new PosGrupo(
                g.Key.Length > LargoId ? g.Key[..LargoId] : g.Key,
                porRubro[g.First()].Nombre ?? $"Familia {g.Key}",
                null,
                g.ToList()))
            .ToList();
    }

    /// <summary>Deja los grupos listos para grabar: con nombre, código único y cada rubro en un solo grupo.</summary>
    public static List<PosGrupo> Normalizar(IReadOnlyList<PosGrupo> grupos)
    {
        var ids = new HashSet<string>(Comparador);
        var rubros = new HashSet<string>(Comparador);
        var resultado = new List<PosGrupo>();
        foreach (var grupo in grupos)
        {
            var nombre = (grupo.Nombre ?? string.Empty).Trim();
            if (nombre.Length == 0)
                continue;
            var id = (grupo.Id ?? string.Empty).Trim();
            if (id.Length is 0 or > LargoId || id.StartsWith('@') || !ids.Add(id))
                id = NuevoId(ids);
            resultado.Add(new PosGrupo(id, nombre.Length > 60 ? nombre[..60] : nombre, grupo.Color,
                grupo.Rubros.Select(x => x.Trim()).Where(x => x.Length > 0 && rubros.Add(x)).ToList()));
        }
        return resultado;
    }

    /// <summary>Código de grupo libre (G1, G2…); lo agrega a <paramref name="usados"/>.</summary>
    public static string NuevoId(ISet<string> usados)
    {
        var n = 1;
        while (!usados.Add($"G{n}"))
            n++;
        return $"G{n}";
    }

    /// <summary>
    /// Artículos de la vista «Todos» de un grupo: seguidos rubro por rubro, en el orden de los rubros y, dentro de
    /// cada uno, en el orden configurado de ese rubro. Sin huecos ni separadores.
    /// </summary>
    public static List<string> Todos(IEnumerable<string?> rubrosEnOrden,
        IReadOnlyDictionary<string, List<string>> articulosPorRubro, Func<string, IReadOnlyList<string?>?> grillaDeRubro)
    {
        var usados = new HashSet<string>(Comparador);
        var resultado = new List<string>();
        foreach (var rubro in rubrosEnOrden.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()))
        {
            var propios = articulosPorRubro.GetValueOrDefault(rubro) ?? [];
            var grilla = grillaDeRubro(rubro) ?? propios;
            resultado.AddRange(grilla.Where(x => x is not null && usados.Add(x)).Select(x => x!));
        }
        return resultado;
    }
}
