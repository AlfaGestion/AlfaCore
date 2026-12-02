using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PortalClienteSaldoContableTests
{
    [Fact]
    public void ConversacionesInformaElSaldoContableSinPublicarVencimientosSinConciliar()
    {
        var resumen = new PortalClienteCuentaCorrienteResumenDto
        {
            SaldoTotal = 17_000m,
            Vencido = -98_500m,
            CantidadPendientes = 41
        };

        Assert.Equal("Saldo de cuenta corriente: $ 17.000,00.",
            ConversacionAsistenteHerramientasService.FormatearSaldoCliente(resumen));
    }

    [Fact]
    public void UnSaldoContableNegativoSeInformaComoSaldoAFavor()
    {
        var resumen = new PortalClienteCuentaCorrienteResumenDto { SaldoTotal = -500m };

        Assert.Equal("Saldo a favor: $ 500,00.", ConversacionAsistenteHerramientasService.FormatearSaldoCliente(resumen));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(-4500, "Crédito sin aplicar")]
    [InlineData(0, "Aplicado")]
    [InlineData(4500, "Vencido")]
    public void EstadoUsaElSaldoConciliadoDelComprobante(int? saldo, string esperado)
    {
        var hoy = new DateTime(2026, 12, 1);

        Assert.Equal(esperado, PortalClienteService.ClasificarAplicacion(saldo, hoy.AddDays(-1), hoy));
    }
}
