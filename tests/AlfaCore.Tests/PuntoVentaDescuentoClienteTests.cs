using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Descuento del cliente en el carrito del POS: el subtotal y el precio que se manda al procedimiento ya lo llevan.</summary>
public sealed class PuntoVentaDescuentoClienteTests
{
    [Fact]
    public void SinDescuentoNadaCambia()
    {
        var item = new PuntoVentaCartItemDto { PrecioUnitario = 1210m, Cantidad = 3m };
        Assert.Equal(1210m, item.PrecioCobrado);
        Assert.Equal(3630m, item.Subtotal);
    }

    [Fact]
    public void ElDescuentoBajaElPrecioCobradoYElSubtotal()
    {
        var item = new PuntoVentaCartItemDto { PrecioUnitario = 1000m, Cantidad = 2m, DescuentoPorc = 20m };
        Assert.Equal(1000m, item.PrecioUnitario); // el de lista queda
        Assert.Equal(800m, item.PrecioCobrado);
        Assert.Equal(1600m, item.Subtotal);
    }

    [Fact]
    public void ElPrecioCobradoSeRedondeaACuatroDecimalesYElSubtotalADos()
    {
        var item = new PuntoVentaCartItemDto { PrecioUnitario = 99.99m, Cantidad = 3m, DescuentoPorc = 5.26m };
        Assert.Equal(94.7305m, item.PrecioCobrado); // 99,99 * 0,9474
        Assert.Equal(284.19m, item.Subtotal);
    }
}
