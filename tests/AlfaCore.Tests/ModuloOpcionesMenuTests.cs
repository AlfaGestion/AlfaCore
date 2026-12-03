using AlfaCore.Components.Pages;
using AlfaCore.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ModuloOpcionesMenuTests
{
    [Fact]
    public async Task AbreLaRamaDeLaOpcionSeleccionadaYPlegaLasOtras()
    {
        var catalogo = new[]
        {
            new MenuRaizOptionDto { Clave = "D", Nombre = "Opciones del menú" },
            new MenuRaizOptionDto { Clave = "VENTAS", Nombre = "Ventas", PadreClave = "D" },
            new MenuRaizOptionDto { Clave = "POS", Nombre = "Punto de venta", PadreClave = "VENTAS" },
            new MenuRaizOptionDto { Clave = "STOCK", Nombre = "Stock", PadreClave = "D" },
            new MenuRaizOptionDto { Clave = "AJUSTES", Nombre = "Ajustes de stock", PadreClave = "STOCK" }
        }.ToDictionary(o => o.Clave, StringComparer.OrdinalIgnoreCase);
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parametros = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ModuloOpcionesMenu.Catalogo)] = catalogo,
                [nameof(ModuloOpcionesMenu.Seleccion)] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "POS" }
            });
            var componente = await renderer.RenderComponentAsync<ModuloOpcionesMenu>(parametros);
            return componente.ToHtmlString();
        });

        Assert.Contains("Plegar Ventas", html);
        Assert.Contains("Punto de venta", html);
        Assert.Contains("Expandir Stock", html);
        Assert.DoesNotContain("Ajustes de stock", html);
        Assert.Contains("1 seleccionada", html);
    }
}
