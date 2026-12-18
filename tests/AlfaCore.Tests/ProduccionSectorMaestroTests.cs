using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionSectorMaestroTests
{
    [Fact]
    public void ValidaDescripcionYCodigo()
    {
        Assert.Empty(ProduccionSectorCalculo.Validar("1", "Panadería"));
        Assert.Empty(ProduccionSectorCalculo.Validar("", "Confitería"));
        Assert.Empty(ProduccionSectorCalculo.Validar("PAN", "Panadería"));
        Assert.NotEmpty(ProduccionSectorCalculo.Validar("1", "  "));
        Assert.NotEmpty(ProduccionSectorCalculo.Validar("1", new string('x', 41)));
        Assert.NotEmpty(ProduccionSectorCalculo.Validar("12345", "Panadería"));
        Assert.NotEmpty(ProduccionSectorCalculo.Validar("A B", "Panadería"));
        Assert.NotEmpty(ProduccionSectorCalculo.Validar("1", "Pan; Dulce"));
    }

    [Fact]
    public void ElSiguienteCodigoEsElMayorNumericoMasUno()
    {
        Assert.Equal("1", ProduccionSectorCalculo.SiguienteCodigo([]));
        Assert.Equal("4", ProduccionSectorCalculo.SiguienteCodigo(["   1", "   3", "PAN"]));
        Assert.Equal("10", ProduccionSectorCalculo.SiguienteCodigo(["   9"]));
        Assert.Null(ProduccionSectorCalculo.SiguienteCodigo(["9999"]));
    }

    [Fact]
    public void ElCodigoNumericoVaAlineadoALaDerechaYElAlfanumericoALaIzquierda()
    {
        Assert.Equal("   1", AlfaCore.Common.CodigoPk.Format("1", ProduccionSectorCalculo.LargoCodigo));
        Assert.Equal("PAN ", AlfaCore.Common.CodigoPk.Format("PAN", ProduccionSectorCalculo.LargoCodigo));
        Assert.True(ProduccionSectorCalculo.EsNumerico("   12"));
        Assert.False(ProduccionSectorCalculo.EsNumerico("P1"));
    }

    [Fact]
    public void ElCodigoSeCompararSinImportarMayusculasNiBlancos()
        => Assert.Equal("PAN", ProduccionSectorCalculo.NormalizarCodigo(" pan "));
}
