using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Demanda de arriba hacia abajo: PACK CENA (Coca + pizza) → PIZZA (lleva 1 PREPIZA) → PREPIZA (harina, manteca).
/// La prepizza también se vende suelta. El pack no tiene la marca de producción; la pizza y la prepizza sí.
/// </summary>
public sealed class ProduccionPackRecetasTests
{
    private static readonly FormulaRenglon[] Formulas =
    [
        new("PACK", "COCA", 1m, "UN"),
        new("PACK", "PIZZA", 1m, "UN"),
        new("PIZZA", "PREPIZA", 1m, "UN"),
        new("PIZZA", "JAMON", 0.2m, "KG"),
        new("PREPIZA", "HARINA", 0.3m, "KG"),
    ];

    private static readonly HashSet<string> Combos = new(StringComparer.OrdinalIgnoreCase) { "PACK", "COMBO" };

    private static ProduccionPlanLinea Linea(string articulo, decimal venta = 0m, decimal stock = 0m, decimal tanda = 0m, decimal op = 0m, string unidad = "UN")
        => new() { Articulo = articulo, Descripcion = articulo, Unidad = unidad, VentaEsperada = venta, Stock = stock, Tanda = tanda, OpPendientes = op };

    private static Dictionary<string, decimal> Pedidos(params (string Articulo, decimal Cantidad)[] filas)
        => filas.ToDictionary(x => x.Articulo, x => x.Cantidad, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void ElPackSeAbreEnLaPizzaYLaPizzaEnLaPrepizza()
    {
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA");
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), Formulas, [], combos: Combos);

