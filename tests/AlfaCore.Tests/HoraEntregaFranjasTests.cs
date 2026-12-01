using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class HoraEntregaFranjasTests
{
    [Fact]
    public void GeneraDeSeisAVeinteDeAQuinceMinutos()
    {
        var franjas = HoraEntregaFranjas.Generar(new TimeOnly(6, 0), new TimeOnly(20, 0), 15);

        Assert.Equal(new TimeOnly(6, 0), franjas[0]);
        Assert.Equal(new TimeOnly(6, 15), franjas[1]);
        Assert.Equal(new TimeOnly(20, 0), franjas[^1]);
        Assert.Equal(14 * 4 + 1, franjas.Count);
    }

    [Theory]
    [InlineData(6, 0, true)]
    [InlineData(15, 45, true)]
    [InlineData(20, 0, true)]
    [InlineData(20, 15, false)]
    [InlineData(5, 45, false)]
    [InlineData(11, 20, false)]
    public void SoloAceptaHorasDentroDelRangoYDelPaso(int h, int m, bool esperado)
    {
        Assert.Equal(esperado, HoraEntregaFranjas.EstaEnFranja(new TimeOnly(h, m), new TimeOnly(6, 0), new TimeOnly(20, 0), 15));
    }

    [Fact]
    public void RangoInvertidoSeNormaliza()
    {
        var franjas = HoraEntregaFranjas.Generar(new TimeOnly(10, 0), new TimeOnly(8, 0), 60);

        Assert.Equal([new TimeOnly(8, 0), new TimeOnly(9, 0), new TimeOnly(10, 0)], franjas);
    }

    [Theory]
    [InlineData(null, 15)]
    [InlineData("abc", 15)]
    [InlineData("0", 15)]
    [InlineData("30", 30)]
    public void PasoInvalidoUsaElPorDefecto(string? texto, int esperado)
    {
        Assert.Equal(esperado, HoraEntregaFranjas.ParsePasoMin(texto));
    }

    [Fact]
    public void HoraInvalidaUsaElPorDefecto()
    {
        Assert.Equal(new TimeOnly(6, 0), HoraEntregaFranjas.ParseHora("xx", HoraEntregaFranjas.DesdePorDefecto));
        Assert.Equal(new TimeOnly(7, 30), HoraEntregaFranjas.ParseHora("07:30", HoraEntregaFranjas.DesdePorDefecto));
    }
}
