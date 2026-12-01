using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PuntoVentaPedidoAgrupadoTests
{
    private static PuntoVentaPedidoItemDto L(int id, string art, decimal cant, decimal precio, string obs = "") => new()
    {
        Id = id, IdArticulo = art, Descripcion = $"Art {art}", Cantidad = cant, Precio = precio, Observaciones = obs
    };

    [Fact]
    public void LasRondasDelMismoArticuloYPrecioSeSuman()
    {
        var r = PuntoVentaPedidoAgrupado.AgruparRondas([L(1, "10", 1, 2500), L(2, "10", 2, 2500), L(3, "20", 1, 1000)]);

        Assert.Equal(2, r.Count);
        Assert.Equal(3m, r.Single(x => x.IdArticulo == "10").Cantidad);
    }

    [Fact]
    public void PrecioOObservacionDistintaNoSeMezcla()
    {
        var r = PuntoVentaPedidoAgrupado.AgruparRondas([L(1, "10", 1, 2500), L(2, "10", 1, 3000), L(3, "10", 1, 2500, "sin sal")]);

        Assert.Equal(3, r.Count);
    }

    [Fact]
    public void ElTotalAgrupadoCoincideConElTotalDeLasLineas()
    {
        var lineas = new[] { L(1, "10", 1, 2500), L(2, "10", 2, 2500), L(3, "20", 1, 1000) };

        Assert.Equal(lineas.Sum(x => x.Subtotal), PuntoVentaPedidoAgrupado.AgruparRondas(lineas).Sum(x => x.Subtotal));
    }
}
