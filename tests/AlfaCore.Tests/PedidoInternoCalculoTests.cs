using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PedidoInternoCalculoTests
{
    private static readonly Dictionary<string, ArticuloProduccion> Articulos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TRIPLE"] = new("1", true, "Sandwicheria"),
        ["TOSTADO"] = new("1", true, "Cafeteria"),
        ["CHIP"] = new("1", true, "Confiteria"),
        ["BOX"] = new("1", true, "Armado de boxes"),
        ["COMBO"] = new("1", false, ""),               // pack: fórmula sin marca de producción
        ["PAN"] = new("ft", false, ""),                 // materia prima
        ["MIGA"] = new("kg", true, "Sandwicheria"),
        ["TRIPLEKG"] = new("kg", true, "Sandwicheria"),
    };

    private static readonly FormulaRenglon[] Formulas =
    [
        new("TRIPLE", "PAN", 0.5m, "ft"),
        new("TOSTADO", "TRIPLE", 2m, "1"),
        new("BOX", "TRIPLE", 4m, "1"), new("BOX", "CHIP", 4m, "1"),
        new("COMBO", "TOSTADO", 1m, "1"), new("COMBO", "TRIPLE", 2m, "1"),
    ];

    private static List<TransferenciaInterna> Calcular(params (string, decimal)[] lineas) => PedidoInternoCalculo.Calcular(lineas, Formulas, Articulos, []);

    [Fact]
    public void ElTostadoLePideLosTriplesASandwicheria()
    {
        var t = Calcular(("TOSTADO", 7));
        var x = Assert.Single(t);
        Assert.Equal(("Sandwicheria", "Cafeteria", "TRIPLE", 14m), (x.Origen, x.Destino, x.Articulo, x.Cantidad));
    }

    [Fact]
    public void ElBoxPideATodosLosSectoresDeSusComponentes_YSumaPorRuta()
    {
        var t = Calcular(("BOX", 2), ("TOSTADO", 1));
        Assert.Equal(8m, t.Single(x => x.Destino == "Armado de boxes" && x.Articulo == "TRIPLE").Cantidad);
        Assert.Equal(8m, t.Single(x => x.Destino == "Armado de boxes" && x.Articulo == "CHIP").Cantidad);
        Assert.Equal(2m, t.Single(x => x.Destino == "Cafeteria").Cantidad);
    }

    [Fact]
    public void LoQueSeElaboraEnElMismoSectorNoEsUnPedidoInterno()
    {
        Assert.Empty(Calcular(("TRIPLE", 10)));
        Assert.Empty(Calcular(("CHIP", 10)));
    }

    [Fact]
    public void UnPackSoloReparte_ySusComponentesSeEntreganDesdeSuSector()
    {
        // Combo = 1 tostado + 2 triples. Los triples van al cliente (sin transferencia); el tostado sí necesita 2 triples de Sandwichería.
        var t = Calcular(("COMBO", 3));
        var x = Assert.Single(t);
        Assert.Equal(("Sandwicheria", "Cafeteria", 6m), (x.Origen, x.Destino, x.Cantidad));
    }

    [Fact]
    public void ConvierteLaFormulaALaUnidadDelArticulo()
    {
        FormulaRenglon[] f = [new("TOSTADO", "TRIPLEKG", 300m, "gr")];
        var t = PedidoInternoCalculo.Calcular([("TOSTADO", 2m)], f, Articulos, [new UnidadEquivalencia("TRIPLEKG", "kg", "gr", 1000m)]);
        Assert.Equal(0.6m, Assert.Single(t).Cantidad);
    }

    [Fact]
    public void SinSectorNoHayTransferencia_YUnCicloNoCuelga()
    {
        var sinSector = new Dictionary<string, ArticuloProduccion>(Articulos, StringComparer.OrdinalIgnoreCase) { ["TRIPLE"] = new("1", true, "") };
        Assert.Empty(PedidoInternoCalculo.Calcular([("TOSTADO", 1m)], Formulas, sinSector, []));
        FormulaRenglon[] ciclo = [new("TOSTADO", "TRIPLE", 1m, "1"), new("TRIPLE", "TOSTADO", 1m, "1")];
        Assert.NotNull(PedidoInternoCalculo.Calcular([("TOSTADO", 1m)], ciclo, Articulos, []));
    }

    [Fact]
    public void FaltaRecibir_listaLoPendiente_yEsNullSiTodoLlego()
    {
        PedidoInternoLinea L(PedidoInternoEstado e) => new() { Origen = "Sandwicheria", Descripcion = "Triples", Cantidad = 14, Estado = e };
        Assert.Null(PedidoInternoCalculo.FaltaRecibir([L(PedidoInternoEstado.Recibido)]));
        Assert.Contains("todavía no lo enviaron", PedidoInternoCalculo.FaltaRecibir([L(PedidoInternoEstado.Pendiente)]));
        Assert.Contains("confirmá la recepción", PedidoInternoCalculo.FaltaRecibir([L(PedidoInternoEstado.Enviado)]));
        Assert.Null(PedidoInternoCalculo.FaltaRecibir([]));
    }

    [Fact]
    public void Rutas_agrupaPorOrigenYDestino_enElOrdenDeSectores()
    {
        PedidoInternoLinea L(string o, string d, string c) => new() { Origen = o, Destino = d, IdComprobante = c };
        var rutas = PedidoInternoCalculo.Rutas([L("Cocina", "Armado de boxes", "2"), L("Sandwicheria", "Cafeteria", "1"), L("Cocina", "Armado de boxes", "3")], ["Sandwicheria", "Cocina", "Cafeteria", "Armado de boxes"]);
        Assert.Equal(["Sandwicheria", "Cocina"], rutas.Select(r => r.Origen));
        Assert.Equal(2, rutas[1].Lineas.Count);
    }
}
