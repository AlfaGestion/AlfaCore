using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ArticulosVistaTests
{
    [Fact]
    public void UsaClaseDeVentaCuandoTieneImporteAunqueOtraClaseEsteInformada()
    {
        var articulo = new ArticuloGridItemDto { ClasePrecioVenta = 4, Precio = 7200m, Precio1 = 6200m, Precio4 = 7200m };

        Assert.Equal(new ArticuloPrecioVista(4, 7200m, false), articulo.PrecioParaMostrar);
    }

    [Fact]
    public void IdentificaPrimeraClaseInformadaCuandoLaClaseDeVentaEstaEnCero()
    {
        var articulo = new ArticuloGridItemDto { ClasePrecioVenta = 4, Precio1 = 6200m, Precio2 = 6200m };

        Assert.Equal(new ArticuloPrecioVista(1, 6200m, true), articulo.PrecioParaMostrar);
        Assert.Equal(0m, articulo.Precio);
        Assert.Equal(0m, articulo.PrecioDeClase(4));
    }

    [Fact]
    public void SinPrecioEnNingunaClaseConservaLaClaseDeVenta()
        => Assert.Equal(new ArticuloPrecioVista(8, 0m, false), new ArticuloGridItemDto { ClasePrecioVenta = 8 }.PrecioParaMostrar);

    [Theory]
    [InlineData(null, 1)]
    [InlineData("0", 1)]
    [InlineData("4", 4)]
    [InlineData("8", 8)]
    public void ClaseDeVentaUsaElMismoPredeterminadoDelEditor(string? valor, int esperada)
        => Assert.Equal(esperada, ArticuloPrecioVista.LeerClaseVenta(valor));

    [Fact]
    public void LasClasesDePrecioSePuedenElegirSinAlterarLaVistaPredeterminada()
    {
        var columnas = ArticuloViewColumnKeys.CrearConfiguracionInicial().Columnas;
        Assert.Equal(8, columnas.Count(c => ArticuloViewColumnKeys.LeerClase(c.Key) > 0));
        Assert.All(columnas.Where(c => ArticuloViewColumnKeys.LeerClase(c.Key) > 0), columna => Assert.False(columna.Visible));
        Assert.Contains(columnas, c => c.Key == ArticuloViewColumnKeys.Precio && c.Visible);
    }
}
