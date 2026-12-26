using System.Reflection;
using AlfaCore.Components.Pages;
using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Recorre las pantallas de Logística con los servicios reales (LOGISTICA_TEST_SQL). Con LOGISTICA_UI_SHOTS deja capturas de escritorio y celular.</summary>
[Collection("StockSql")]
public sealed class GuiaCargaUiTests
{
    private const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;

    [LogisticaSqlFact]
    public async Task RecorridoDeLasPantallas()
    {
        var connection = Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")!;
        var services = new ServiceCollection(); services.AddLogging(); GuiaRecorridoSqlTests.Registrar(services, connection);
        services.AddSingleton<NavigationManager, CargaComprobantesUiTests.TestNavigation>();
        services.AddSingleton<IPageHeaderService, PageHeaderService>();
        services.AddSingleton<IAppUiOperationService, AppUiOperationService>();
        services.AddSingleton<IRouteContextService>(DispatchProxy.Create<IRouteContextService, CargaComprobantesUiTests.EventOnlyProxy>());
        services.AddSingleton<Microsoft.JSInterop.IJSRuntime, SinJs>();
        var activador = new Activador(); services.AddSingleton<IComponentActivator>(activador);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var header = provider.GetRequiredService<IPageHeaderService>();
        var capturas = new List<(string, string)>();
        var restaurar = new GuiaCargaRestaurador(connection); await restaurar.TomarAsync();
        await using (var cn = new Microsoft.Data.SqlClient.SqlConnection(connection))
            await GuiaRecorridoSqlTests.ScriptsAsync(cn);
        var recorridos = new GuiaRecorridoSqlTests.Restaurador(connection); await recorridos.TomarAsync();
        try
        {
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                async Task<(object Page, Func<string> Html)> Abrir<T>(string? guia = null) where T : IComponent
                {
                    activador.Guia = guia;
                    var root = await renderer.RenderComponentAsync<T>();
                    var page = activador.Paginas.OfType<T>().Last();
                    for (var i = 0; i < 150 && (bool)page.GetType().GetField("_busy", Priv)!.GetValue(page)!; i++) await Task.Delay(100);
                    return (page, () => root.ToHtmlString());
                }
                T Campo<T>(object page, string n) => (T)page.GetType().GetField(n, Priv)!.GetValue(page)!;
                async Task Llamar(object page, string m, params object?[] a)
                {
                    if (page.GetType().GetMethod(m, Priv)!.Invoke(page, a) is Task t) await t;
                    typeof(ComponentBase).GetMethod("StateHasChanged", Priv)!.Invoke(page, null);
                }
                Task Accion(string key) { var a = header.Current.Actions.Single(x => x.Key == key); Assert.False(a.Disabled, key); return a.OnClick!(); }

                var (g, html) = await Abrir<LogisticaGuiasCarga>();
                Assert.Equal("logistica", header.Current.ModuleKey);
                Assert.Contains(header.Current.TopNavigationItems, x => x.Key == "guias" && x.Active);
                Assert.Contains("0001-00000068 X", html());
                capturas.Add(("01-lista", html()));

                await Accion("nueva");
                Assert.True(header.Current.Actions.Single(x => x.Key == "grabar").Disabled);
                await Llamar(g, "QuitarChipAsync", "periodo");
                var pend = Campo<GuiaPendientes>(g, "_pendientes").Filas;
                await Llamar(g, "Alternar", pend.First(p => p.Comprobante == "000100000318X"));
                Campo<GuiaBorrador>(g, "_draft").Vehiculo = Campo<GuiaContexto>(g, "_contexto").Vehiculos[0].Patente;
                g.GetType().GetField("_codigo", Priv)!.SetValue(g, "rm 1-101 r");
                await Llamar(g, "BuscarComprobanteAsync");
                Assert.Equal(2, Campo<Dictionary<GuiaComprobanteClave, GuiaComprobante>>(g, "_elegidos").Count);
                await Llamar(g, "OrdenarPor", "cliente");
                capturas.Add(("02-nueva", html()));
                await Accion("grabar");
                Assert.Contains("2 comprobantes", html());
                capturas.Add(("03-confirmar", html()));
                await Llamar(g, "GrabarAsync");
                var d = Campo<GuiaDetalle>(g, "_detalle"); restaurar.Guias.Add(d.Comprobante);
                Assert.Equal("Guía grabada", Campo<AppUiMessage>(g, "_feedback").Title);
                capturas.Add(("04-imprimir", html()));
                await Llamar(g, "ReporteAsync", true);
                Assert.Equal("PDF descargado", Campo<AppUiMessage>(g, "_feedback").Title);
                await Llamar(g, "AlternarMarca", d.Comprobantes[0]);
                capturas.Add(("05-ver", html()));
                Assert.Contains(header.Current.Actions, x => x.Key == "recorrido" && !x.Disabled);

                // Recorrido: ubicar, reordenar, marcar a mano y grabar.
                var (rec, htmlR) = await Abrir<LogisticaRecorrido>(d.Comprobante);
                var salida = Campo<GuiaRecorrido>(rec, "_r").Salida; (salida.Domicilio, salida.Localidad) = ("Córdoba 451", "Marcos Paz");
                await Accion("ubicar");
                var antes = Campo<GuiaRecorrido>(rec, "_r").Paradas.Select(p => p.Clave).ToList();
                await Accion("invertir");
                Assert.Equal(antes.AsEnumerable().Reverse(), Campo<GuiaRecorrido>(rec, "_r").Paradas.Select(p => p.Clave));
                await Llamar(rec, "AbrirUbicar", Campo<GuiaRecorrido>(rec, "_r").Paradas[0]);
                capturas.Add(("10-ubicar", htmlR()));
                rec.GetType().GetField("_coordenadas", Priv)!.SetValue(rec, "Marcos Paz"); await Llamar(rec, "AceptarCoordenadas");
                Assert.NotNull(rec.GetType().GetField("_errorDialogo", Priv)!.GetValue(rec));
                rec.GetType().GetField("_coordenadas", Priv)!.SetValue(rec, "-34.70, -58.80"); await Llamar(rec, "AceptarCoordenadas");
                Assert.True(Campo<GuiaRecorrido>(rec, "_r").Paradas[0].Confirmada);
                await Llamar(rec, "AbrirEntrega", Campo<GuiaRecorrido>(rec, "_r").Paradas[0]);
                rec.GetType().GetField("_siempre", Priv)!.SetValue(rec, false); await Llamar(rec, "AceptarEntrega");
                Assert.Contains("Lunes", (string)rec.GetType().GetField("_errorDialogo", Priv)!.GetValue(rec)!);
                dynamic lunes = ((System.Collections.IList)rec.GetType().GetField("_dias", Priv)!.GetValue(rec)!)[0]!;
                var horas = (string[])((object)lunes).GetType().GetProperty("Horas")!.GetValue((object)lunes)!; (horas[0], horas[1], horas[2], horas[3]) = ("07:00", "12:00", "16:00", "20:00");
                await Llamar(rec, "CopiarLunes"); capturas.Add(("13-horarios", htmlR()));
                rec.GetType().GetField("_indicaciones", Priv)!.SetValue(rec, "Entrar por el portón"); await Llamar(rec, "AceptarEntrega");
                Assert.Equal(10, Campo<GuiaRecorrido>(rec, "_r").Paradas[0].Horarios.Count);
                await Accion("armar"); Assert.Contains("km estimados", Campo<AppUiMessage>(rec, "_feedback").Message);
                capturas.Add(("11-recorrido", htmlR()));
                await Accion("cancelar"); Assert.Contains("Descartar los cambios", htmlR()); await Llamar(rec, "CerrarDialogo");
                await Accion("grabar");
                Assert.Equal("Recorrido grabado", Campo<AppUiMessage>(rec, "_feedback").Title);
                await Accion("chofer"); Assert.Contains("wa.me", htmlR()); capturas.Add(("14-chofer", htmlR())); await Llamar(rec, "CerrarDialogo");
                var reparto = Campo<GuiaRecorrido>(rec, "_r"); Assert.NotNull(reparto.Seguimiento);
                reparto.Seguimiento = new() { Inicio = DateTime.Today.AddHours(8), Punto = new(-34.7, -58.8), PosicionFecha = DateTime.Now.AddMinutes(-4), Ahora = DateTime.Now };
                reparto.Paradas[0].Entrega = new() { Estado = GuiaEntrega.No, Motivo = "Estaba cerrado", Observacion = "Volver a la tarde", FechaHora = DateTime.Today.AddHours(9.5), Punto = new(-34.6, -58.8), Precision = 10 };
                await Llamar(rec, "UpdateHeader"); Assert.Contains("1 de 2", htmlR()); Assert.True(header.Current.Actions.Single(x => x.Key == "armar").Disabled); capturas.Add(("15-seguimiento", htmlR()));
                (reparto.Seguimiento, reparto.Paradas[0].Entrega) = (null, null);
                await Accion("configurar"); capturas.Add(("12-configurar", htmlR()));
                await Llamar(g, "UpdateHeader");
                await Accion("pendiente");
                await Llamar(g, "QuitarAsync", new object?[] { null });
                Assert.Single(Campo<GuiaDetalle>(g, "_detalle").Comprobantes);
                await Accion("anular"); await Llamar(g, "AnularAsync");
                Assert.Contains("La guía está anulada", System.Net.WebUtility.HtmlDecode(html()));
                await Accion("volver");
                Assert.DoesNotContain(Campo<GuiaPagina>(g, "_lista").Filas, x => x.Comprobante == d.Comprobante);

                var (c, htmlC) = await Abrir<LogisticaChoferes>();
                capturas.Add(("06-choferes", htmlC()));
                await Accion("nuevo");
                await Accion("grabar");
                Assert.Equal("Falta un dato", Campo<AppUiMessage>(c, "_feedback").Title);
                Campo<ChoferDatos>(c, "_edit").Apellido = "PRUEBA"; Campo<ChoferDatos>(c, "_edit").VencimientoSeguro = DateTime.Today.AddDays(-1);
                await Accion("grabar");
                Assert.Equal("vencidos", Campo<string>(c, "_confirmar"));
                await Accion("cancelar");
                Assert.Equal("descartar", Campo<string>(c, "_confirmar"));
                await Llamar(c, "Cerrar");
                await Llamar(c, "Abrir", Campo<IReadOnlyList<ChoferDatos>>(c, "_filas")[0], false);
                capturas.Add(("07-chofer", htmlC()));

                var (v, htmlV) = await Abrir<LogisticaVehiculos>();
                capturas.Add(("08-vehiculos", htmlV()));
                await Llamar(v, "Abrir", Campo<IReadOnlyList<VehiculoDatos>>(v, "_filas")[0], false);
                capturas.Add(("09-vehiculo", htmlV()));
            });
        }
        finally { await recorridos.RestaurarAsync(); await restaurar.RestaurarAsync(); }

        if (Environment.GetEnvironmentVariable("LOGISTICA_UI_SHOTS") is { Length: > 0 } shots && CargaComprobantesBrowserFactAttribute.BrowserPath is { } browserPath)
        {
            Directory.CreateDirectory(shots);
            var web = Path.Combine(CajaMovimientosSqlTests.Repo(), "src/AlfaCore");
            var css = string.Concat(new[] { "wwwroot/css/alfacore-design.css", "wwwroot/app.css", "wwwroot/css/gestion-alfadesign.css", "wwwroot/css/modulos-alfadesign.css", "obj/Debug/net8.0/scopedcss/projectbundle/AlfaCore.bundle.scp.css" }
                .Select(f => Path.Combine(web, f)).Where(File.Exists).Select(File.ReadAllText));
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, ExecutablePath = browserPath });
            foreach (var (sufijo, ancho) in new[] { ("", 1440), ("-cel", 390) })
            {
                var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = ancho, Height = 850 } });
                foreach (var (nombre, html) in capturas)
                {
                    await page.SetContentAsync($"<html><head><meta charset='utf-8'><link rel='stylesheet' href='https://cdn.jsdelivr.net/npm/bootstrap-icons@1.11.3/font/bootstrap-icons.min.css'><style>{css}</style><style>body{{margin:0;padding:16px;font-family:Segoe UI,sans-serif;height:auto;overflow:auto}}</style></head><body>{html}</body></html>");
                    await page.ScreenshotAsync(new() { Path = Path.Combine(shots, nombre + sufijo + ".png") });
                    Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), nombre + sufijo + ": desborda a lo ancho");
                }
            }
        }
    }

    private sealed class SinJs : Microsoft.JSInterop.IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => default;
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) => default;
    }

    private sealed class Activador : IComponentActivator
    {
        public List<IComponent> Paginas { get; } = [];
        /// <summary>El ?guia= de la dirección, que acá no hay quien lo pase.</summary>
        public string? Guia { get; set; }
        public IComponent CreateInstance(Type t) { var c = (IComponent)Activator.CreateInstance(t)!; if (c is LogisticaRecorrido r) r.Guia = Guia; Paginas.Add(c); return c; }
    }
}
