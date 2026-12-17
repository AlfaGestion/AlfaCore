using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Lo que hace falta saber de un artículo para repartir el trabajo: su unidad y, si se elabora en un sector, cuál.</summary>
public sealed record ArticuloProduccion(string Unidad, bool EsProduccion, string Sector);

/// <summary>Un sector le prepara <see cref="Cantidad"/> de <see cref="Articulo"/> a otro sector.</summary>
public sealed record TransferenciaInterna(string Origen, string Destino, string Articulo, decimal Cantidad);

/// <summary>Reglas puras de los pedidos internos entre sectores.</summary>
public static class PedidoInternoCalculo
{
    public const int MaxNiveles = 10;

    /// <summary>
    /// Transferencias que genera un pedido. Lo que se le entrega al cliente se prepara en su sector; si su fórmula lleva un artículo
    /// de producción de OTRO sector, ese sector se lo prepara al primero (y así hacia abajo). Un pack (fórmula sin marca de producción)
    /// solo reparte: sus componentes se entregan al cliente desde su propio sector. Los artículos sin sector no generan nada.
    /// </summary>
    public static List<TransferenciaInterna> Calcular(
        IEnumerable<(string Articulo, decimal Cantidad)> lineas, IEnumerable<FormulaRenglon> renglones,
        IReadOnlyDictionary<string, ArticuloProduccion> articulos, IReadOnlyList<UnidadEquivalencia> equivalencias)
    {
        var comparador = StringComparer.OrdinalIgnoreCase;
        var formulas = renglones.Where(x => x.Cantidad != 0 && !x.Insumo.StartsWith('*')).ToLookup(x => x.Padre, comparador);
        var acumulado = new Dictionary<(string, string, string), decimal>(new TuplaComparador());

        bool Produce(string a) => articulos.TryGetValue(a, out var i) && i.EsProduccion;
        string Sector(string a) => articulos.TryGetValue(a, out var i) ? i.Sector.Trim() : "";
        decimal EnUnidadDelHijo(FormulaRenglon r, decimal cantidad)
            => articulos.TryGetValue(r.Insumo, out var h) ? ProduccionPlanCalculo.Convertir(r.Insumo, cantidad, r.Unidad, h.Unidad, equivalencias) ?? cantidad : cantidad;

        void Elaborar(string articulo, decimal cantidad, int nivel)
        {
            if (nivel > MaxNiveles) return;
            foreach (var r in formulas[articulo])
            {
                if (comparador.Equals(r.Insumo, articulo) || !Produce(r.Insumo)) continue;
                var necesita = EnUnidadDelHijo(r, cantidad * r.Cantidad);
                var origen = Sector(r.Insumo);
                var destino = Sector(articulo);
                if (origen.Length > 0 && destino.Length > 0 && !string.Equals(origen, destino, StringComparison.CurrentCultureIgnoreCase))
                {
                    var clave = (origen, destino, r.Insumo);
                    acumulado[clave] = acumulado.GetValueOrDefault(clave) + necesita;
                }
                Elaborar(r.Insumo, necesita, nivel + 1);
            }
        }

        void Entregar(string articulo, decimal cantidad, int nivel)
        {
            if (nivel > MaxNiveles || cantidad <= 0) return;
            if (Produce(articulo)) { Elaborar(articulo, cantidad, 0); return; }
            foreach (var r in formulas[articulo])
                if (!comparador.Equals(r.Insumo, articulo)) Entregar(r.Insumo, EnUnidadDelHijo(r, cantidad * r.Cantidad), nivel + 1);
        }

        foreach (var (articulo, cantidad) in lineas) Entregar(articulo, cantidad, 0);
        return acumulado.Select(x => new TransferenciaInterna(x.Key.Item1, x.Key.Item2, x.Key.Item3, Math.Round(x.Value, 4)))
            .OrderBy(x => x.Origen, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Destino, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Articulo).ToList();
    }

    /// <summary>Agrupa por ruta (origen → destino), en el orden de los sectores configurados.</summary>
    public static List<PedidoInternoRuta> Rutas(IEnumerable<PedidoInternoLinea> lineas, IReadOnlyList<string> ordenSectores)
    {
        int Pos(string s) { var i = ordenSectores.ToList().FindIndex(x => string.Equals(x, s, StringComparison.CurrentCultureIgnoreCase)); return i < 0 ? int.MaxValue : i; }
        return lineas.GroupBy(x => (Origen: x.Origen.ToUpperInvariant(), Destino: x.Destino.ToUpperInvariant()))
            .Select(g => new PedidoInternoRuta
            {
                Origen = g.First().Origen, Destino = g.First().Destino,
                Lineas = g.OrderBy(x => x.FechaEntrega).ThenBy(x => x.IdComprobante).ThenBy(x => x.Descripcion).ToList()
            })
            .OrderBy(r => Pos(r.Origen)).ThenBy(r => Pos(r.Destino)).ToList();
    }

    /// <summary>Lo que falta recibir en un sector antes de poder cerrar su parte del pedido, en texto para mostrar.</summary>
    public static string? FaltaRecibir(IEnumerable<PedidoInternoLinea> entrantes)
    {
        var faltan = entrantes.Where(x => x.Estado != PedidoInternoEstado.Recibido).ToList();
        if (faltan.Count == 0) return null;
        return "Falta recibir: " + string.Join("; ", faltan.Select(x =>
            $"{x.Cantidad:0.##} {x.Descripcion} de {x.Origen}" + (x.Estado == PedidoInternoEstado.Pendiente ? " (todavía no lo enviaron)" : " (enviado, confirmá la recepción)"))) + ".";
    }

    private sealed class TuplaComparador : IEqualityComparer<(string, string, string)>
    {
        public bool Equals((string, string, string) a, (string, string, string) b)
            => StringComparer.OrdinalIgnoreCase.Equals(a.Item1, b.Item1) && StringComparer.OrdinalIgnoreCase.Equals(a.Item2, b.Item2) && StringComparer.OrdinalIgnoreCase.Equals(a.Item3, b.Item3);
        public int GetHashCode((string, string, string) t)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(t.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(t.Item2), StringComparer.OrdinalIgnoreCase.GetHashCode(t.Item3));
    }
}
