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
}
