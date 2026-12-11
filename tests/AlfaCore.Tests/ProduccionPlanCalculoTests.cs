using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionPlanCalculoTests
{
    [Theory]
    [InlineData(20, 10, 5, 8, 4, 23)]     // 20+10+5-8-4
    [InlineData(10, 0, 0, 50, 0, 0)]      // el stock cubre todo
    [InlineData(10, 0, 0, -600000, 0, 10)] // stock negativo se toma como 0
    [InlineData(5, 0, 0, 0, 20, 0)]       // OP pendientes cubren
    public void Necesidad(decimal ped, decimal venta, decimal min, decimal stock, decimal op, decimal esperado)
        => Assert.Equal(esperado, ProduccionPlanCalculo.Necesidad(ped, venta, min, stock, op));

    [Theory]
    [InlineData(23, 12, 24)]
    [InlineData(24, 12, 24)]
    [InlineData(0, 12, 0)]
    [InlineData(10.2, 0, 11)]
    public void AProducirRedondeaALaTanda(decimal necesidad, decimal tanda, decimal esperado)
        => Assert.Equal(esperado, ProduccionPlanCalculo.AProducir(necesidad, tanda));

    [Fact]
    public void VentaEsperadaEsElPromedioDelMismoDia()
    {
        Assert.Equal(7.5m, ProduccionPlanCalculo.VentaEsperada(30, 4));
        Assert.Equal(0m, ProduccionPlanCalculo.VentaEsperada(30, 0));
    }
}
