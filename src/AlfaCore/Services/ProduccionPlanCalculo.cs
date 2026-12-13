using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Renglón de una fórmula: cuánto insumo lleva una unidad del padre.</summary>
public sealed record FormulaRenglon(string Padre, string Insumo, decimal Cantidad, string Unidad);

/// <summary>Datos de un insumo. PorPorcentaje: su fórmula parte stock (no se elabora con ella).</summary>
public sealed record InsumoDatos(string Descripcion, string Unidad, decimal Stock, bool PorPorcentaje = false);

/// <summary>Fila de S_TA_EQUIV.</summary>
public sealed record UnidadEquivalencia(string Articulo, string Unidad, string UnidadEquiv, decimal Coeficiente);

/// <summary>Reglas puras del plan de producción (docs/produccion/PLAN.md, sección 3).</summary>
public static class ProduccionPlanCalculo
{
    /// <summary>
    /// Necesidad = pedidos + venta esperada + mínimo − stock − OP pendientes. Un stock negativo no está ordenado:
    /// se toma como 0 para no pedir fabricar de más por un faltante contable.
    /// </summary>
    public static decimal Necesidad(decimal pedidos, decimal ventaEsperada, decimal minimo, decimal stock, decimal opPendientes)
    {
        var n = Math.Max(pedidos, 0m) + Math.Max(ventaEsperada, 0m) + Math.Max(minimo, 0m) - Math.Max(stock, 0m) - Math.Max(opPendientes, 0m);
        return n > 0m ? n : 0m;
    }

    /// <summary>Redondea hacia arriba a un múltiplo de la tanda (sin tanda, a la unidad entera).</summary>
    public static decimal AProducir(decimal necesidad, decimal tanda)
    {
        if (necesidad <= 0m) return 0m;
        if (tanda > 0m) return Math.Ceiling(necesidad / tanda) * tanda;
        return Math.Ceiling(necesidad);
    }

    /// <summary>Venta esperada: unidades de las últimas N semanas en el mismo día de la semana, sobre N.</summary>
    public static decimal VentaEsperada(decimal unidadesMismoDia, int semanas)
        => semanas > 0 ? Math.Round(Math.Max(unidadesMismoDia, 0m) / semanas, 2) : 0m;

    /// <summary>Convierte una cantidad entre las unidades de un artículo; null si no hay equivalencia.</summary>
    public static decimal? Convertir(string articulo, decimal cantidad, string desde, string hasta, IEnumerable<UnidadEquivalencia> equivalencias)
    {
        if (desde.Length == 0 || hasta.Length == 0 || Igual(desde, hasta)) return cantidad;
        foreach (var e in equivalencias)
        {
            if (e.Coeficiente <= 0 || !Igual(e.Articulo, articulo)) continue;
            if (Igual(e.Unidad, hasta) && Igual(e.UnidadEquiv, desde)) return cantidad / e.Coeficiente;
            if (Igual(e.Unidad, desde) && Igual(e.UnidadEquiv, hasta)) return cantidad * e.Coeficiente;
        }
        return null;
    }

