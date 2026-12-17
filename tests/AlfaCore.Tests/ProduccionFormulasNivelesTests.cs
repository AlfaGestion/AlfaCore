using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionFormulasNivelesTests
{
    private static readonly FormulaRenglon[] PanDeViena =
    [
        new("32", "MASA", 0.16m, "kg"),
        new("MASA", "HARINA", 0.6m, "kg"),
        new("MASA", "SAL", 12m, "gr"),
        new("1", "HARINA", 0.86m, "kg"),
    ];

    private static Dictionary<string, InsumoDatos> Datos(decimal stockMasa = -500m, string unidadMasa = "kg") => new()
    {
        ["MASA"] = new("Masa de Viena", unidadMasa, stockMasa),
        ["HARINA"] = new("Harina", "kg", 0m),
        ["SAL"] = new("Sal", "gr", 0m),
    };

    [Fact]
    public void AbreLaMasaHastaSusMateriasPrimas()
    {
        var r = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["32"] = 10, ["1"] = 3 }, PanDeViena, Datos(), []);
        var masa = r.Single(x => x.Articulo == "MASA");
        Assert.True(masa.SeElabora);
        Assert.Equal(1.6m, masa.Necesario);
        Assert.Equal(3.54m, r.Single(x => x.Articulo == "HARINA").Necesario);
        Assert.Equal(19.2m, r.Single(x => x.Articulo == "SAL").Necesario);
    }

    [Fact]
    public void SoloSeElaboraLoQueElStockNoCubre()
    {
        var r = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["32"] = 10 }, PanDeViena, Datos(stockMasa: 0.6m), []);
        Assert.Equal(0.6m, r.Single(x => x.Articulo == "HARINA").Necesario);
    }

    [Fact]
    public void SiLaMasaTambienSeProduceNoSeCuentaDosVeces()
    {
        var r = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["32"] = 10, ["MASA"] = 2 }, PanDeViena, Datos(), []);
        Assert.Equal(1.2m, r.Single(x => x.Articulo == "HARINA").Necesario);
    }

    [Fact]
    public void ConvierteLaUnidadDelRenglonALaDelArticuloElaborado()
    {
        var renglones = new[] { new FormulaRenglon("32", "MASA", 160m, "gr"), new FormulaRenglon("MASA", "HARINA", 0.6m, "kg") };
        var r = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["32"] = 10 }, renglones, Datos(), [new("MASA", "kg", "gr", 1000m)]);
        Assert.Equal(1.6m, r.Single(x => x.Articulo == "MASA").Necesario);
        Assert.Equal(0.96m, r.Single(x => x.Articulo == "HARINA").Necesario);

        var sin = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["32"] = 10 }, renglones, Datos(), []);
        var masa = Assert.Single(sin);
        Assert.False(masa.SeElabora);
        Assert.Contains("equivalencia", masa.Aviso);
    }

    [Fact]
    public void UnCicloNoCuelgaNiRepite()
    {
        var renglones = PanDeViena.Append(new FormulaRenglon("MASA", "32", 1m, "1"));
        var r = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["32"] = 10 }, renglones, Datos(), []);
        Assert.Equal(0.96m, r.Single(x => x.Articulo == "HARINA").Necesario);
        Assert.DoesNotContain(r, x => x.Articulo == "32");
    }
}

public sealed class ProduccionStockEnOtraUnidadTests
{
    [Fact]
    public void ElStockSePasaALaUnidadDeLaFormula_ParaCompararFetasConFetas()
    {
        FormulaRenglon[] formulas = [new("TRIPLE", "PAN", 0.5m, "ft")];
        var datos = new Dictionary<string, InsumoDatos> { ["PAN"] = new("Pan inglés", "BL", 6m) };
        UnidadEquivalencia[] equivalencias = [new("PAN", "BL", "ft", 50m)];
        var pan = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["TRIPLE"] = 100 }, formulas, datos, equivalencias).Single();
        Assert.Equal("ft", pan.Unidad);
        Assert.Equal(300m, pan.Stock);      // 6 bloques × 50 fetas
        Assert.Equal(50m, pan.Necesario);
        Assert.Equal(0m, pan.Falta);
    }

    [Fact]
    public void SinEquivalenciaAvisaEnVezDeCompararUnidadesDistintas()
    {
        FormulaRenglon[] formulas = [new("TRIPLE", "PAN", 0.5m, "ft")];
        var datos = new Dictionary<string, InsumoDatos> { ["PAN"] = new("Pan inglés", "BL", 6m) };
        var pan = ProduccionPlanCalculo.AbrirFormulas(new Dictionary<string, decimal> { ["TRIPLE"] = 100 }, formulas, datos, []).Single();
        Assert.Contains("sin equivalencia", pan.Aviso);
    }
}
