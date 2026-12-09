using AlfaCore.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AlfaCore.Tests;

public sealed class RegistroAjustesInicialesTests
{
    [Fact]
    public void SinConfiguracion_ApagaElControlDeDeudaVencida()
    {
        var cfg = new ConfigurationBuilder().Build();

        var ajustes = CentralProvisioningService.AjustesIniciales(cfg);

        Assert.Equal("NO", ajustes["NOFACTURAVENCIDOS"]);
    }

    [Fact]
    public void ConConfiguracion_UsaLaDelServidor()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RegistroPublico:AjustesIniciales:NoFacturaVencidos"] = "SI",
            ["RegistroPublico:AjustesIniciales:USAPROFORMA"] = "SI"
        }).Build();

        var ajustes = CentralProvisioningService.AjustesIniciales(cfg);

        Assert.Equal("SI", ajustes["NOFACTURAVENCIDOS"]);
        Assert.Equal("SI", ajustes["USAPROFORMA"]);
    }

    [Fact]
    public void Plantilla_SinConfiguracion_VaciaDomicilioDeEjemploYPuntoDeVentaElectronico()
    {
        var claves = CentralProvisioningService.ClavesDePlantillaAVaciar(new ConfigurationBuilder().Build());

        Assert.Contains("CALLE", claves);
        Assert.Contains("LOCALIDAD", claves);
        Assert.Contains("NROIGJ", claves);
        Assert.Contains("PV_EFACTURA", claves);
        // Lo que vino del registro no se vacía.
        Assert.DoesNotContain("NOMBRE", claves);
        Assert.DoesNotContain("CUIT", claves);
        Assert.DoesNotContain("TELEFONO", claves);
    }

    [Fact]
    public void Plantilla_ConConfiguracion_UsaLaListaDelServidor()
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RegistroPublico:LimpiarDePlantilla:0"] = " calle ",
            ["RegistroPublico:LimpiarDePlantilla:1"] = "CALLE",
            ["RegistroPublico:LimpiarDePlantilla:2"] = ""
        }).Build();

        Assert.Equal(["CALLE"], CentralProvisioningService.ClavesDePlantillaAVaciar(cfg));
    }

    [Theory]
    [InlineData("20-12345678-9", "20123456789")]
    [InlineData("20123456789", "20123456789")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("123", "")]
    public void CuitDeFacturacion_EsElDelRegistroONada(string? registro, string esperado)
        => Assert.Equal(esperado, CentralProvisioningService.CuitFacturacionInicial(registro));
}
