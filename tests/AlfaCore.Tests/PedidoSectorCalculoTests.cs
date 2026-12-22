using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PedidoSectorCalculoTests
{
    [Fact]
    public void ElQrTraePedidoYSector_YSeLeeDeVuelta()
    {
        var qr = PedidoSectorCalculo.TextoQr("000100001234B", "Sandwicheria");
        Assert.Equal(("000100001234B", "Sandwicheria"), PedidoSectorCalculo.LeerEntrada(qr));
    }

    [Theory]
    [InlineData("1234", "1234", "")]
    [InlineData("  000100001234B ", "000100001234B", "")]
    [InlineData("", "", "")]
    [InlineData("ALFACORE|NP|0001X|Armado de boxes", "0001X", "Armado de boxes")]
    public void LeerEntrada_aceptaNumeroOQr(string texto, string comprobante, string sector)
        => Assert.Equal((comprobante, sector), PedidoSectorCalculo.LeerEntrada(texto));

    [Fact]
    public void Turno_cortaALaHoraConfigurada_ySinHoraNoAsignaTurno()
    {
        var dia = new DateTime(2026, 12, 24);
        Assert.Equal("Mañana", PedidoSectorCalculo.Turno(dia.AddHours(12).AddMinutes(59), 13));
        Assert.Equal("Tarde", PedidoSectorCalculo.Turno(dia.AddHours(13), 13));
        Assert.Equal("Tarde", PedidoSectorCalculo.Turno(dia.AddHours(12), 12));
        Assert.Equal("Sin hora", PedidoSectorCalculo.Turno(dia, 13));
        Assert.Equal("Sin hora", PedidoSectorCalculo.Turno(null, 13));
    }

    [Theory]
    [InlineData(0, "H1", "Ana", false)]
    [InlineData(2, "", "Ana", false)]
    [InlineData(2, "H1", " ", false)]
    [InlineData(1000, "H1", "Ana", false)]
    [InlineData(2, "H1", "Ana", true)]
    public void ValidarCierre(int bultos, string ubicacion, string operario, bool valido)
        => Assert.Equal(valido, PedidoSectorCalculo.ValidarCierre(bultos, ubicacion, operario) is null);

    [Fact]
    public void Partes_agrupaPorSector_enElOrdenConfigurado_yUnPackFiguraEnCadaSector()
    {
        var lineas = new[]
        {
            new PedidoLineaTablero { Articulo = "BOX", Descripcion = "Box frío", Cantidad = 2, Sectores = ["Armado de boxes", "Cocina"] },
            new PedidoLineaTablero { Articulo = "T", Descripcion = "Triple", Cantidad = 24, Sectores = ["Sandwicheria"] },
            new PedidoLineaTablero { Articulo = "GAS", Descripcion = "Gaseosa", Cantidad = 1, Sectores = [] },
        };
        var partes = PedidoSectorCalculo.Partes(lineas, ["Panaderia", "Sandwicheria", "Cocina", "Armado de boxes"]);
        Assert.Equal(["Sandwicheria", "Cocina", "Armado de boxes"], partes.Select(x => x.Sector));
        Assert.Equal("BOX", partes[1].Lineas.Single().Articulo);
        Assert.DoesNotContain(partes.SelectMany(x => x.Lineas), x => x.Articulo == "GAS");
    }

    [Fact]
    public void ElPedidoEstaTerminadoCuandoTodosLosSectoresCerraron()
    {
        var p = new PedidoSectorPedido { Partes = [new() { Sector = "A", Cierre = new() { Bultos = 1 } }, new() { Sector = "B" }] };
        Assert.False(p.TodosTerminados);
        p.Partes[1].Cierre = new() { Bultos = 2, Reunido = true };
        Assert.True(p.TodosTerminados);
        Assert.False(p.TodosReunidos);
        Assert.Equal(3, p.Bultos);
        Assert.False(new PedidoSectorPedido().TodosTerminados);
    }

    [Fact]
    public void OrdenarPedidos_priorizaSector_yLuegoHoraDeRetiro()
    {
        var dia = new DateTime(2026, 12, 24);
        var pedidos = new[]
        {
            new PedidoSectorPedido { Id = 1, IdComprobante = "0001", FechaEntrega = dia.AddHours(9), Partes = [new() { Sector = "Cocina" }] },
            new PedidoSectorPedido { Id = 2, IdComprobante = "0002", FechaEntrega = dia.AddHours(8), Partes = [new() { Sector = "Panadería" }] },
            new PedidoSectorPedido { Id = 3, IdComprobante = "0003", FechaEntrega = dia.AddHours(7), Partes = [new() { Sector = "Cocina" }] }
        };

        Assert.Equal(["0003", "0001", "0002"], PedidoSectorCalculo.OrdenarPedidos(pedidos).Select(x => x.IdComprobante));
    }
}
