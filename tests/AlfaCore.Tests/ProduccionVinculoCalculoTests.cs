using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionVinculoCalculoTests
{
    private static readonly DateTime Hoy = new(2026, 12, 12);
    private static PedidoDemanda Pide(int pedido, int hora, decimal cantidad, string articulo = "224", bool listo = false)
        => new(pedido, "NP" + pedido, Hoy.AddHours(hora), articulo, cantidad, listo);
    private static readonly Dictionary<string, decimal> SinStock = new();

    [Fact]
    public void SeRepartePrimeroElStockYDespuesLaOrdenPorFechaDeEntrega()
    {
        var v = ProduccionVinculoCalculo.Asignar([Pide(2, 18, 10), Pide(1, 9, 4)], [],
            new Dictionary<string, decimal> { ["224"] = 3 }, [new OrdenDisponible(7, "224", 8)]);
        Assert.Equal([(0, 1, 3m), (7, 1, 1m), (7, 2, 7m)], v.Select(x => (x.IdOp, x.IdCpte, x.Cantidad)));
    }

    [Fact]
    public void LoYaVinculadoNoSeVuelveAAsignarYLosListosSoloConsumenStock()
    {
        var v = ProduccionVinculoCalculo.Asignar([Pide(1, 9, 4), Pide(2, 10, 5, listo: true), Pide(3, 11, 2)],
            [new PedidoVinculo(5, 1, "NP1", "224", 4)], new Dictionary<string, decimal> { ["224"] = 6 }, []);
        Assert.Equal([(0, 3, 1m)], v.Select(x => (x.IdOp, x.IdCpte, x.Cantidad)));
    }

    [Theory]
    [InlineData(OpEstado.Planificada, 10, PedidoEstado.Planificado)]
    [InlineData(OpEstado.EnProduccion, 10, PedidoEstado.EnProduccion)]
    [InlineData(OpEstado.Confirmada, 10, PedidoEstado.Listo)]
    [InlineData(OpEstado.Confirmada, 6, PedidoEstado.EnProduccion)]
    [InlineData(OpEstado.Planificada, 6, PedidoEstado.Nuevo)]
    [InlineData(OpEstado.Anulada, 10, PedidoEstado.Nuevo)]
    public void ElEstadoDelPedidoSigueASusOrdenes(OpEstado op, int cubierto, PedidoEstado esperado)
        => Assert.Equal(esperado, ProduccionVinculoCalculo.Estado([Pide(1, 9, 10)], [new PedidoVinculo(4, 1, "NP1", "224", cubierto)],
            new Dictionary<int, OpEstado> { [4] = op }));

    [Fact]
    public void UnPedidoConDosArticulosNoEstaListoHastaQueEstanLosDos()
    {
        PedidoDemanda[] pide = [Pide(1, 9, 10), Pide(1, 9, 2, "68")];
        PedidoVinculo[] vinculos = [new(4, 1, "NP1", "224", 10), new(5, 1, "NP1", "68", 2)];
        var ordenes = new Dictionary<int, OpEstado> { [4] = OpEstado.Confirmada, [5] = OpEstado.Planificada };
        Assert.Equal(PedidoEstado.EnProduccion, ProduccionVinculoCalculo.Estado(pide, vinculos, ordenes));
        Assert.Equal(83, ProduccionVinculoCalculo.Avance(pide, vinculos, ordenes));
        Assert.Equal(PedidoEstado.Planificado, ProduccionVinculoCalculo.Estado([Pide(1, 9, 3)], [new PedidoVinculo(0, 1, "NP1", "224", 3)], ordenes));
    }

    [Fact]
    public void SiSeProduceMenosPierdenLosUltimos()
        => Assert.Equal([4m, 3m, 0m], ProduccionVinculoCalculo.Recortar([4, 5, 2], 7));

    [Theory]
    [InlineData(new[] { 4 }, 0, "OP 4")]
    [InlineData(new[] { 3 }, 60, "OP 3 · 60 %")]
    [InlineData(new[] { 4, 6 }, 100, "OP 4 y 6")]
    public void TextoDeLasOrdenesEnLaTarjeta(int[] ordenes, int avance, string esperado)
        => Assert.Equal(esperado, PedidosTableroCalculo.TextoOrdenes(ordenes, avance));
}
