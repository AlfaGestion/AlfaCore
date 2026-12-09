using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class NotaPedidoAnticipoTests
{
    private static NotaPedidoAnticipoResumen Resumen(decimal total = 39500m, DateTime? entrega = null) => new(
        total,
        [new("CBCT 999900000020X", new DateTime(2026, 12, 4), 9500m, [("Caja <efectivo>", 9500m)])],
        entrega, "1156955242", "Calle 1", "Villa Elisa", "Sin sal");

    [Fact]
    public void MuestraTotalAnticipoConMedioSaldoYEntrega()
    {
        var html = NotaPedidoAnticipo.Html(Resumen(entrega: new DateTime(2026, 12, 5, 10, 15, 0)));

        Assert.Contains("39.500,00", html);
        Assert.Contains("9.500,00", html);
        Assert.Contains("30.000,00", html);
        Assert.Contains("Caja &lt;efectivo&gt;", html);
        Assert.Contains("05/12/2026 10:15", html);
        Assert.Contains("Calle 1", html);
        Assert.Contains("Sin sal", html);
    }

    [Fact]
    public void SinFechaDeEntregaQuedaACoordinar()
        => Assert.Contains("A coordinar", NotaPedidoAnticipo.Html(Resumen()));

    [Fact]
    public void AnticipoMayorAlTotalDejaSaldoCeroYSaldoAFavor()
    {
        var resumen = Resumen(total: 9000m);

        Assert.Equal(0m, resumen.Saldo);
        Assert.Equal(500m, resumen.AFavor);
        Assert.Contains("A favor del cliente", NotaPedidoAnticipo.Html(resumen));
    }

    [Fact]
    public void PuedeOmitirLaEntregaCuandoElTicketYaLaImprime()
        => Assert.DoesNotContain("Retiro / entrega", NotaPedidoAnticipo.Html(Resumen(), incluirEntrega: false));

    [Fact]
    public void ElMailLlevaAnticipoMedioSaldoYRetiroEnTablas()
    {
        var html = NotaPedidoAnticipo.HtmlEmail(Resumen(entrega: new DateTime(2026, 12, 5, 10, 15, 0)));

        Assert.StartsWith("<table", html);
        Assert.DoesNotContain("display:flex", html);
        Assert.Contains("Caja &lt;efectivo&gt;", html);
        Assert.Contains("30.000,00", html);
        Assert.Contains("05/12/2026 10:15", html);
    }

    [Fact]
    public void LaBusquedaDeCobranzasEstaAcotadaPorFecha()
        => Assert.InRange(NotaPedidoAnticipo.DiasAtrasCobranzas, 1, 365);
}
