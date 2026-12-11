using System.Text.RegularExpressions;
using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Asistente Alfa, la burbuja de ayuda (2026-12-11): guías, configuración y botones marcados.</summary>
public sealed class AsistenteBurbujaTests
{
    [Fact]
    public void CadaGuiaCitaUnArticuloRealDelManual()
    {
        foreach (var guia in AyudaGuias.Todas)
        {
            var manual = AyudaManuales.Obtener(guia.Tema);
            Assert.Equal(guia.Tema, manual.Tema.Clave);
            Assert.Contains(manual.Articulos, a => a.Id == guia.Articulo);
        }
    }

    [Fact]
    public void CadaGuiaEmpiezaLlevandoASuPantallaYTerminaConTexto()
    {
        foreach (var guia in AyudaGuias.Todas)
        {
            Assert.Equal(guia.Ruta, guia.Pasos[0].Ruta);
            Assert.True(guia.Pasos[^1].Ruta is null && guia.Pasos[^1].Selector is null, guia.Clave);
        }
        Assert.Equal(AyudaGuias.Todas.Count, AyudaGuias.Todas.Select(g => g.Clave).Distinct().Count());
    }

    [Theory]
    [InlineData("directa", "src/AlfaCore/Components/Pages/VentasCargaComprobantes.razor")]
    [InlineData("cobrar", "src/AlfaCore/Components/Pages/Cobranzas.razor")]
    [InlineData("nuevo", "src/AlfaCore/Components/Shared/ArticulosPage.razor")]
    public void LosBotonesQueIluminaLaGuiaExisten(string key, string archivo)
    {
        Assert.Contains(AyudaGuias.Todas.SelectMany(g => g.Pasos), p => p.Selector == $"[data-ayuda='{key}']");
        Assert.Contains($"Key = \"{key}\"", File.ReadAllText(Path.Combine(FindRepoRoot(), archivo)), StringComparison.Ordinal);
    }

    [Fact]
    public void LaBarraDeArribaMarcaCadaBotonConSuKey()
    {
        var raiz = FindRepoRoot();
        foreach (var archivo in new[] { "MainPageHeader.razor", "ModuleListToolbar.razor" })
            Assert.Contains("data-ayuda=\"@(string.IsNullOrWhiteSpace(action.Key) ? null : action.Key)\"",
                File.ReadAllText(Path.Combine(raiz, "src", "AlfaCore", "Components", "Shared", archivo)), StringComparison.Ordinal);
        Assert.Matches(new Regex("class=\"compra-soltar[^>]*data-ayuda=\"soltar-comprobante\""),
            File.ReadAllText(Path.Combine(raiz, "src", "AlfaCore", "Components", "Pages", "ComprasCarga.razor")));
    }

    [Fact]
    public void SinConfiguracionLaBurbujaEstaPrendidaYOcultaEnPuntoDeVentaYConversaciones()
    {
        var config = AsistenteAyudaService.Desde(new Dictionary<string, string>());
        Assert.True(config.Habilitada);
        Assert.Equal("", config.SoporteWhatsapp);
        Assert.True(config.OcultaEn("https://x/ventas/punto-venta/mostrador"));
        Assert.True(config.OcultaEn("https://x/alfanet/4264/conversaciones?id=3"));
        Assert.False(config.OcultaEn("https://x/ventas/carga-comprobantes"));
        Assert.False(config.OcultaEn("https://x/conversaciones-informe"));
    }

    [Fact]
    public void LaConfiguracionSeLeeDeTaConfiguracion()
    {
        var config = AsistenteAyudaService.Desde(new Dictionary<string, string>
        {
            [AsistenteAyudaService.ClaveHabilitada] = "n",
            [AsistenteAyudaService.ClaveRutasOcultas] = "/compras ; /stock/",
            [AsistenteAyudaService.ClaveSoporteWhatsapp] = "+54 9 11 1234-5678"
        });
        Assert.False(config.Habilitada);
        Assert.Equal("5491112345678", config.SoporteWhatsapp);
        Assert.Equal(["/compras", "/stock"], config.RutasOcultas);
        Assert.False(config.OcultaEn("/ventas/punto-venta"));
    }

    [Fact]
    public void GuiameSoloSiLaRespuestaCitaElArticuloYElUsuarioTieneLaPantalla()
    {
        var respuesta = new AyudaRespuesta("Entrá a Ventas…", [
            new AyudaFuente("ventas-modulo", "otra-cosa", "x", ""),
            new AyudaFuente("ventas", "comprobante-directo", "Comprobante directo", "")]);
        var conPantalla = new[] { new ShellMenuSearchItemDto { RutaWeb = "/ventas/carga-comprobantes", ModuloNombre = "Ventas", Nombre = "Carga de comprobantes" } };

        Assert.Equal("facturar", AyudaGuias.ParaRespuesta(respuesta, conPantalla)?.Clave);
        Assert.Null(AyudaGuias.ParaRespuesta(respuesta, []));
        Assert.Null(AyudaGuias.ParaRespuesta(new AyudaRespuesta("…", [new AyudaFuente("ventas", "ver-comprobantes", "x", "")]), conPantalla));
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "AlfaCore.sln")))
            current = current.Parent;
        Assert.NotNull(current);
        return current!.FullName;
    }
}
