using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PuntoVentaTopCatalogoTests
{
    private static PuntoVentaArticuloVendibleDto A(string id, string desc, string familia, string rubro, int frec, decimal cant, decimal total) => new()
    {
        IdArticulo = id, Descripcion = desc, Familia = familia, Rubro = rubro, Frecuencia = frec, CantidadVendida = cant, TotalVendido = total
    };

    private static readonly PuntoVentaArticuloVendibleDto[] Articulos =
    [
        A("1", "Pan Francés x kg", "Panificados", "Pan", 32582, 23507m, 100m),
        A("2", "Triples Surtidos", "Panificados", "Sándwiches", 7236, 53537m, 200m),
        A("3", "Factura x 12", "Panificados", "Facturas", 17848, 15398m, 300m),
        A("4", "Gaseosa", "Bebidas", "Gaseosas", 500, 900m, 50m),
        A("5", "Sin rubro", "", "", 10, 10m, 5m),
    ];

    [Theory]
    [InlineData(null, "FRECUENCIA")]
    [InlineData("", "FRECUENCIA")]
    [InlineData("cantidad", "CANTIDAD")]
    [InlineData(" importe ", "IMPORTE")]
    [InlineData("loquesea", "FRECUENCIA")]
    public void CriterioDesconocidoVuelveAFrecuencia(string? valor, string esperado)
        => Assert.Equal(esperado, PuntoVentaTopCriterio.Normalizar(valor));

    [Fact]
    public void FrecuenciaPoneElPanYLasFacturasAntesQueLosTriplesQueVendenMasKilos()
    {
        var porFrecuencia = PuntoVentaTopCriterio.Ordenar(Articulos, "FRECUENCIA").Select(x => x.IdArticulo).Take(3).ToList();
        var porCantidad = PuntoVentaTopCriterio.Ordenar(Articulos, "CANTIDAD").Select(x => x.IdArticulo).Take(3).ToList();

        Assert.Equal(["1", "3", "2"], porFrecuencia);
        Assert.Equal("2", porCantidad[0]);
    }

    [Fact]
    public void ImporteOrdenaPorLoVendido()
    {
        Assert.Equal("3", PuntoVentaTopCriterio.Ordenar(Articulos, "IMPORTE").First().IdArticulo);
    }

    [Fact]
    public void AgrupaPorFamiliaYRubroConLosSinClasificarAlFinal()
    {
        var grupos = PuntoVentaCatalogoAgrupado.Agrupar(Articulos, porFamiliaPrimero: true, "FRECUENCIA");

        Assert.Equal(["Bebidas", "Panificados", "Sin familia"], grupos.Select(g => g.Titulo));
        var panificados = grupos.Single(g => g.Titulo == "Panificados");
        Assert.Equal(["Facturas", "Pan", "Sándwiches"], panificados.Subgrupos.Select(s => s.Titulo));
        Assert.Equal(3, panificados.Total);
    }

    [Fact]
    public void ElToggleInvierteElOrdenDeAgrupacion()
    {
        var grupos = PuntoVentaCatalogoAgrupado.Agrupar(Articulos, porFamiliaPrimero: false, "FRECUENCIA");

        Assert.Contains(grupos, g => g.Titulo == "Pan" && g.Subgrupos.Single().Titulo == "Panificados");
        Assert.Equal("Sin rubro", grupos[^1].Titulo);
    }

    [Fact]
    public void DentroDeCadaGrupoVanLosMasVendidosPrimero()
    {
        var lista = new[]
        {
            A("a", "Poco", "F", "R", 1, 0, 0), A("b", "Mucho", "F", "R", 99, 0, 0), A("c", "Medio", "F", "R", 50, 0, 0)
        };
        var items = PuntoVentaCatalogoAgrupado.Agrupar(lista, true, "FRECUENCIA").Single().Subgrupos.Single().Items;

        Assert.Equal(["b", "c", "a"], items.Select(x => x.IdArticulo));
    }

    [Fact]
    public void LaBusquedaFiltraPorDescripcionOCodigo()
    {
        var porTexto = PuntoVentaCatalogoAgrupado.Agrupar(Articulos, true, "FRECUENCIA", "triples sur");
        var porCodigo = PuntoVentaCatalogoAgrupado.Agrupar(Articulos, true, "FRECUENCIA", "4");

        Assert.Equal("2", porTexto.Single().Subgrupos.Single().Items.Single().IdArticulo);
        Assert.Equal("Gaseosa", porCodigo.Single().Subgrupos.Single().Items.Single().Descripcion);
    }
}
