using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PuntoVentaAnticipoTicketHtmlTests
{
    private static PuntoVentaAnticipoTicketDatos Datos(decimal total = 23000m, decimal recibo = 15000m) => new(
        "Panadería <Prueba>", "NP 100700000008X", "CBCT 999900000010X", "Ana Pérez",
        total, recibo, recibo, [("Efectivo", recibo)], new DateTime(2026, 12, 2, 10, 30, 0), "caja1");

    [Fact]
    public void SaldoEsTotalDelPedidoMenosLaSena()
    {
        var html = PuntoVentaAnticipoTicketHtml.Build(Datos(), new PuntoVentaSettingsDto());

        Assert.Contains("Saldo pendiente", html);
        Assert.Contains("8.000,00", html);
        Assert.Contains("23.000,00", html);
    }

    [Fact]
    public void UsaFormatoTicket80PorDefectoYA4CuandoSeConfigura()
    {
        var ticket = PuntoVentaAnticipoTicketHtml.Build(Datos(), new PuntoVentaSettingsDto());
        var a4 = PuntoVentaAnticipoTicketHtml.Build(Datos(), new PuntoVentaSettingsDto { FormatoReciboAnticipo = PuntoVentaReciboAnticipoFormatoKeys.A4 });

        Assert.Contains("size:80mm auto", ticket);
        Assert.Contains("size:A4", a4);
    }

    [Fact]
    public void EscapaHtmlYMuestraLaEntregaGuardada()
    {
        var html = PuntoVentaAnticipoTicketHtml.Build(Datos(), new PuntoVentaSettingsDto());

        Assert.Contains("&lt;Prueba&gt;", html);
        Assert.DoesNotContain("<Prueba>", html);
        Assert.Contains("02/12/2026 10:30", html);
    }

    [Fact]
    public void RespetaLosBloquesOcultos()
    {
        var cfg = new PuntoVentaSettingsDto { ReciboAnticipoMuestraImportes = false, ReciboAnticipoMuestraCliente = false };
        var html = PuntoVentaAnticipoTicketHtml.Build(Datos(), cfg);

        Assert.DoesNotContain("Saldo pendiente", html);
        Assert.DoesNotContain("Ana Pérez", html);
    }

    [Fact]
    public void SinEmpresaNoInventaUnNombre()
    {
        var datos = Datos() with { Empresa = "" };
        var html = PuntoVentaAnticipoTicketHtml.Build(datos, new PuntoVentaSettingsDto());

        Assert.DoesNotContain("LA NUEVA", html);
        Assert.Contains("RECIBO DE ANTICIPO", html);
    }
}
