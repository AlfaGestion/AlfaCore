using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// FC y NC del POS son electrónicas: en una base con USAFCELECTRONICA en NO el POS no las ofrece ni las graba
/// (saldrían sin CAE). FP, NCFP, NP y RM no dependen de ARCA.
/// </summary>
public sealed class PuntoVentaFacturaElectronicaTests
{
    [Theory]
    [InlineData("FC", true)]
    [InlineData(" nc ", true)]
    [InlineData("FP", false)]
    [InlineData("NCFP", false)]
    [InlineData("NP", false)]
    [InlineData("RM", false)]
    [InlineData(null, false)]
    public void SoloFcYNcPidenFacturaElectronica(string? tc, bool esperado)
        => Assert.Equal(esperado, PuntoVentaService.RequiereFacturaElectronica(tc));

    [Fact]
    public void LaClaveEsLaMismaQueUsaArca()
        => Assert.Equal("USAFCELECTRONICA", PuntoVentaService.ClaveUsaFacturaElectronica);
}
