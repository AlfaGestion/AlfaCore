using System.Reflection;
using AlfaCore.Components.Shared.AlfaDesign;
using AlfaCore.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Buscador AlfaLookup (2026-12-18): en la base ALFANET EN VB6 la búsqueda de clientes de la carga de
/// comprobantes traía dos filas con el mismo código; la @key repetida tiraba abajo la pantalla y quedaba
/// "Buscando..." para siempre.
/// </summary>
public sealed class AlfaLookupTests
{
    private static readonly IReadOnlyList<CargaComprobantesOpcionFiltro> ConDuplicado =
    [
        new() { Codigo = "112010001", Descripcion = "Consumidor Final" },
        new() { Codigo = "112010002", Descripcion = "Consumidor final EF" },
        new() { Codigo = "112010002", Descripcion = "Consumidor final EF" }
    ];

    [Fact]
    public async Task ResultadosConCodigoRepetidoSeMuestranUnaVezSinRomperLaPantalla()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(
            DispatchProxy.Create<Microsoft.JSInterop.IJSRuntime, CargaComprobantesUiTests.EventOnlyProxy>());
        var activador = new Activador();
        services.AddSingleton<IComponentActivator>(activador);
        using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parametros = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(AlfaLookup<CargaComprobantesOpcionFiltro>.SearchFunc)] =
                    (Func<string, CancellationToken, Task<IReadOnlyList<CargaComprobantesOpcionFiltro>>>)((_, _) => Task.FromResult(ConDuplicado)),
                [nameof(AlfaLookup<CargaComprobantesOpcionFiltro>.ItemKey)] = (Func<CargaComprobantesOpcionFiltro, string>)(x => x.Codigo),
                [nameof(AlfaLookup<CargaComprobantesOpcionFiltro>.ItemTemplate)] =
                    (RenderFragment<CargaComprobantesOpcionFiltro>)(x => b => b.AddContent(0, x.Descripcion)),
                [nameof(AlfaLookup<CargaComprobantesOpcionFiltro>.MinimumCharacters)] = 1,
                [nameof(AlfaLookup<CargaComprobantesOpcionFiltro>.DebounceMilliseconds)] = 0
            });
            var root = await renderer.RenderComponentAsync<AlfaLookup<CargaComprobantesOpcionFiltro>>(parametros);
            var lookup = activador.Lookup ?? throw new InvalidOperationException("No se pudo obtener el componente.");

            await Invocar(lookup, "HandleInputAsync", new ChangeEventArgs { Value = "cons" });

            var html = System.Net.WebUtility.HtmlDecode(root.ToHtmlString());
            Assert.DoesNotContain("Buscando", html);
            Assert.Equal(1, Ocurrencias(html, "Consumidor final EF"));
            Assert.Equal(1, Ocurrencias(html, "Consumidor Final"));
        });
    }

    [Fact]
    public async Task LimpiarApagaElIndicadorDeBusqueda()
    {
        var lookup = new AlfaLookup<CargaComprobantesOpcionFiltro> { ItemKey = x => x.Codigo };
        typeof(AlfaLookup<CargaComprobantesOpcionFiltro>).GetProperty("Loading", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(lookup, true);

        await Invocar(lookup, "ClearAsync");

        Assert.False((bool)typeof(AlfaLookup<CargaComprobantesOpcionFiltro>)
            .GetProperty("Loading", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(lookup)!);
    }

    private sealed class Activador : IComponentActivator
    {
        public AlfaLookup<CargaComprobantesOpcionFiltro>? Lookup { get; private set; }

        public IComponent CreateInstance(Type componentType)
        {
            var instancia = (IComponent)Activator.CreateInstance(componentType)!;
            if (instancia is AlfaLookup<CargaComprobantesOpcionFiltro> lookup && Lookup is null)
                Lookup = lookup;
            return instancia;
        }
    }

    private static int Ocurrencias(string texto, string buscado)
    {
        var n = 0;
        for (var i = texto.IndexOf(buscado, StringComparison.Ordinal); i >= 0; i = texto.IndexOf(buscado, i + buscado.Length, StringComparison.Ordinal))
            n++;
        return n;
    }

    private static Task Invocar(object target, string metodo, params object?[] args)
        => (Task)target.GetType().GetMethod(metodo, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args)!;
}