    /// <summary>
    /// Materias primas de lo que se va a producir, abriendo las fórmulas de todos los niveles. Un insumo con fórmula
    /// (una masa, un relleno) se muestra como «se elabora» y solo se abre por lo que no alcanza a cubrir su stock.
    /// </summary>
    public static List<ProduccionPlanInsumo> AbrirFormulas(
        IReadOnlyDictionary<string, decimal> producir, IEnumerable<FormulaRenglon> renglones,
        IReadOnlyDictionary<string, InsumoDatos> datos, IReadOnlyList<UnidadEquivalencia> equivalencias)
    {
        var comparador = StringComparer.OrdinalIgnoreCase;
        var formulas = renglones.Where(x => x.Cantidad != 0).ToLookup(x => x.Padre, comparador);
        var propios = producir.Where(x => x.Value > 0).GroupBy(x => x.Key, comparador).ToDictionary(g => g.Key, g => g.Sum(x => x.Value), comparador);
        var seAbre = (string a) => formulas[a].Any() && !(datos.TryGetValue(a, out var d) && d.PorPorcentaje);

        // Orden en que cada artículo queda después de todos los que lo usan; los renglones que cierran un ciclo se ignoran.
        var orden = new List<string>();
        var vistos = new HashSet<string>(comparador);
        var camino = new HashSet<string>(comparador);
        var ciclos = new HashSet<(string, string)>();
        void Recorrer(string articulo)
        {
            if (!vistos.Add(articulo)) return;
            camino.Add(articulo);
            if (propios.ContainsKey(articulo) || seAbre(articulo))
                foreach (var r in formulas[articulo])
                {
                    if (camino.Contains(r.Insumo)) ciclos.Add((articulo.ToUpperInvariant(), r.Insumo.ToUpperInvariant()));
                    else Recorrer(r.Insumo);
                }
            camino.Remove(articulo);
            orden.Add(articulo);
        }
        foreach (var a in propios.Keys) Recorrer(a);
        orden.Reverse();

        var necesidad = new Dictionary<string, List<Cubeta>>(comparador);
        var resultado = new List<ProduccionPlanInsumo>();
        foreach (var articulo in orden)
        {
            var d = datos.GetValueOrDefault(articulo) ?? new InsumoDatos("", "", 0m);
            var cubetas = necesidad.GetValueOrDefault(articulo) ?? [];
            var elabora = seAbre(articulo);
            foreach (var c in cubetas)
                resultado.Add(new ProduccionPlanInsumo
                {
                    Articulo = articulo, Descripcion = d.Descripcion, Unidad = c.Unidad, Stock = d.Stock,
                    Necesario = Math.Round(c.Cantidad, 4), SeElabora = elabora && !c.SinEquivalencia,
                    Aviso = c.SinEquivalencia ? $"No hay equivalencia entre {c.Unidad} y {d.Unidad}: su fórmula no se abrió." : ""
                });

            var enUnidad = cubetas.Where(c => !c.SinEquivalencia).Sum(c => c.Cantidad);
            var propio = propios.GetValueOrDefault(articulo);
            var falta = elabora ? Math.Max(enUnidad - Math.Max(d.Stock, 0m) - propio, 0m) : 0m;
            var abrir = propio + falta;
            if (abrir <= 0) continue;
            foreach (var r in formulas[articulo])
                if (!ciclos.Contains((articulo.ToUpperInvariant(), r.Insumo.ToUpperInvariant())))
                    Sumar(r.Insumo, r.Cantidad * abrir, r.Unidad);
        }
        return resultado.OrderByDescending(x => x.SeElabora).ThenByDescending(x => x.Falta).ThenBy(x => x.Descripcion).ToList();

        void Sumar(string insumo, decimal cantidad, string unidad)
        {
            if (!necesidad.TryGetValue(insumo, out var cubetas)) necesidad[insumo] = cubetas = [];
            var d = datos.GetValueOrDefault(insumo);
            // Lo que se elabora se cuenta en la unidad del artículo, que es la de su fórmula y la de su stock.
            var elabora = seAbre(insumo);
            var destino = elabora && d is { Unidad.Length: > 0 } ? d.Unidad : cubetas.FirstOrDefault()?.Unidad ?? unidad;
            var convertida = Convertir(insumo, cantidad, unidad, destino, equivalencias);
            var sinEquivalencia = convertida is null;
            var clave = sinEquivalencia ? unidad : destino;
            var cubeta = cubetas.FirstOrDefault(c => Igual(c.Unidad, clave) && c.SinEquivalencia == (sinEquivalencia && elabora));
            if (cubeta is null) cubetas.Add(cubeta = new Cubeta(clave, sinEquivalencia && elabora));
            cubeta.Cantidad += convertida ?? cantidad;
        }
    }

    private static bool Igual(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private sealed class Cubeta(string unidad, bool sinEquivalencia)
    {
        public string Unidad { get; } = unidad;
        public bool SinEquivalencia { get; } = sinEquivalencia;
        public decimal Cantidad { get; set; }
    }
}
