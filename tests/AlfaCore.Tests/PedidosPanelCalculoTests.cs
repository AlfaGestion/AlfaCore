using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PedidosPanelCalculoTests
{
    private static readonly DateTime Ahora = new(2026, 12, 24, 11, 0, 0);

    private static PedidoTablero Pedido(int id, PedidoEstado estado = PedidoEstado.Nuevo, int hora = 12, decimal importe = 1000, decimal anticipo = 0)
        => new() { Id = id, IdComprobante = id.ToString(), EstadoGuardado = estado, FechaEntrega = Ahora.Date.AddHours(hora), Importe = importe, Anticipo = anticipo };

    private static PedidoSectorPedido Partes(int id, params (string Sector, bool Terminado, bool Reunido)[] partes)
        => new()
        {
            Id = id, Turno = "Mañana",
            Partes = partes.Select(x => new PedidoSectorParte
            {
                Sector = x.Sector,
                Lineas = [new PedidoSectorLinea { Articulo = "1", Descripcion = "Triple", Cantidad = 10, Unidad = "UN" }],
                Cierre = x.Terminado ? new PedidoSectorCierre { Bultos = 1, Reunido = x.Reunido } : null
            }).ToList()
        };

    [Fact]
    public void ElEstadoSigueElCierreDeLosSectores()
    {
        var p = Pedido(1, PedidoEstado.EnProduccion);
        Assert.Equal(PedidoPanelEstado.EnPreparacion, PedidosPanelCalculo.Estado(p, Partes(1, ("A", true, false), ("B", false, false))));
        Assert.Equal(PedidoPanelEstado.ListoParaReunir, PedidosPanelCalculo.Estado(p, Partes(1, ("A", true, false), ("B", true, true))));
        Assert.Equal(PedidoPanelEstado.BultosReunidos, PedidosPanelCalculo.Estado(p, Partes(1, ("A", true, true))));
        Assert.Equal(PedidoPanelEstado.Nuevo, PedidosPanelCalculo.Estado(Pedido(2), null));
        Assert.Equal(PedidoPanelEstado.Listo, PedidosPanelCalculo.Estado(Pedido(3, PedidoEstado.Listo), null));
        Assert.Equal(PedidoPanelEstado.Entregado, PedidosPanelCalculo.Estado(new PedidoTablero { Finalizada = true }, null));
    }

    [Fact]
    public void VencidoEsElQuePasoSuHoraSinEstarListoYElCobroDefineLaAccion()
    {
        var items = PedidosPanelCalculo.Items(
            [Pedido(1, hora: 9), Pedido(2, PedidoEstado.Listo, hora: 9), Pedido(3, PedidoEstado.Listo, anticipo: 1000), new PedidoTablero { Id = 4, Anulada = true }],
            [], Ahora, 13);
        Assert.Equal(3, items.Count);
        Assert.True(items.Single(x => x.Pedido.Id == 1).Vencido);
        Assert.False(items.Single(x => x.Pedido.Id == 2).Vencido);
        Assert.Equal((4, "Entregar y cobrar saldo en el punto de venta"), PedidosPanelCalculo.ProximoPaso(items.Single(x => x.Pedido.Id == 2)));
        Assert.Equal((4, "Entregar"), PedidosPanelCalculo.ProximoPaso(items.Single(x => x.Pedido.Id == 3)));
    }

    [Fact]
    public void SumaPorSectorSoloLoQueNoSeCerro()
    {
        var items = PedidosPanelCalculo.Items([Pedido(1), Pedido(2)],
            [Partes(1, ("Sandwichería", false, false)), Partes(2, ("Sandwichería", false, false), ("Cocina", true, false))], Ahora, 13);
        var total = Assert.Single(PedidosPanelCalculo.Consolidado(items, ""));
        Assert.Equal(20, total.Cantidad);
        Assert.Equal(2, total.Pedidos);
        var cocina = PedidosPanelCalculo.PorSector(items).Single(x => x.Sector == "Cocina");
        Assert.Equal((1, 0), (cocina.Pedidos, cocina.Pendientes));
    }
}
