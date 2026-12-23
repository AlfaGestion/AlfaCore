using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Reglas portadas de ModGlobal.bas ExisteArticulo (Alfa Gestión).</summary>
public sealed class CargaComprobantesCodigoParserTests
{
    [Fact]
    public void CantidadPorAsteriscoSeparaCantidadYCodigo()
    {
        var r = CargaComprobantesCodigoParser.Interpretar("3*7791234567890", "0CCCCCPPPPPP", 2);
        var c = Assert.Single(r);
        Assert.Equal("7791234567890", c.Codigo); Assert.Equal(3m, c.Cantidad); Assert.Null(c.Precio);
    }

    [Fact]
    public void CantidadConComaDecimal()
    {
        var c = Assert.Single(CargaComprobantesCodigoParser.Interpretar(" 1,5*826 ", null, 0));
        Assert.Equal("826", c.Codigo); Assert.Equal(1.5m, c.Cantidad);
    }

    [Theory]
    [InlineData("0*826")]    // cantidad 0: el legacy no la toma como cantidad
    [InlineData("abc*826")]  // no numérico
    public void AsteriscoSinCantidadValidaNoSeparaNada(string texto)
    {
        var r = CargaComprobantesCodigoParser.Interpretar(texto, null, 0);
        var c = Assert.Single(r);
        Assert.Equal(texto, c.Codigo); Assert.Null(c.Cantidad);
    }

    [Fact]
    public void SinPlantillaNoInterpretaBalanza()
        => Assert.Single(CargaComprobantesCodigoParser.Interpretar("0123450015003", "", 2));

    [Fact]
    public void BalanzaDecodificaCodigoYPeso()
    {
        var r = CargaComprobantesCodigoParser.Interpretar("0123450015003", "0CCCCCPPPPPP", 2);
        Assert.Equal(2, r.Count);
        Assert.Equal("0123450015003", r[0].Codigo);            // primero se prueba tal cual (código de barras)
        Assert.Equal("12345", r[1].Codigo); Assert.Equal(1.5m, r[1].Cantidad);
    }

    [Fact]
    public void BalanzaConImporteUsaDecimalesEan()
    {
        var r = CargaComprobantesCodigoParser.Interpretar("123456789012", "CCCCCTTTTTT", 2);
        Assert.Equal("12345", r[1].Codigo); Assert.Equal(6789.01m, r[1].Precio); Assert.Equal(1m, r[1].Cantidad);
    }

    [Fact]
    public void BalanzaConMenosAdelanteEsCantidadNegativa()
    {
        var r = CargaComprobantesCodigoParser.Interpretar("-012345001500", "0CCCCCPPPPPP", 2);
        Assert.Equal(2, r.Count);
        Assert.True(r[1].Cantidad < 0);
    }

    [Theory]
    [InlineData("7791234567890", false)]   // EAN13 comercial (77...)
    [InlineData("ABC123", false)]
    [InlineData("12.5", false)]
    [InlineData("0123450015003", true)]
    [InlineData("2123450015003", true)]
    public void EsPosibleBalanza(string codigo, bool esperado)
        => Assert.Equal(esperado, CargaComprobantesCodigoParser.EsPosibleBalanza(codigo));

    [Fact]
    public void PlantillaDesconocidaNoDecodifica()
        => Assert.Single(CargaComprobantesCodigoParser.Interpretar("0123450015003", "XYZ", 2));

    [Fact]
    public void VacioNoDevuelveCandidatos() => Assert.Empty(CargaComprobantesCodigoParser.Interpretar("  ", "0CCCCCPPPPPP", 2));

    [Fact]
    public void ConfigPantallaLeeFlagsYOrden()
    {
        var p = CargaComprobantesPantallaConfig.Parsear(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["V_DescuentoPorArticulos"] = "SI", ["VentasModificaPrecio"] = "NO", ["TIPOEAN"] = " 0CCCCCPPPPPP ",
            ["DECIMALESEAN"] = "9", ["Sec_IDLISTA"] = "3", ["Sec_Fecha"] = "0", ["Sec_CUENTA"] = "x"
        });
        Assert.True(p.DescuentoPorRenglon); Assert.False(p.ModificaPrecio); Assert.True(p.ModificaDescuento);
        Assert.False(p.UsaListas); Assert.Equal("0CCCCCPPPPPP", p.TipoEan); Assert.Equal(4, p.DecimalesEan);
        Assert.Equal(3, p.Orden["IDLISTA"]); Assert.False(p.Orden.ContainsKey("Fecha")); Assert.False(p.Orden.ContainsKey("CUENTA"));
    }
}
