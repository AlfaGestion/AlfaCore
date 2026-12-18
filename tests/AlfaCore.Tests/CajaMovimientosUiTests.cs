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

/// <summary>
/// Recorre la pantalla de Movimientos de caja y bancos con el servicio real contra una base de pruebas (CAJA_MOV_TEST_SQL):
/// botones del header, carga de renglones, vista previa, cartera, emisión, grabar, cancelar y anular. Todo lo grabado se anula.
/// Con CAJA_MOV_UI_SHOTS (carpeta) deja capturas de cada paso dibujadas en Chromium.
/// </summary>
[Collection("StockSql")]
public sealed class CajaMovimientosUiTests
{
    private const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;

    [CajaMovimientosSqlFact]
    public async Task RecorridoCompletoDeLaPantalla()
    {
        var connection = Environment.GetEnvironmentVariable("CAJA_MOV_TEST_SQL")!;
        var shots = Environment.GetEnvironmentVariable("CAJA_MOV_UI_SHOTS");
        var services = new ServiceCollection(); services.AddLogging();
        services.AddSingleton<ISessionService>(new PlanCuentasAbmSqlTests.Sesion(connection));
        services.AddSingleton<IAppUserSessionService>(new PlanCuentasAbmSqlTests.Usuario("Administrador"));
        services.AddSingleton<IPermissionService, PlanCuentasAbmSqlTests.Permisos>();
        services.AddSingleton<IAppEventService, PlanCuentasAbmSqlTests.Eventos>();
        services.AddSingleton<ICajaMovimientosService, CajaMovimientosService>();
        services.AddSingleton<NavigationManager, CargaComprobantesUiTests.TestNavigation>();
        services.AddSingleton<IPageHeaderService, PageHeaderService>();
        services.AddSingleton<IAppUiOperationService, AppUiOperationService>();
        services.AddSingleton<IRouteContextService>(DispatchProxy.Create<IRouteContextService, CargaComprobantesUiTests.EventOnlyProxy>());
        services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(DispatchProxy.Create<Microsoft.JSInterop.IJSRuntime, CargaComprobantesUiTests.EventOnlyProxy>());
        var activator = new Activador(); services.AddSingleton<IComponentActivator>(activator);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var header = provider.GetRequiredService<IPageHeaderService>();
        var capturas = new List<(string Nombre, string Html)>();
        var servicio = provider.GetRequiredService<ICajaMovimientosService>();
        var marca = "PRUEBA UI " + DateTime.Now.ToString("HHmmss");
        var grabados = new List<string>();

        try
        {
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<CajaMovimientos>();
            var page = activator.Pagina!;
            string Html() => System.Net.WebUtility.HtmlDecode(root.ToHtmlString());
            T Campo<T>(string n) => (T)page.GetType().GetField(n, Priv)!.GetValue(page)!;
            void Poner(string n, object? v) => page.GetType().GetField(n, Priv)!.SetValue(page, v);
            // Como un EventCallback de Blazor: el handler y después el redibujado del componente que lo recibe.
            void Redibujar() => typeof(ComponentBase).GetMethod("StateHasChanged", Priv)!.Invoke(page, null);
            object? Llamar(string m, params object?[] a) { var r = page.GetType().GetMethod(m, Priv)!.Invoke(page, a); if (r is not Task) Redibujar(); return r; }
            async Task LlamarAsync(string m, params object?[] a) { await (Task)page.GetType().GetMethod(m, Priv)!.Invoke(page, a)!; Redibujar(); }
            Task Accion(string key) => header.Current.Actions.Single(x => x.Key == key).OnClick!();
            async Task Esperar(Func<bool> listo, string que)
            {
                for (var i = 0; i < 100 && !listo(); i++) await Task.Delay(100);
                Assert.True(listo(), "No llegó: " + que + "\n" + Html()[..Math.Min(3000, Html().Length)]);
            }
            void Captura(string nombre) => capturas.Add((nombre, root.ToHtmlString()));

            await Esperar(() => Html().Contains("cajamov-lista") || Html().Contains("No hay movimientos"), "la lista");
            Assert.Equal("caja-bancos", header.Current.ModuleKey);
            Assert.Contains(header.Current.TopNavigationItems, x => x.Key == "movimientos" && x.Active);
            Captura("01-lista");
            var ctx = Campo<CajaMovimientosContexto>("_contexto");
            var efectivo = ctx.Cuentas.First(c => c.EsMedioCaja && c.MedioDePago == "EF" && !c.EnMonedaExtranjera);
            var cartera = ctx.Cuentas.First(c => c.EsChequesTerceros);
            var chequera = ctx.Chequeras.First(q => ctx.Cuentas.Any(c => c.Codigo == q.CuentaBanco && c.EsBancaria));
            var banco = ctx.Cuentas.First(c => c.Codigo == chequera.CuentaBanco);
            var gasto = ctx.Imputaciones.Where(c => c.MedioDePago.Trim().Length == 0 && c.TipoVista.Trim().Length == 0 && c.Moneda.Trim() is "" or "1"
                && ctx.CentrosPorCuenta.All(x => x.Cuenta != c.Codigo)).OrderBy(c => c.Codigo.StartsWith('5') ? 0 : 1).First();

            // Nuevo movimiento desde el header: la página tiene que pasar a la carga (era el bug).
            await Accion("nuevo");
            Assert.Contains("Agregar renglón", Html());
            Assert.True(header.Current.Actions.Single(x => x.Key == "grabar").Disabled);

            async Task Nuevo(CajaOperacion op, string detalle)
            {
                if (Campo<object>("_modo").ToString() != "Edicion") await Accion("nuevo");
                Llamar("OperacionChanged", op);
                Assert.Equal(op, Campo<CajaMovimientoBorrador>("_draft").Operacion);
                Campo<CajaMovimientoBorrador>("_draft").Detalle = $"{marca} {detalle}";
            }
            async Task Renglon(string medio, string imputacion, string importe, Action? extra = null)
            {
                Llamar("MedioChanged", medio);
                Llamar("ImputacionChanged", imputacion);
                Poner("_importe", importe);
                extra?.Invoke();
                var antes = Campo<CajaMovimientoBorrador>("_draft").Renglones.Count;
                await LlamarAsync("AgregarRenglonAsync");
                Assert.True(Campo<CajaMovimientoBorrador>("_draft").Renglones.Count == antes + 1, Campo<AppUiMessage?>("_feedback")?.Message ?? "no agregó");
            }
            async Task<string> Grabar(string nombre)
            {
                await Esperar(() => Html().Contains("Asiento que se va a grabar"), "la vista previa de " + nombre);
                Assert.Null(Campo<string?>("_planError"));
                Captura(nombre + "-carga");
                Assert.False(header.Current.Actions.Single(x => x.Key == "grabar").Disabled);
                await Accion("grabar");
                Assert.True(Campo<bool>("_confirmarGrabar"), Campo<AppUiMessage?>("_feedback")?.Message);
                Captura(nombre + "-confirmar");
                await LlamarAsync("GrabarAsync");
                var fb = Campo<AppUiMessage?>("_feedback");
                Assert.True(fb?.Title == "Movimiento grabado", fb?.Title + " " + fb?.Message);
                Assert.Equal("Lista", Campo<object>("_modo").ToString());
                var fila = Campo<CajaMovimientoPagina>("_lista").Filas.First(f => f.Detalle.Contains(marca) && !grabados.Contains(f.Clave.Texto + f.Comprobante));
                grabados.Add(fila.Clave.Texto + fila.Comprobante);
                return fila.Comprobante;
            }

            // 1. Ingreso de efectivo
            await Nuevo(CajaOperacion.IngresoCaja, "ingreso EF");
            await Renglon(efectivo.Codigo, gasto.Codigo, "1.234,50");
            Assert.Equal(1234.50m, Campo<CajaMovimientoBorrador>("_draft").Renglones[0].Importe);
            await Grabar("02-ingreso-caja");

            // 2. Egreso de efectivo con dos renglones
            await Nuevo(CajaOperacion.EgresoCaja, "egreso EF");
            await Renglon(efectivo.Codigo, gasto.Codigo, "10");
            await Renglon(efectivo.Codigo, gasto.Codigo, "5,5");
            await Grabar("03-egreso-caja");

            // 3. Cheque de terceros que entra
            var numero = (DateTime.Now.Ticks % 90000000 + 10000000).ToString();
            await Nuevo(CajaOperacion.IngresoCaja, "ingreso CH");
            await Renglon(cartera.Codigo, gasto.Codigo, "321", () =>
            {
                Assert.True((bool)page.GetType().GetProperty("ChequeManual", Priv)!.GetValue(page)!);
                Poner("_banco", ctx.Bancos[0].IdBanco); Poner("_serie", "Y"); Poner("_numero", numero);
                Poner("_vencimiento", DateTime.Today.AddDays(7).ToString("yyyy-MM-dd"));
            });
            await Grabar("04-ingreso-cheque");

            // 4. Depósito: se elige de la cartera en el diálogo
            await Nuevo(CajaOperacion.DepositoCheques, "deposito");
            Llamar("MedioChanged", cartera.Codigo);
            Llamar("ImputacionChanged", banco.Codigo);
            Assert.Contains("Elegir cheques de la cartera", Html());
            await LlamarAsync("AbrirCarteraAsync");
            var ch = Campo<IReadOnlyList<CajaChequeCartera>>("_cartera").Single(x => x.NroComprobante == $"Y-{numero}");
            Assert.Contains($"Y-{numero}", Html());
            Llamar("AlternarCheque", ch);
            Captura("05-cartera");
            Llamar("AgregarChequesCartera");
            Assert.False(Campo<bool>("_carteraAbierta"));
            Assert.Equal(321m, Campo<CajaMovimientoBorrador>("_draft").Renglones.Single().Importe);
            await Grabar("05-deposito");

            // 5. Emisión: propone el número de la chequera
            await Nuevo(CajaOperacion.EmisionCheques, "emision");
            Llamar("MedioChanged", banco.Codigo);
            await Esperar(() => Campo<string>("_numero").Length > 0 || Campo<string>("_avisoCheque").Length > 0, "el número de cheque propuesto");
            Assert.True(Campo<string>("_numero").Length > 0, Campo<string>("_avisoCheque"));
            var propuesto = Campo<string>("_numero");
            Llamar("ImputacionChanged", gasto.Codigo);
            Poner("_importe", "77");
            await LlamarAsync("AgregarRenglonAsync");
            Assert.Equal(propuesto, Campo<CajaMovimientoBorrador>("_draft").Renglones.Single().Cheque!.Numero);
            Assert.Equal((long.Parse(propuesto) + 1).ToString(), Campo<string>("_numero"));   // el siguiente queda propuesto
            await Grabar("06-emision");

            // 6. Ingreso y egreso de banco
            await Nuevo(CajaOperacion.IngresoBanco, "ingreso banco");
            await Renglon(banco.Codigo, gasto.Codigo, "15");
            await Grabar("07-ingreso-banco");
            await Nuevo(CajaOperacion.EgresoBanco, "egreso banco");
            await Renglon(banco.Codigo, gasto.Codigo, "16");
            await Grabar("08-egreso-banco");

            // Validaciones al agregar: sin importe no agrega y avisa
            await Accion("nuevo");
            Llamar("OperacionChanged", CajaOperacion.IngresoCaja);
            Llamar("MedioChanged", efectivo.Codigo); Llamar("ImputacionChanged", gasto.Codigo); Poner("_importe", "");
            await LlamarAsync("AgregarRenglonAsync");
            Assert.Empty(Campo<CajaMovimientoBorrador>("_draft").Renglones);
            Assert.Equal("Falta un dato", Campo<AppUiMessage?>("_feedback")?.Title);

            // Cancelar con renglones pide confirmación y vuelve a la lista
            Poner("_importe", "1");
            await LlamarAsync("AgregarRenglonAsync");
            await Accion("cancelar");
            Assert.True(Campo<bool>("_confirmarCancelar"));
            Assert.Contains("Descartar la carga", Html());
            await LlamarAsync("DescartarAsync");
            Assert.Equal("Lista", Campo<object>("_modo").ToString());

            // Filtro por texto y ver un movimiento
            Campo<CajaMovimientoFiltro>("_filtro").Texto = marca;
            await LlamarAsync("BuscarAsync");
            var filas = Campo<CajaMovimientoPagina>("_lista").Filas.Where(f => f.Detalle.Contains(marca)).ToList();
            Assert.Equal(7, filas.Count);
            Captura("09-lista-filtrada");
            Assert.Contains("cajamov-medios", Html());
            // Tocar la tarjeta de efectivo filtra por ese medio; tocarla otra vez vuelve a todos.
            await LlamarAsync("ElegirMedioAsync", "EF");
            Assert.Equal("EF", Campo<CajaMovimientoFiltro>("_filtroAplicado").Medios.FirstOrDefault() ?? "");
            Assert.All(Campo<CajaMovimientoPagina>("_lista").Filas, f => Assert.Contains("EF", f.MediosClaves));
            Captura("09b-lista-efectivo");
            await LlamarAsync("ElegirMedioAsync", "EF");
            Assert.Equal("", Campo<CajaMovimientoFiltro>("_filtroAplicado").Medios.FirstOrDefault() ?? "");
            // Mostrar la imputación: un renglón por cuenta de contrapartida debajo de cada comprobante; los filtros en el panel.
            await LlamarAsync("AlternarImputacionAsync");
            Assert.True(Campo<CajaMovimientoFiltro>("_filtroAplicado").MostrarImputacion);
            Assert.All(Campo<CajaMovimientoPagina>("_lista").Filas.Where(f => f.Detalle.Contains(marca) && !f.Detalle.Contains("deposito")), f => Assert.NotEmpty(f.Imputacion));   // el depósito es cartera -> banco: sin imputación
            Assert.Contains("cajamov-imputacion", Html());
            Assert.Contains("cajamov-totales", Html());
            Captura("09c-lista-imputacion");
            await LlamarAsync("AlternarImputacionAsync");
            Assert.DoesNotContain("cajamov-imputacion", Html());

            // Anular en orden inverso (el depósito antes que el ingreso del cheque), desde la ficha y el header
            foreach (var f in filas.OrderByDescending(f => f.Comprobante))
            {
                await LlamarAsync("VerAsync", f.Clave);
                Assert.Equal("Ver", Campo<object>("_modo").ToString());
                if (f.Detalle.Contains("ingreso CH") && filas.Any(x => x.Detalle.Contains("deposito") && string.CompareOrdinal(x.Comprobante, f.Comprobante) > 0))
                    Captura("10-ver-cheque");
                var anular = header.Current.Actions.Single(x => x.Key == "anular");
                Assert.False(anular.Disabled, Campo<CajaMovimientoDetalle>("_detalle").MotivoNoAnulable);
                await anular.OnClick!();
                Assert.True(Campo<bool>("_confirmarAnular"));
                await LlamarAsync("AnularAsync");
                var fb = Campo<AppUiMessage?>("_feedback");
                Assert.True(fb?.Title == "Movimiento anulado", fb?.Title + " " + fb?.Message);
                grabados.RemoveAll(g => g.EndsWith(f.Comprobante));
            }
            Campo<CajaMovimientoFiltro>("_filtro").Texto = marca;
            await LlamarAsync("BuscarAsync");
            Assert.DoesNotContain(Campo<CajaMovimientoPagina>("_lista").Filas, f => f.Detalle.Contains(marca));
        });
        }
        finally
        {
            // Si algo falló a mitad de camino, no dejar movimientos de prueba en la base (también los de corridas anteriores).
            var lista = await servicio.ListarAsync(new CajaMovimientoFiltro { Desde = DateTime.Today.AddDays(-7), Hasta = DateTime.Today, Texto = "PRUEBA UI" });
            foreach (var f in lista.Filas.Where(f => f.Detalle.StartsWith("PRUEBA UI")).OrderByDescending(f => f.Comprobante))
                try { var d = await servicio.VerAsync(f.Clave); await servicio.AnularAsync(f.Clave, d.Huella, Guid.NewGuid()); } catch { }
        }

        if (shots is { Length: > 0 } && CargaComprobantesBrowserFactAttribute.BrowserPath is { } browserPath)
        {
            Directory.CreateDirectory(shots);
            var repo = new DirectoryInfo(CajaMovimientosSqlTests.Repo());
            // El bundle de estilos de los componentes: en obj del proyecto o, con --artifacts-path, en obj/AlfaCore/debug de los artefactos.
            var bundle = new[] { Path.Combine(repo.FullName, "src/AlfaCore/obj/Debug/net8.0/scopedcss/projectbundle/AlfaCore.bundle.scp.css"),
                    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../obj/AlfaCore/debug/scopedcss/projectbundle/AlfaCore.bundle.scp.css")) }
                .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).Take(1);
            var css = string.Concat(new[] { "wwwroot/css/alfacore-design.css", "wwwroot/app.css", "wwwroot/css/gestion-alfadesign.css", "wwwroot/css/modulos-alfadesign.css" }
                .Select(f => Path.Combine(repo.FullName, "src/AlfaCore", f)).Concat(bundle).Where(File.Exists).Select(File.ReadAllText));
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, ExecutablePath = browserPath });
            var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1440, Height = 900 } });
            foreach (var (nombre, html) in capturas)
            {
                await page.SetContentAsync($"<html><head><meta charset='utf-8'><link rel='stylesheet' href='https://cdn.jsdelivr.net/npm/bootstrap-icons@1.11.3/font/bootstrap-icons.min.css'><style>{css}</style><style>body{{margin:0;padding:16px;font-family:Segoe UI,sans-serif}}*{{box-sizing:border-box}}</style></head><body>{html}</body></html>");
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), nombre + ": desborda a lo ancho");
                await page.ScreenshotAsync(new() { Path = Path.Combine(shots, nombre + ".png"), FullPage = true });
            }
        }
    }

    private sealed class Activador : IComponentActivator
    {
        public CajaMovimientos? Pagina { get; private set; }
        public IComponent CreateInstance(Type componentType)
        {
            var c = (IComponent)Activator.CreateInstance(componentType)!;
            if (c is CajaMovimientos p) Pagina = p;
            return c;
        }
    }
}
