using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionRutasTests
{
    [Theory]
    [InlineData("/ventas/pedidos", "/produccion/preparacion")]
    [InlineData("/ventas/pedidos/", "/produccion/preparacion")]
    [InlineData("/ventas/pedidos/tablero", "/produccion/pedidos")]
    [InlineData("/ventas/pedidos/sectores", "/produccion/comandas")]
    [InlineData("/stock/plan-produccion", "/produccion/plan")]
    [InlineData("/stock/ordenes-produccion", "/produccion/ordenes")]
    [InlineData("/stock/obrador", "/produccion/obrador")]
    [InlineData("/ALFANET/4290/ventas/pedidos", "/produccion/preparacion")]
    [InlineData("/ALFANET/4290/ventas/pedidos/sectores", "/produccion/comandas")]
    [InlineData("/ALFANET/4290/stock/plan-produccion", "/produccion/plan")]
    public void LasRutasViejasVanAlModuloProduccion(string vieja, string nueva)
        => Assert.Equal(nueva, ProduccionRutas.Nueva(vieja));

    [Theory]
    [InlineData("/ventas/pedidos/otra")]
    [InlineData("/stock/movimientos")]
    [InlineData("/ALFANET/ventas/pedidos")]
    [InlineData("/produccion/plan")]
    public void LasDemasRutasNoSeTocan(string ruta) => Assert.Null(ProduccionRutas.Nueva(ruta));
}
