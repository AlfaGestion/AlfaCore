using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PedidosTableroCalculoTests
{
    private static readonly DateTime Ahora = new(2026, 12, 11, 10, 0, 0);

    [Theory]
    [InlineData(true, false, PedidoEstado.Listo, PedidoEstado.Anulado)]          // anulado gana a todo
    [InlineData(false, true, PedidoEstado.Nuevo, PedidoEstado.Entregado)]        // finalizada = entregado
    [InlineData(false, false, PedidoEstado.Planificado, PedidoEstado.Planificado)]
    [InlineData(false, false, PedidoEstado.Entregado, PedidoEstado.Nuevo)]       // un estado no manual guardado no vale
    public void EstadoVisibleSegunComprobante(bool anulada, bool finalizada, PedidoEstado guardado, PedidoEstado esperado)
        => Assert.Equal(esperado, PedidosTableroCalculo.EstadoVisible(anulada, finalizada, guardado, Ahora.AddDays(2), Ahora));

    [Fact]
    public void AtrasadoSiPasoLaEntregaYNoEstaListo()
    {
        var ayer = Ahora.AddDays(-1);
        Assert.Equal(PedidoEstado.Atrasado, PedidosTableroCalculo.EstadoVisible(false, false, PedidoEstado.EnProduccion, ayer, Ahora));
        Assert.Equal(PedidoEstado.Atrasado, PedidosTableroCalculo.EstadoVisible(false, false, PedidoEstado.Nuevo, Ahora.AddHours(-1), Ahora));
        Assert.Equal(PedidoEstado.Listo, PedidosTableroCalculo.EstadoVisible(false, false, PedidoEstado.Listo, ayer, Ahora));
        Assert.Equal(PedidoEstado.Nuevo, PedidosTableroCalculo.EstadoVisible(false, false, PedidoEstado.Nuevo, null, Ahora));
    }

    [Fact]
    public void SoloLosEstadosDeProduccionSeFijanAMano()
    {
        Assert.True(PedidosTableroCalculo.EsEstadoManual(PedidoEstado.Listo));
        Assert.False(PedidosTableroCalculo.EsEstadoManual(PedidoEstado.Entregado));
        Assert.False(PedidosTableroCalculo.EsEstadoManual(PedidoEstado.Atrasado));
        Assert.False(PedidosTableroCalculo.EsEstadoManual(PedidoEstado.Anulado));
    }

    [Fact]
    public void UnPedidoAtrasadoSigueEnLaColumnaDeSuEstado()
    {
        var p = new PedidoTablero { EstadoGuardado = PedidoEstado.Planificado, Estado = PedidoEstado.Atrasado };
        Assert.Equal(PedidoEstado.Planificado, PedidosTableroCalculo.Columna(p));
        p.Anulada = true;
        Assert.Equal(PedidoEstado.Entregado, PedidosTableroCalculo.Columna(p));
    }

    [Theory]
    [InlineData("100700000007X", "1007-0007")]
    [InlineData("ABC", "ABC")]
    public void NumeroCortoDelPedido(string id, string esperado)
        => Assert.Equal(esperado, PedidosTableroCalculo.NumeroCorto(id));

    [Theory]
    [InlineData("1", "")]
    [InlineData("u", "")]
    [InlineData("KG", "KG")]
    public void UnidadQueSeMuestra(string unidad, string esperado)
        => Assert.Equal(esperado, PedidosTableroCalculo.UnidadVisible(unidad));

    [Fact]
    public void SaldoYUnidadesDelPedido()
    {
        var p = new PedidoTablero { Importe = 1000m, Anticipo = 1500m, Lineas = [new() { Cantidad = 2 }, new() { Cantidad = 1.5m }] };
        Assert.Equal(0m, p.Saldo);
        Assert.Equal(3.5m, p.Unidades);
    }
}
