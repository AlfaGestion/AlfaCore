using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Lo que un pedido necesita de un artículo que se produce (los combos ya abiertos en componentes).</summary>
public sealed record PedidoDemanda(int IdCpte, string IdComprobante, DateTime? Entrega, string Articulo, decimal Cantidad, bool Listo = false);

/// <summary>Cantidad de una orden (IdOp = 0: del stock) asignada a un pedido.</summary>
public sealed record PedidoVinculo(int IdOp, int IdCpte, string IdComprobante, string Articulo, decimal Cantidad);

/// <summary>Cantidad disponible para repartir de una orden.</summary>
public sealed record OrdenDisponible(int IdOp, string Articulo, decimal Cantidad);

/// <summary>Reglas puras del vínculo entre órdenes de producción y pedidos.</summary>
public static class ProduccionVinculoCalculo
{
    /// <summary>
    /// Reparte stock libre y producción entre los pedidos, primero los de entrega más próxima. Cada pedido toma primero
    /// del stock (IdOp = 0) y el resto de las órdenes. Los pedidos ya Listos consumen stock pero no generan vínculo.
    /// </summary>
    public static List<PedidoVinculo> Asignar(
        IEnumerable<PedidoDemanda> demandas, IEnumerable<PedidoVinculo> yaVinculado,
        IReadOnlyDictionary<string, decimal> stockLibre, IEnumerable<OrdenDisponible> ordenes)
    {
        var comparador = StringComparer.OrdinalIgnoreCase;
        var cubierto = yaVinculado.GroupBy(x => (x.IdCpte, x.Articulo.ToUpperInvariant())).ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad));
        var stock = stockLibre.ToDictionary(x => x.Key, x => Math.Max(x.Value, 0m), comparador);
        var cola = ordenes.Where(x => x.Cantidad > 0).GroupBy(x => x.Articulo, comparador)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.IdOp).Select(x => new Saldo(x.IdOp, x.Cantidad)).ToList(), comparador);
        var nuevos = new List<PedidoVinculo>();

        foreach (var d in demandas.OrderByDescending(x => x.Listo).ThenBy(x => x.Entrega ?? DateTime.MaxValue).ThenBy(x => x.IdCpte))
        {
            var falta = d.Cantidad - cubierto.GetValueOrDefault((d.IdCpte, d.Articulo.ToUpperInvariant()));
            if (falta <= 0) continue;

            var delStock = Math.Min(falta, stock.GetValueOrDefault(d.Articulo));
            if (delStock > 0)
            {
                stock[d.Articulo] -= delStock;
                falta -= delStock;
                if (!d.Listo) nuevos.Add(new PedidoVinculo(0, d.IdCpte, d.IdComprobante, d.Articulo, delStock));
            }
            if (d.Listo || !cola.TryGetValue(d.Articulo, out var saldos)) continue;
            foreach (var s in saldos)
            {
                if (falta <= 0) break;
                var toma = Math.Min(falta, s.Queda);
                if (toma <= 0) continue;
                s.Queda -= toma;
                falta -= toma;
                nuevos.Add(new PedidoVinculo(s.IdOp, d.IdCpte, d.IdComprobante, d.Articulo, toma));
            }
        }
        return nuevos;
    }

    /// <summary>
    /// Estado que corresponde a un pedido según sus vínculos: Listo si está todo cubierto y sus órdenes confirmadas;
    /// En preparación si alguna orden empezó; Planificado si está todo cubierto; si no, Nuevo.
    /// Lo cubierto solo con stock queda Planificado: falta apartarlo.
    /// </summary>
    public static PedidoEstado Estado(
        IEnumerable<PedidoDemanda> demanda, IEnumerable<PedidoVinculo> vinculos, IReadOnlyDictionary<int, OpEstado> ordenes)
    {
        var vigentes = Vigentes(vinculos, ordenes).ToList();
        if (vigentes.Count == 0) return PedidoEstado.Nuevo;
        var necesita = demanda.GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase).ToList();
        var completo = necesita.Count > 0 && necesita.All(g =>
            vigentes.Where(v => string.Equals(v.Articulo, g.Key, StringComparison.OrdinalIgnoreCase)).Sum(v => v.Cantidad) >= g.Sum(x => x.Cantidad));
        var estados = vigentes.Where(x => x.IdOp > 0).Select(x => ordenes[x.IdOp]).ToList();
        if (completo && estados.Count > 0 && estados.All(x => x == OpEstado.Confirmada)) return PedidoEstado.Listo;
        if (estados.Any(x => x is OpEstado.EnProduccion or OpEstado.Confirmada)) return PedidoEstado.EnProduccion;
        return completo ? PedidoEstado.Planificado : PedidoEstado.Nuevo;
    }

    /// <summary>Porcentaje del pedido que ya está disponible: lo del stock más lo de órdenes confirmadas.</summary>
    public static int Avance(IEnumerable<PedidoDemanda> demanda, IEnumerable<PedidoVinculo> vinculos, IReadOnlyDictionary<int, OpEstado> ordenes)
    {
        var total = demanda.Sum(x => x.Cantidad);
        if (total <= 0) return 0;
        var listo = Vigentes(vinculos, ordenes).Where(x => x.IdOp == 0 || ordenes[x.IdOp] == OpEstado.Confirmada).Sum(x => x.Cantidad);
        return (int)Math.Min(Math.Floor(listo / total * 100m), 100m);
    }

    /// <summary>
    /// Si se produjo menos de lo repartido, se le saca a los últimos pedidos. Recibe los vínculos de una orden para un
    /// artículo, ya ordenados por entrega, y devuelve cuánto le queda a cada uno.
    /// </summary>
    public static List<decimal> Recortar(IReadOnlyList<decimal> asignado, decimal producido)
    {
        var queda = Math.Max(producido, 0m);
        var resultado = new List<decimal>(asignado.Count);
        foreach (var a in asignado)
        {
            var toma = Math.Min(a, queda);
            resultado.Add(toma);
            queda -= toma;
        }
        return resultado;
    }

    private static IEnumerable<PedidoVinculo> Vigentes(IEnumerable<PedidoVinculo> vinculos, IReadOnlyDictionary<int, OpEstado> ordenes)
        => vinculos.Where(v => v.Cantidad > 0 && (v.IdOp == 0 || (ordenes.TryGetValue(v.IdOp, out var e) && e != OpEstado.Anulada)));

    private sealed class Saldo(int idOp, decimal queda)
    {
        public int IdOp { get; } = idOp;
        public decimal Queda { get; set; } = queda;
    }
}
