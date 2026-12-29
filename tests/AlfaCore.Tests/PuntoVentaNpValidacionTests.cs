using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PuntoVentaNpValidacionTests
{
    [Fact]
    public void ContactoSinTelefonoMarcaElCampoTelefono()
    {
        var r = PuntoVentaNpValidacion.ValidarContacto("Ana Pérez", "  ", 6);

        Assert.Contains(r.Issues, x => x.FieldKey == PuntoVentaNpValidacion.CampoTelefono);
        Assert.DoesNotContain(r.Issues, x => x.FieldKey == PuntoVentaNpValidacion.CampoNombre);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("12-34")]
    public void TelefonoPlaceholderOCortoNoAlcanza(string telefono)
    {
        var r = PuntoVentaNpValidacion.ValidarContacto("Ana", telefono, 6);

        Assert.False(r.IsValid);
    }

    [Fact]
    public void ContactoCompletoEsValido()
    {
        Assert.True(PuntoVentaNpValidacion.ValidarContacto("Ana", "11-4444-5555", 6).IsValid);
    }

    [Theory]
    [InlineData(null, 6)]
    [InlineData("", 6)]
    [InlineData("abc", 6)]
    [InlineData("8", 8)]
    public void MinimoDeDigitosUsaDefaultSiLaClaveNoEsValida(string? valor, int esperado)
    {
        Assert.Equal(esperado, PuntoVentaNpValidacion.ParseTelefonoMinDigitos(valor));
    }

    [Fact]
    public void FechaDeEntregaEsObligatoria()
    {
        var r = PuntoVentaNpValidacion.ValidarFechaEntrega(null);

        Assert.Contains(r.Issues, x => x.FieldKey == PuntoVentaNpValidacion.CampoFechaEntrega);
        Assert.True(PuntoVentaNpValidacion.ValidarFechaEntrega(new DateTime(2026, 12, 28)).IsValid);
    }

    [Fact]
    public void AnticipoMayorAlTotalSeRechaza()
    {
        // Caso real: NP de $23.000 con seña de $30.000.
        var r = PuntoVentaNpValidacion.ValidarAnticipo(23000m, 30000m);

        Assert.Contains(r.Issues, x => x.FieldKey == PuntoVentaNpValidacion.CampoAnticipo);
    }

    [Theory]
    [InlineData(23000, 15000)]
    [InlineData(23000, 23000)]
    [InlineData(23000, 0)]
    public void AnticipoParcialTotalOSinAnticipoEsValido(double total, double anticipo)
    {
        Assert.True(PuntoVentaNpValidacion.ValidarAnticipo((decimal)total, (decimal)anticipo).IsValid);
    }

    [Fact]
    public void SenaMayorAlTotalSeAplicaSoloPorElTotal()
    {
        var r = PuntoVentaNpValidacion.RepartirAnticipos(23000m, [(1, 30000m)]);

        Assert.Equal([23000m], r);
    }

    [Fact]
    public void SenaParcialSeAplicaCompletaYQuedaSaldoPorCobrar()
    {
        var r = PuntoVentaNpValidacion.RepartirAnticipos(23000m, [(1, 15000m)]);

        Assert.Equal([15000m], r);
    }

    [Fact]
    public void LaMismaSenaNoSeAplicaDosVeces()
    {
        var r = PuntoVentaNpValidacion.RepartirAnticipos(23000m, [(7, 15000m), (7, 15000m)]);

        Assert.Equal([15000m, 0m], r);
    }

    [Fact]
    public void VariasSenasNoSuperanElTotal()
    {
        var r = PuntoVentaNpValidacion.RepartirAnticipos(20000m, [(1, 15000m), (2, 15000m)]);

        Assert.Equal([15000m, 5000m], r);
    }

    [Fact]
    public void SinAnticipoNoHayNadaQueAplicar()
    {
        Assert.Empty(PuntoVentaNpValidacion.RepartirAnticipos(23000m, []));
    }

    [Fact]
    public void PrecioUnitarioSaleDelTotalYNoDelCosto()
    {
        var sql = PuntoVentaNpSql.PrecioUnitario("i");

        Assert.Contains("i.TOTAL", sql);
        Assert.DoesNotContain("COSTO", sql);
    }
}
