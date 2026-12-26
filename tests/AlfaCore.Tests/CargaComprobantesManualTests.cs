using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>FC/NC/ND manuales (talonario que no es el de factura electrónica): no usan ARCA y llevan el código ARCA del talonario o el fijo.</summary>
public sealed class CargaComprobantesManualTests
{
    private static CargaComprobantesPlanGrabacion Plan(string tc, string letra, bool manual, int? codigo = null)
        => new() { Directa = new CargaComprobantesDirecta { Tc = tc }, Letra = letra, Manual = manual, CodigoAfip = codigo };

    [Theory]
    [InlineData("FC", "A", 1)]
    [InlineData("FC", "B", 6)]
    [InlineData("NC", "B", 8)]
    public void ElectronicaUsaArcaConElCodigoFijoDelTipoYLaLetra(string tc, string letra, int esperado)
    {
        var plan = Plan(tc, letra, manual: false);
        Assert.True(plan.UsaArca);
        Assert.Equal(esperado, plan.TipoAfipGrabar);
    }

    [Fact]
    public void ManualNoUsaArcaPeroSigueSiendoFiscalYLlevaCodigoArca()
    {
        var plan = Plan("FC", "B", manual: true);
        Assert.True(plan.EsElectronico);   // libro de IVA y asiento
        Assert.False(plan.UsaArca);        // sin CAE
        Assert.Equal(6, plan.TipoAfipGrabar);
    }

    [Fact]
    public void ManualPrefiereElCodigoInformadoEnElTalonario()
        => Assert.Equal(82, Plan("FC", "B", manual: true, codigo: 82).TipoAfipGrabar);

    [Theory]
    [InlineData("FC", "M", 51)]
    [InlineData("ND", "A", 2)]
    [InlineData("NC", "E", 21)]
    public void ManualUsaElCodigoFijoDelLegacyParaTodasLasLetras(string tc, string letra, int esperado)
        => Assert.Equal(esperado, Plan(tc, letra, manual: true).TipoAfipGrabar);

    [Fact]
    public void ManualConLetraXNoTieneCodigoArca()
        => Assert.Null(Plan("FC", "X", manual: true).TipoAfipGrabar);

    [Fact]
    public void NoFiscalNuncaLlevaCodigoArca()
        => Assert.Null(Plan("FP", "X", manual: false, codigo: 6).TipoAfipGrabar);
}