        Assert.Equal(10m, pizza.Pedidos);
        Assert.Equal(10m, pizza.AProducir);
        Assert.Equal(0m, prepizza.Pedidos);
        Assert.Equal(10m, prepizza.ParaOtros);
        Assert.Equal(10m, prepizza.AProducir);
    }

    [Fact]
    public void LaPrepizzaSueltaYLaDeLaPizzaSeSuman()
    {
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA", venta: 10m);
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), Formulas, [], combos: Combos);

        Assert.Equal(10m, prepizza.ParaOtros);
        Assert.Equal(20m, prepizza.Necesidad);
        Assert.Equal(20m, prepizza.AProducir);
    }

    [Fact]
    public void LosInsumosSalenDeLoQueRealmenteSeProduce()
    {
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA", venta: 10m);
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), Formulas, [], combos: Combos);

        var datos = new Dictionary<string, InsumoDatos>
        {
            ["PREPIZA"] = new("Prepizza", "UN", 0m), ["HARINA"] = new("Harina", "KG", 0m), ["JAMON"] = new("Jamón", "KG", 0m),
        };
        var insumos = ProduccionPlanCalculo.AbrirFormulas(
            new Dictionary<string, decimal> { ["PIZZA"] = pizza.AProducir, ["PREPIZA"] = prepizza.AProducir }, Formulas, datos, []);

        Assert.Equal(6m, insumos.Single(x => x.Articulo == "HARINA").Necesario);
        Assert.Equal(2m, insumos.Single(x => x.Articulo == "JAMON").Necesario);
    }

    [Fact]
    public void ElStockYLasOrdenesPendientesSeDescuentanEnCadaNivel()
    {
        var pizza = Linea("PIZZA", stock: 4m);
        var prepizza = Linea("PREPIZA", stock: 3m, op: 2m);
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), Formulas, [], combos: Combos);

        Assert.Equal(6m, pizza.AProducir);
        Assert.Equal(6m, prepizza.ParaOtros);
        Assert.Equal(1m, prepizza.AProducir);
    }

    [Fact]
    public void LaTandaDeLaPizzaSeArrastraALaPrepizza()
    {
        var pizza = Linea("PIZZA", tanda: 12m);
        var prepizza = Linea("PREPIZA");
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), Formulas, [], combos: Combos);

        Assert.Equal(12m, pizza.AProducir);
        Assert.Equal(12m, prepizza.AProducir);
    }

    [Fact]
    public void ElOrdenDeLasLineasNoCambiaElResultado()
    {
        var a1 = Linea("PIZZA"); var a2 = Linea("PREPIZA", venta: 5m);
        var b1 = Linea("PREPIZA", venta: 5m); var b2 = Linea("PIZZA");
        ProduccionPlanCalculo.ExplotarDemanda([a1, a2], Pedidos(("PACK", 7m)), Formulas, [], combos: Combos);
        ProduccionPlanCalculo.ExplotarDemanda([b1, b2], Pedidos(("PACK", 7m)), Formulas, [], combos: Combos);

        Assert.Equal(a2.AProducir, b1.AProducir);
        Assert.Equal(12m, b1.AProducir);
    }

    [Fact]
    public void UnPedidoDirectoDeLaPizzaYElDelPackSeSuman()
    {
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA");
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 4m), ("PIZZA", 3m), ("PREPIZA", 2m)), Formulas, [], combos: Combos);

        Assert.Equal(7m, pizza.Pedidos);
        Assert.Equal(2m, prepizza.Pedidos);
        Assert.Equal(7m, prepizza.ParaOtros);
        Assert.Equal(9m, prepizza.AProducir);
    }

    [Fact]
    public void UnArticuloSinFormulaNoEsPackYNoSumaNada()
    {
        var pizza = Linea("PIZZA");
        ProduccionPlanCalculo.ExplotarDemanda([pizza], Pedidos(("COCA", 50m), ("AGUA", 5m)), Formulas, [], combos: Combos);

        Assert.Equal(0m, pizza.Pedidos);
        Assert.Equal(0m, pizza.AProducir);
    }

    [Fact]
    public void UnArticuloConFormulaPeroSinMarcaDeComboNoSeAbre()
    {
        var pizza = Linea("PIZZA");
        ProduccionPlanCalculo.ExplotarDemanda([pizza], Pedidos(("PACK", 10m)), Formulas, [], combos: new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(0m, pizza.Pedidos);
        Assert.Equal(0m, pizza.AProducir);
    }

    [Fact]
    public void UnComboQueTambienEsDeProduccionSeTrataComoProduccion()
    {
        // Si el maestro lo tiene marcado de las dos formas, manda la producción: tiene línea propia y no reparte.
        var pack = Linea("PACK");
        var pizza = Linea("PIZZA");
        ProduccionPlanCalculo.ExplotarDemanda([pack, pizza], Pedidos(("PACK", 10m)), Formulas, [], combos: Combos);

        Assert.Equal(10m, pack.Pedidos);
        Assert.Equal(10m, pack.AProducir);
        Assert.Equal(10m, pizza.ParaOtros);
    }

    [Fact]
    public void UnPackDentroDeOtroPackTambienSeAbre()
    {
        FormulaRenglon[] formulas = [new("COMBO", "PACK", 2m, "UN"), .. Formulas];
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA");
        ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("COMBO", 3m)), formulas, [], combos: Combos);

        Assert.Equal(6m, pizza.Pedidos);
        Assert.Equal(6m, prepizza.AProducir);
    }

    [Fact]
    public void ConvierteLaUnidadDeLaFormulaALaDelArticulo()
    {
        // La fórmula de la pizza lleva 0,4 kg de prepizza; el artículo se cuenta en unidades (1 kg = 5 unidades).
        FormulaRenglon[] formulas = [new("PACK", "PIZZA", 1m, "UN"), new("PIZZA", "PREPIZA", 0.4m, "KG")];
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA");
        var avisos = ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), formulas, [new UnidadEquivalencia("PREPIZA", "UN", "KG", 0.2m)], combos: Combos);

        Assert.Empty(avisos);
        Assert.Equal(20m, prepizza.ParaOtros);
    }

    [Fact]
    public void SinEquivalenciaAvisaYUsaLaCantidadDeLaFormula()
    {
        FormulaRenglon[] formulas = [new("PACK", "PIZZA", 1m, "UN"), new("PIZZA", "PREPIZA", 0.4m, "KG")];
        var pizza = Linea("PIZZA");
        var prepizza = Linea("PREPIZA");
        var avisos = ProduccionPlanCalculo.ExplotarDemanda([pizza, prepizza], Pedidos(("PACK", 10m)), formulas, [], combos: Combos);

        Assert.Single(avisos);
        Assert.Equal(4m, prepizza.ParaOtros);
    }

    [Fact]
    public void UnCicloEntreRecetasNoCuelga()
    {
        FormulaRenglon[] formulas = [new("A", "B", 1m, "UN"), new("B", "A", 1m, "UN")];
        var a = Linea("A", venta: 5m);
        var b = Linea("B", venta: 3m);
        var avisos = ProduccionPlanCalculo.ExplotarDemanda([a, b], Pedidos(), formulas, [], combos: Combos);

        Assert.Empty(avisos);
        Assert.True(a.AProducir >= 5m);
        Assert.True(b.AProducir >= 3m);
    }
}
