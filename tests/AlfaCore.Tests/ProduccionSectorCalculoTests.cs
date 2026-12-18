using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionSectorCalculoTests
{
    [Fact]
    public void LaListaSeSeparaSinRepetidosNiVacios()
        => Assert.Equal(["Panadería", "Confitería"], ProduccionSectorCalculo.Parse(" Panadería; Confitería ;;panadería,"));

    [Theory]
    [InlineData("", "Panadería", "Panadería")]
    [InlineData("Confitería", "Panadería", "Confitería")]
    [InlineData(null, null, "")]
    public void ElSectorDelArticuloMandaSobreElDelRubro(string? propio, string? rubro, string esperado)
        => Assert.Equal(esperado, ProduccionSectorCalculo.Efectivo(propio, rubro));

    [Theory]
    [InlineData("01", "Panadería")]
    [InlineData("0102", "Panadería")]   // subfamilia sin sector propio: hereda el de la familia
    [InlineData("0103", "Confitería")]  // la más específica gana
    [InlineData("02", "")]
    [InlineData("", "")]
    public void ElSectorPorDefectoEsElQueSeLlamaComoLaFamilia(string familia, string esperado)
        => Assert.Equal(esperado, ProduccionSectorCalculo.PorFamilia(familia,
            [("01", "PANADERIA"), ("0102", "Facturas"), ("0103", "Confitería"), ("02", "Bebidas")],
            ["Panadería", "Confitería"]));

    [Fact]
    public void ElTableroMuestraSoloLosRenglonesDelSector()
    {
        var p = new PedidoTablero
        {
            Lineas = [new() { Descripcion = "Pan", Sectores = ["Panadería"] }, new() { Descripcion = "Promo", Sectores = ["Panadería", "Confitería"] }, new() { Descripcion = "Gaseosa" }]
        };
        Assert.Equal(3, PedidosTableroCalculo.LineasDeSector(p, "").Count());
        Assert.Equal(["Promo"], PedidosTableroCalculo.LineasDeSector(p, "confitería").Select(x => x.Descripcion));
    }
}
