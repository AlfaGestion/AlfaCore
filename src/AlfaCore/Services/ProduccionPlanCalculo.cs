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

    /// <summary>Tope de niveles al recorrer packs y fórmulas (los ciclos se cortan antes).</summary>
    public const int MaxNivelesDemanda = 10;

    /// <summary>
    /// Demanda de cada artículo de producción, de arriba hacia abajo: lo que piden las notas de pedido (directo o dentro
    /// de un pack) más lo que piden otras recetas que se van a producir (la prepizza que lleva la pizza). Pack = artículo
    /// marcado «Es combo» en el maestro (PROD_ARTICULO.EsCombo) y con fórmula: no se produce, solo reparte lo pedido entre
    /// sus componentes. Un artículo marcado combo que también es de producción se trata como producción. En cada nivel
    /// se descuentan stock y órdenes pendientes, así lo que se arrastra al nivel de abajo es lo que realmente se va a
    /// fabricar. Completa <see cref="ProduccionPlanLinea.Pedidos"/>, <c>ParaOtros</c>, <c>Necesidad</c> y <c>AProducir</c>.
    /// </summary>
    /// <returns>Avisos para mostrar (unidades sin equivalencia).</returns>
    public static List<string> ExplotarDemanda(
        IReadOnlyList<ProduccionPlanLinea> lineas, IReadOnlyDictionary<string, decimal> pedidos,
        IEnumerable<FormulaRenglon> renglones, IReadOnlyList<UnidadEquivalencia> equivalencias, bool ventaEsObjetivo = false, IReadOnlySet<string>? combos = null)
    {
        var comparador = StringComparer.OrdinalIgnoreCase;
        var avisos = new List<string>();
        combos ??= new HashSet<string>(comparador);
        var deProduccion = lineas.GroupBy(x => x.Articulo, comparador).ToDictionary(g => g.Key, g => g.First(), comparador);
        var formulas = renglones.Where(x => x.Cantidad != 0).ToLookup(x => x.Padre, comparador);

        // Packs: artículos marcados como combo, pedidos (o dentro de otro pack), que tienen fórmula.
        var packs = new HashSet<string>(comparador);
        void Descubrir(string articulo, int nivel)
        {
            if (nivel > MaxNivelesDemanda || deProduccion.ContainsKey(articulo) || !combos.Contains(articulo) || !formulas[articulo].Any() || !packs.Add(articulo)) return;
            foreach (var r in formulas[articulo]) Descubrir(r.Insumo, nivel + 1);
        }
        foreach (var articulo in pedidos.Keys) Descubrir(articulo, 0);

        // Un pack reparte entre sus componentes (producción u otros packs); una receta de producción, entre los
        // artículos de producción que lleva. Los demás insumos los resuelve la lista de materias primas.
        IEnumerable<FormulaRenglon> Hijos(string nodo) => formulas[nodo].Where(r =>
            !comparador.Equals(r.Insumo, nodo) && (deProduccion.ContainsKey(r.Insumo) || (packs.Contains(nodo) && packs.Contains(r.Insumo))));

        var orden = new List<string>();
        var vistos = new HashSet<string>(comparador);
        var camino = new HashSet<string>(comparador);
        void Recorrer(string nodo)
        {
            if (!vistos.Add(nodo)) return;
            camino.Add(nodo);
            foreach (var r in Hijos(nodo)) if (!camino.Contains(r.Insumo)) Recorrer(r.Insumo);
            camino.Remove(nodo);
            orden.Add(nodo);
        }
        foreach (var nodo in packs.Concat(deProduccion.Keys).ToList()) Recorrer(nodo);
        orden.Reverse();

        decimal EnUnidadDelHijo(FormulaRenglon r, decimal cantidad)
        {
            if (!deProduccion.TryGetValue(r.Insumo, out var hijo)) return cantidad;
            var c = Convertir(r.Insumo, cantidad, r.Unidad, hijo.Unidad, equivalencias);
            if (c is not null) return c.Value;
            var aviso = $"No hay equivalencia entre {r.Unidad} y {hijo.Unidad} de {hijo.Descripcion}: se tomó la cantidad de la fórmula tal cual.";
            if (!avisos.Contains(aviso)) avisos.Add(aviso);
            return cantidad;
        }

        var porPacks = new Dictionary<string, decimal>(comparador);
        var porRecetas = new Dictionary<string, decimal>(comparador);
        static void Sumar(Dictionary<string, decimal> d, string clave, decimal cantidad) => d[clave] = d.GetValueOrDefault(clave) + cantidad;

        foreach (var nodo in orden)
        {
            if (!deProduccion.TryGetValue(nodo, out var linea))
            {
                var cantidad = pedidos.GetValueOrDefault(nodo) + porPacks.GetValueOrDefault(nodo);
                if (cantidad > 0) foreach (var r in Hijos(nodo)) Sumar(porPacks, r.Insumo, EnUnidadDelHijo(r, cantidad * r.Cantidad));
                continue;
            }
            linea.Pedidos = pedidos.GetValueOrDefault(nodo) + porPacks.GetValueOrDefault(nodo);
            linea.ParaOtros = porRecetas.GetValueOrDefault(nodo);
            // Evento: la venta del año anterior incluye los encargos; el mostrador es lo que falta para llegar a ese objetivo.
            if (ventaEsObjetivo) linea.VentaEsperada = MostradorHastaObjetivo(linea.VentaEsperada, pedidos.GetValueOrDefault(nodo));
            linea.Necesidad = Necesidad(linea.Pedidos + linea.ParaOtros, linea.VentaEsperada, linea.Minimo, linea.Stock, linea.OpPendientes);
            linea.AProducir = AProducir(linea.Necesidad, linea.Tanda);
            if (linea.AProducir > 0)
                foreach (var r in Hijos(nodo)) Sumar(porRecetas, r.Insumo, EnUnidadDelHijo(r, linea.AProducir * r.Cantidad));
        }
        return avisos;
    }

    /// <summary>Lo que entra al cálculo de un turno: pedidos, venta esperada y OP pendientes por artículo.</summary>
    public sealed record TurnoEntrada(
        IReadOnlyDictionary<string, decimal> Pedidos, IReadOnlyDictionary<string, decimal> Venta, IReadOnlyDictionary<string, decimal> Op);

    /// <summary>
    /// Plan de un turno. "Tarde" arranca de lo que sobra de la mañana (stock + lo que la mañana produce − lo que consume),
    /// así no se produce dos veces lo mismo; el stock mínimo solo rige para la mañana. Deja en las líneas el resultado del turno pedido.
    /// </summary>
    public static List<string> ExplotarTurno(
        IReadOnlyList<ProduccionPlanLinea> lineas, string turno, TurnoEntrada manana, TurnoEntrada tarde,
        IEnumerable<FormulaRenglon> renglones, IReadOnlyList<UnidadEquivalencia> equivalencias, bool ventaEsObjetivo = false, IReadOnlySet<string>? combos = null)
    {
        var formulas = renglones.ToList();
        void Pasada(TurnoEntrada e)
        {
            foreach (var l in lineas) { l.VentaEsperada = e.Venta.GetValueOrDefault(l.Articulo); l.OpPendientes = e.Op.GetValueOrDefault(l.Articulo); }
        }
        if (string.IsNullOrWhiteSpace(turno))
        {
            var venta = Unir(manana.Venta, tarde.Venta); var op = Unir(manana.Op, tarde.Op);
            Pasada(new TurnoEntrada(Unir(manana.Pedidos, tarde.Pedidos), venta, op));
            return ExplotarDemanda(lineas, Unir(manana.Pedidos, tarde.Pedidos), formulas, equivalencias, ventaEsObjetivo, combos);
        }
        Pasada(manana);
        var avisos = ExplotarDemanda(lineas, manana.Pedidos, formulas, equivalencias, ventaEsObjetivo, combos);
        if (!string.Equals(turno.Trim(), PedidoSectorCalculo.TurnoTarde, StringComparison.OrdinalIgnoreCase)) return avisos;
        foreach (var l in lineas)
        {
            l.Stock = Math.Max(0m, Math.Max(l.Stock, 0m) + l.OpPendientes + l.AProducir - (l.Pedidos + l.ParaOtros + l.VentaEsperada));
            l.Minimo = 0m;
        }
        Pasada(tarde);
        return ExplotarDemanda(lineas, tarde.Pedidos, formulas, equivalencias, ventaEsObjetivo, combos);
    }

    private static Dictionary<string, decimal> Unir(IReadOnlyDictionary<string, decimal> a, IReadOnlyDictionary<string, decimal> b)
    {
        var r = new Dictionary<string, decimal>(a, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in b) r[kv.Key] = r.GetValueOrDefault(kv.Key) + kv.Value;
        return r;
    }

    /// <summary>Previsión de mostrador de un evento: objetivo total menos los encargos ya tomados (nunca negativa).</summary>
    public static decimal MostradorHastaObjetivo(decimal objetivo, decimal encargos) => Math.Max(Math.Max(objetivo, 0m) - Math.Max(encargos, 0m), 0m);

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
            {
                // El stock está en la unidad del artículo y la necesidad en la de la fórmula (fetas contra bloques de pan):
                // se pasa el stock a la unidad de la necesidad para que «falta» compare lo mismo con lo mismo.
                var stock = d.Stock;
                var aviso = c.SinEquivalencia ? $"No hay equivalencia entre {c.Unidad} y {d.Unidad}: su fórmula no se abrió." : "";
                if (!c.SinEquivalencia && d.Unidad.Length > 0 && !Igual(c.Unidad, d.Unidad))
                {
                    var convertido = Convertir(articulo, d.Stock, d.Unidad, c.Unidad, equivalencias);
                    if (convertido is not null) stock = convertido.Value;
                    else aviso = $"El stock está en {d.Unidad} y la fórmula usa {c.Unidad}, sin equivalencia: no se pudo comparar.";
                }
                resultado.Add(new ProduccionPlanInsumo
                {
                    Articulo = articulo, Descripcion = d.Descripcion, Unidad = c.Unidad, Stock = Math.Round(stock, 4),
                    Necesario = Math.Round(c.Cantidad, 4), SeElabora = elabora && !c.SinEquivalencia, Aviso = aviso
                });
            }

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
