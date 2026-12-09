using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public class BaseMaestraImagenDescripcionTests
{
    [Theory]
    [InlineData("ACEITE", "Aceite De Girasol 1.5 L Natura", true)]
    [InlineData("AZUCAR COMUN", "Azúcar Común Ledesma 1 Kg", true)]
    [InlineData("LECHE EN POLVO", "Leche en Polvo Entera La Serenísima 800 g", true)]
    [InlineData("AZUCAR IMPALPABLE", "Azúcar Común Ledesma 1 Kg", false)]
    [InlineData("AVENA", "Galletitas de Avena Granix", true)]
    [InlineData("SAL", "Salsa de Tomate", false)]
    [InlineData("", "Aceite De Girasol", false)]
    public void DescripcionSinMedidaCoincideSoloSiEstanTodasLasPalabras(string descripcion, string producto, bool esperado)
        => Assert.Equal(esperado, BaseMaestraImagenService.CoincideDescripcionSinPresentacion(descripcion, producto));

    [Theory]
    [InlineData("GRASA", "Grasa Bovina Refinada 500 Grs", true)]
    [InlineData("GRASA", "Bizcochos De Grasa Don Satur 200 Gr", false)]
    [InlineData("DULCE DE LECHE", "Dulce De Leche La Serenisima 400g", true)]
    public void PrefiereElProductoQueEmpiezaConLaDescripcion(string descripcion, string producto, bool esperado)
        => Assert.Equal(esperado, BaseMaestraImagenService.NombreEmpiezaConDescripcion(descripcion, producto));

    [Fact]
    public void LaBusquedaEnTiendasVaEnElParametroQuery()
        => Assert.Equal(
            "https://www.jumbo.com.ar/api/intelligent-search/v1/product-search?query=dulce%20de%20leche&locale=es-AR",
            BaseMaestraImagenService.BuildCommerceSearchUrl("https://www.jumbo.com.ar/", "dulce de leche"));
}
