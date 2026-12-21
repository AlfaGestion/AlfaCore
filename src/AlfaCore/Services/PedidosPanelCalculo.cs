using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Paso del circuito en el que está un pedido dentro del tablero «Pedidos y producción».</summary>
public enum PedidoPanelEstado { Nuevo, EnPreparacion, ListoParaReunir, Listo, BultosReunidos, Entregado }

public sealed record PedidoPanelItem(PedidoTablero Pedido, PedidoSectorPedido? Sectores, PedidoPanelEstado Estado, string Turno, bool Vencido);

public sealed record PedidoPanelSector(string Sector, int Pedidos, int Pendientes, int Esperan);

public sealed record PedidoPanelConsolidado(string Sector, string Articulo, string Descripcion, string Unidad, decimal Cantidad, int Pedidos);

/// <summary>Arma el tablero del día a partir de los pedidos y de lo que cada sector tiene que preparar. Sin acceso a datos.</summary>
public static class PedidosPanelCalculo
{
    public static PedidoPanelEstado Estado(PedidoTablero p, PedidoSectorPedido? s)
    {
        if (p.Finalizada) return PedidoPanelEstado.Entregado;
        if (s is { Partes.Count: > 0 })
        {
            if (s.TodosReunidos) return PedidoPanelEstado.BultosReunidos;
            if (s.TodosTerminados) return PedidoPanelEstado.ListoParaReunir;
        }
        if (p.EstadoGuardado == PedidoEstado.Listo) return PedidoPanelEstado.Listo;
        return p.EstadoGuardado is PedidoEstado.Planificado or PedidoEstado.EnProduccion || s?.Partes.Any(x => x.Terminado) == true
            ? PedidoPanelEstado.EnPreparacion
            : PedidoPanelEstado.Nuevo;
    }

    public static string Texto(PedidoPanelEstado e) => e switch
    {
        PedidoPanelEstado.Nuevo => "Nuevo",
        PedidoPanelEstado.EnPreparacion => "En preparación",
        PedidoPanelEstado.ListoParaReunir => "Listo para reunir",
        PedidoPanelEstado.Listo => "Listo",
        PedidoPanelEstado.BultosReunidos => "Bultos reunidos",
        _ => "Entregado"
    };

    /// <summary>Número del paso (1 Mandar a producción, 2 Preparar, 3 Reunir, 4 Entregar) y qué falta. Es informativo: mandar a producción y preparar se hacen por día, y el saldo se cobra en el punto de venta.</summary>
    public static (int Paso, string Accion) ProximoPaso(PedidoPanelItem i) => i.Estado switch
    {
        PedidoPanelEstado.Nuevo => (1, "Sin mandar a producción"),
        PedidoPanelEstado.EnPreparacion => (2, "En preparación"),
        PedidoPanelEstado.ListoParaReunir => (3, "Listo para reunir"),
        PedidoPanelEstado.Listo or PedidoPanelEstado.BultosReunidos => (4, i.Pedido.Saldo > 0m ? "Entregar y cobrar saldo en el punto de venta" : "Entregar"),
        _ => (0, "")
    };

    /// <summary>Junta cada pedido con sus partes por sector. Los anulados no entran; vencido es el que ya pasó su hora sin estar listo.</summary>
    public static List<PedidoPanelItem> Items(IEnumerable<PedidoTablero> pedidos, IEnumerable<PedidoSectorPedido> sectores, DateTime ahora, int horaCorte)
    {
        var porId = sectores.GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First());
        return pedidos.Where(p => !p.Anulada).Select(p =>
        {
            var s = porId.GetValueOrDefault(p.Id);
            var estado = Estado(p, s);
            var vencido = estado is PedidoPanelEstado.Nuevo or PedidoPanelEstado.EnPreparacion && p.FechaEntrega is { } f && f.TimeOfDay > TimeSpan.Zero && f < ahora;
            var turno = s?.Turno ?? PedidoSectorCalculo.Turno(p.FechaEntrega, horaCorte);
            return new PedidoPanelItem(p, s, estado, turno, vencido);
        }).OrderByDescending(x => x.Vencido).ThenBy(x => x.Pedido.FechaEntrega).ThenBy(x => x.Pedido.IdComprobante).ToList();
    }

    private static bool Igual(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Por sector: pedidos en los que participa, partes sin cerrar y cuántas esperan algo de otro sector.</summary>
    public static List<PedidoPanelSector> PorSector(IEnumerable<PedidoPanelItem> items)
        => items.Where(i => i.Sectores is not null)
            .SelectMany(i => i.Sectores!.Partes.Select(parte => (Pedido: i.Sectores!, Parte: parte)))
            .GroupBy(x => x.Parte.Sector, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new PedidoPanelSector(
                g.Key, g.Count(), g.Count(x => !x.Parte.Terminado),
                g.Count(x => !x.Parte.Terminado && x.Pedido.Entrantes(g.Key).Any(l => l.Estado != PedidoInternoEstado.Recibido))))
            .OrderBy(x => x.Sector, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Total a preparar por sector y artículo de las partes que todavía no se cerraron.</summary>
    public static List<PedidoPanelConsolidado> Consolidado(IEnumerable<PedidoPanelItem> items, string sector)
        => items.Where(i => i.Sectores is not null && i.Estado != PedidoPanelEstado.Entregado)
            .SelectMany(i => i.Sectores!.Partes.Where(p => !p.Terminado && (sector.Length == 0 || Igual(p.Sector, sector)))
                .SelectMany(p => p.Lineas.Select(l => (i.Pedido.Id, p.Sector, Linea: l))))
            .GroupBy(x => (x.Sector, x.Linea.Articulo, x.Linea.Unidad))
            .Select(g => new PedidoPanelConsolidado(g.Key.Sector, g.Key.Articulo, g.First().Linea.Descripcion, g.Key.Unidad,
                g.Sum(x => x.Linea.Cantidad), g.Select(x => x.Id).Distinct().Count()))
            .OrderBy(x => x.Sector, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Descripcion, StringComparer.CurrentCultureIgnoreCase).ToList();
}
