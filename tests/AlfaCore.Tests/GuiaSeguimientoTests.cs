using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Xunit;

namespace AlfaCore.Tests;

public sealed class GuiaSeguimientoCalculoTests
{
    private static readonly DateTime Hoy = new(2026, 12, 28);
    private static GuiaRecorrido Reparto(params string[] estados) => new()
    {
        Guia = new() { Fecha = Hoy, Comprobante = "000100000001X", NombreChofer = "Pérez" }, Salida = new() { Punto = new(-34.70, -58.80), Hora = 480 }, Seguimiento = new() { Inicio = Hoy.AddHours(8) },
        Paradas = estados.Select((e, i) => new GuiaParada
        {
            Cuenta = $"C{i}", ClaveDomicilio = "D", Nombre = $"Cliente {i}", Punto = new(-34.70, -58.80), Confirmada = true, Comprobantes = [new() { Tc = "FC", Comprobante = "000100000001A", Importe = 98765.43m, SaldoImporte = 98765.43m }],
            Entrega = e.Length == 0 ? null : new() { Estado = e, FechaHora = Hoy.AddHours(8).AddMinutes(10 * (i + 1) + 25), Punto = new(-34.70, -58.80), Precision = 20 }
        }).ToList()
    };

    [Fact]
    public void ValidaLosAvisosDelTelefono()
    {
        var paradas = new HashSet<string> { "C0|D" };
        bool V(RepartoEvento? e) => GuiaSeguimientoCalculo.Valido(e, paradas);
        Assert.True(V(new() { Tipo = "inicio" })); Assert.True(V(new() { Tipo = "fin" }));
        Assert.True(V(new() { Tipo = "entrega", Clave = "C0|D", Estado = "E" })); Assert.True(V(new() { Tipo = "entrega", Clave = "C0|D", Estado = "" }));
        Assert.False(V(new() { Tipo = "entrega", Clave = "OTRA|D", Estado = "E" })); Assert.False(V(new() { Tipo = "entrega", Clave = "OTRA|D", Estado = "" })); Assert.False(V(new() { Tipo = "entrega", Clave = null!, Estado = "E" }));
        Assert.False(V(new() { Tipo = "entrega", Clave = "C0|D", Estado = "X" })); Assert.False(V(new() { Tipo = "entrega", Clave = "C0|D", Estado = "N" })); Assert.True(V(new() { Tipo = "entrega", Clave = "C0|D", Estado = "N", Motivo = "Cerrado" }));
        Assert.True(V(new() { Tipo = "posicion", Lat = -34, Lng = -58 })); Assert.False(V(new() { Tipo = "posicion" })); Assert.False(V(new() { Tipo = "posicion", Lat = 200, Lng = 0 }));
        Assert.False(V(new() { Tipo = "otro" })); Assert.False(V(null));
    }

    [Fact]
    public void CalculaElAtraso()
    {
        int? A(GuiaRecorrido r) => GuiaSeguimientoCalculo.Atraso(r, GuiaRecorridoOptimizador.Planificar(r));
        // Sin viaje: cada parada termina a los 10 minutos de la anterior y se marcó 25 más tarde.
        Assert.Equal(25, A(Reparto("E", "N", "")));
        Assert.Null(A(Reparto("", ""))); Assert.Null(A(Reparto("", "E")));
        var r = Reparto("E"); r.Seguimiento!.Fin = Hoy.AddHours(12); Assert.Null(A(r));
        r = Reparto("E"); r.Guia.Fecha = Hoy.AddDays(-2); Assert.Null(A(r));
        r = Reparto("E", ""); r.Seguimiento = null; Assert.Null(A(r));
    }

    [Fact]
    public void AvisaSiSeMarcoLejos()
    {
        var p = Reparto("E").Paradas[0]; Assert.Null(GuiaSeguimientoCalculo.Lejos(p));
        p.Punto = new(-34.72, -58.80); Assert.InRange(GuiaSeguimientoCalculo.Lejos(p)!.Value, 2.1, 2.3);
        p.Entrega!.Precision = 3000; Assert.Null(GuiaSeguimientoCalculo.Lejos(p));
        p.Entrega.Precision = 20; p.Confirmada = false; Assert.Null(GuiaSeguimientoCalculo.Lejos(p));
    }

    [Theory]
    [InlineData("4567-8901 / 15 4444-5555", "45678901", "")]
    [InlineData("011 4567-8901", "01145678901", "5491145678901")]
    [InlineData("+54 9 11 4567-8901", "+5491145678901", "5491145678901")]
    [InlineData("Casa: (0220) 477-1234 y 11 5555 6666", "02204771234", "5492204771234")]
    [InlineData("no tiene", "", "")]
    [InlineData(null, "", "")]
    public void LeeTelefonos(string? texto, string telefono, string whatsApp)
    {
        Assert.Equal(telefono, GuiaSeguimientoCalculo.Telefono(texto)); Assert.Equal(whatsApp, GuiaSeguimientoCalculo.WhatsApp(texto));
    }

    [Fact]
    public void ElChoferNoVeImportes()
    {
        var json = JsonSerializer.Serialize(GuiaSeguimientoCalculo.ParaElChofer(Reparto("E", ""), "Empresa", true));
        Assert.DoesNotContain("98765", json); Assert.Contains("FC 0001-00000001 A", json);
        Assert.Equal("hace 12 min", GuiaSeguimientoCalculo.Hace(Hoy, Hoy.AddMinutes(12.5))); Assert.Equal("recién", GuiaSeguimientoCalculo.Hace(Hoy.AddSeconds(5), Hoy)); Assert.Equal("el 28/12 00:00", GuiaSeguimientoCalculo.Hace(Hoy, Hoy.AddDays(1)));
    }

    [Fact]
    public void ElTipoDeEnlaceEstaEnElCheck() => Assert.All(PublicLinkTipos.All, t => { Assert.True(t.Length <= 10); Assert.Contains($"'{t}'", PublicLinkTipos.CheckConstraintScript); });
}

/// <summary>La página del chofer en un celular, sin base: el servicio está en memoria.</summary>
public sealed class RepartoChoferPaginaTests
{
    private sealed class Reparto(RepartoDatos datos) : IRepartoChoferService
    {
        public List<RepartoEvento> Avisos { get; } = [];
        public Task<RepartoDatos?> VerAsync(string idWeb, string clave, CancellationToken ct = default) { lock (Avisos) return Task.FromResult<RepartoDatos?>(datos); }
        public Task<IReadOnlyList<int>?> RegistrarAsync(string idWeb, string clave, IReadOnlyList<RepartoEvento> eventos, CancellationToken ct = default)
        {
            lock (Avisos)
                foreach (var e in eventos)
                {
                    Avisos.Add(e);
                    if (e.Tipo == RepartoEvento.Inicio) (datos.Iniciado, datos.Terminado) = (true, false);
                    if (e.Tipo == RepartoEvento.Fin) datos.Terminado = true;
                    if (e.Tipo == RepartoEvento.Entrega) { var p = datos.Paradas.Single(x => x.Clave == e.Clave); (p.Estado, p.Motivo, p.Recibio, p.Hora) = (e.Estado, e.Motivo ?? "", e.Recibio ?? "", "10:00"); }
                }
            return Task.FromResult<IReadOnlyList<int>?>([]);
        }
    }

    [CargaComprobantesBrowserFact]
    public async Task PideQuienRecibioYElMotivoDeLoQueFalta()
    {
        var s = new Reparto(new()
        {
            Empresa = "Prueba", Guia = "0001-00000001 X", Fecha = "28/12/2026", Abierta = true, RecibioObligatorio = true,
            Paradas = Enumerable.Range(1, 4).Select(i => new RepartoParada { Clave = $"C{i}|D", Nombre = $"Cliente {i}", Domicilio = $"Calle {i}", Comprobantes = "RM 1" }).ToList()
        });
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = Path.Combine(CajaMovimientosSqlTests.Repo(), "src/AlfaCore/wwwroot"), EnvironmentName = "Production" });
        b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0"); b.Services.AddRateLimiter(RepartoChoferEndpoints.AgregarLimite); b.Services.AddSingleton<IRepartoChoferService>(s);
        await using var app = b.Build(); app.UseStaticFiles(); app.UseRateLimiter(); app.MapRepartoChoferEndpoints();
        await app.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, ExecutablePath = CargaComprobantesBrowserFactAttribute.BrowserPath });
        await using var celular = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 780 }, HasTouch = true, IsMobile = true, Permissions = ["geolocation"], Geolocation = new() { Latitude = -34.78f, Longitude = -58.83f, Accuracy = 15 } });
        var page = await celular.NewPageAsync(); var errores = new List<string>(); page.PageError += (_, e) => errores.Add(e); page.SetDefaultTimeout(10000);
        ILocator Boton(string t) => page.GetByRole(AriaRole.Button, new() { Name = t, Exact = true });
        async Task Avisos(Func<List<RepartoEvento>, bool> ok) { for (var i = 0; ; i++) { lock (s.Avisos) if (ok(s.Avisos)) return; Assert.True(i < 40, "No llegó al servidor"); await Task.Delay(250); } }
        async Task Foto(string n)
        {
            if (Environment.GetEnvironmentVariable("LOGISTICA_UI_SHOTS") is { Length: > 0 } d) { Directory.CreateDirectory(d); await page.ScreenshotAsync(new() { Path = Path.Combine(d, n + ".png") }); }
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), n + ": desborda a lo ancho");
            Assert.DoesNotMatch("false|undefined|null|NaN", await page.InnerTextAsync("body"));
        }

        await page.GotoAsync(app.Urls.Single().Replace("127.0.0.1", "localhost") + "/prueba/reparto/" + new string('a', 24));
        await Boton("Iniciar el reparto").ClickAsync(); await Avisos(a => a.Any(e => e.Tipo == RepartoEvento.Posicion));
        await Boton("Entregado").ClickAsync(); await Boton("Confirmar").ClickAsync();
        Assert.True(await page.GetByText("Escribí quién recibió.").IsVisibleAsync()); await Foto("40-chofer-recibio");
        await page.GetByLabel("Quién recibió", new() { Exact = true }).FillAsync("Ana"); await Boton("Confirmar").ClickAsync();
        await Avisos(a => a.Any(e => e is { Clave: "C1|D", Estado: "E", Recibio: "Ana", Lat: not null }));

        // Faltan tres: cancelar no marca nada; sin motivo no termina.
        await Boton("Terminar el reparto").ClickAsync(); await page.GetByText("Quedan 3 paradas sin marcar:").WaitForAsync();
        Assert.Equal(["Cliente 2", "Cliente 3", "Cliente 4"], await page.Locator("dialog li").AllInnerTextsAsync());
        await Boton("Cancelar").ClickAsync(); Assert.True(await page.GetByText("1 de 4").IsVisibleAsync());
        await Boton("Terminar el reparto").ClickAsync(); await Boton("Terminar").ClickAsync(); Assert.True(await page.GetByText("Elegí un motivo.").IsVisibleAsync());
        await page.GetByLabel("Otro").CheckAsync(); await Boton("Terminar").ClickAsync(); Assert.True(await page.GetByText("Contá en la observación qué pasó.").IsVisibleAsync());
        await page.GetByLabel("No llegué a tiempo").CheckAsync(); await Foto("41-chofer-faltan");
        await Boton("Terminar").ClickAsync(); await page.GetByText("Reparto terminado.").WaitForAsync();
        await Avisos(a => a[^1].Tipo == RepartoEvento.Fin);
        // Las que faltaban llegan antes que el fin, con el motivo y sin la ubicación: no se marcaron en el domicilio.
        lock (s.Avisos) Assert.Equal(["C2|D", "C3|D", "C4|D"], s.Avisos.Where(e => e is { Estado: "N", Motivo: "No llegué a tiempo", Lat: null }).Select(e => e.Clave));
        await Foto("42-chofer-terminado"); Assert.True(await page.GetByText("4 de 4").IsVisibleAsync());
        Assert.Empty(errores);
        await app.StopAsync();
    }
}

/// <summary>El circuito entero contra la base de pruebas: la oficina comparte la guía, el chofer la abre en un celular y marca con y sin señal.</summary>
[Collection("StockSql")]
public sealed class GuiaSeguimientoSqlTests
{
    internal const string Empresa = "prueba";

    /// <summary>Los enlaces públicos viven en la base central: acá, en memoria.</summary>
    internal sealed class Enlaces : ICentralPublicLinkService
    {
        private readonly List<PublicLinkDto> _filas = [];
        public Task<PublicLinkDto?> ResolveAsync(string idWeb, string tipo, string routeSegment, CancellationToken ct = default) => Task.FromResult(_filas.LastOrDefault(l => l.Activo && l.IdWeb == idWeb && l.Tipo == tipo && routeSegment.EndsWith(l.Token)));
        public Task<PublicLinkDto?> TryGetExistingAsync(string idWeb, int idBase, string tipo, int idReferencia, CancellationToken ct = default) => Task.FromResult(_filas.LastOrDefault(l => l.Activo && l.Tipo == tipo && l.IdReferencia == idReferencia));
        public async Task<PublicLinkDto> GetOrCreateAsync(string idWeb, int idBase, string tipo, int idReferencia, string? nombreParaSlug, CancellationToken ct = default) => await TryGetExistingAsync(idWeb, idBase, tipo, idReferencia, ct) ?? Nuevo(idWeb, idBase, tipo, idReferencia);
        private PublicLinkDto Nuevo(string idWeb, int idBase, string tipo, int idReferencia)
        {
            var l = new PublicLinkDto { IdPublicLink = _filas.Count + 1, IdWeb = idWeb, IdBase = idBase, Tipo = tipo, IdReferencia = idReferencia, Token = Guid.NewGuid().ToString("N")[..24], Activo = true };
            _filas.Add(l); return l;
        }
        public Task<IReadOnlyDictionary<int, PublicLinkDto>> GetOrCreateManyAsync(string idWeb, int idBase, string tipo, IReadOnlyList<(int IdReferencia, string? Nombre)> referencias, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RevokeAsync(int id, CancellationToken ct = default) { _filas.RemoveAll(l => l.IdPublicLink == id); return Task.CompletedTask; }
        public Task<PublicLinkDto> RegenerateAsync(int id, CancellationToken ct = default) { var l = _filas.Single(x => x.IdPublicLink == id); _filas.Remove(l); return Task.FromResult(Nuevo(l.IdWeb, l.IdBase, l.Tipo, l.IdReferencia)); }
    }
    /// <summary>Contesta algunos métodos de una interfaz y pasa el resto al objeto original.</summary>
    internal class Desvio : DispatchProxy
    {
        private object? _original; private Dictionary<string, Func<object?>> _respuestas = [];
        public static T Crear<T>(T? original, Dictionary<string, Func<object?>> respuestas) where T : class { var p = Create<T, Desvio>(); ((Desvio)(object)p)._original = original; ((Desvio)(object)p)._respuestas = respuestas; return p; }
        protected override object? Invoke(MethodInfo? m, object?[]? args) => _respuestas.TryGetValue(m!.Name, out var r) ? r() : _original is null ? throw new NotSupportedException(m.Name) : m.Invoke(_original, args);
    }
    internal static void Registrar(IServiceCollection s, string conexion)
    {
        var c = new SqlConnectionStringBuilder(conexion);
        var sesion = new SessionDto { BaseId = 7, Nombre = "Prueba" };
        s.AddSingleton(Desvio.Crear<ISessionService>(new PlanCuentasAbmSqlTests.Sesion(conexion), new() { [nameof(ISessionService.GetActiveSession)] = () => sesion }));
        s.AddSingleton(Desvio.Crear<IAppUserSessionService>(new PlanCuentasAbmSqlTests.Usuario("Administrador"), new() { ["get_CurrentUser"] = () => new AppUserSessionInfo { UserName = "Administrador", IdWeb = Empresa } }));
        s.AddSingleton(Desvio.Crear<ICentralBasesService>(null, new() { [nameof(ICentralBasesService.GetByIdAsync)] = () => Task.FromResult<BaseCentralDto?>(new() { IdBase = 7, Nombre = "Distribuidora de prueba", DbServer = c.DataSource, DbName = c.InitialCatalog, DbUser = c.UserID, DbPassword = c.Password }) }));
        s.AddSingleton<ICentralPublicLinkService, Enlaces>(); s.AddSingleton<IGuiaSeguimientoService, GuiaSeguimientoService>(); s.AddSingleton<IRepartoChoferService, RepartoChoferService>();
    }

    [LogisticaSqlFact]
    public async Task DelEnlaceALaUltimaEntrega()
    {
        var conexion = Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")!;
        await using var cn = new SqlConnection(conexion);
        await GuiaRecorridoSqlTests.ScriptsAsync(cn);
        var b = WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath = Path.Combine(CajaMovimientosSqlTests.Repo(), "src/AlfaCore/wwwroot"), EnvironmentName = "Production" });
        b.Logging.ClearProviders(); b.WebHost.UseUrls("http://127.0.0.1:0"); b.Services.AddRateLimiter(RepartoChoferEndpoints.AgregarLimite);
        GuiaRecorridoSqlTests.Registrar(b.Services, conexion);
        await using var app = b.Build(); app.UseStaticFiles(); app.UseRateLimiter(); app.MapRepartoChoferEndpoints();
        await app.StartAsync();
        var raiz = app.Urls.Single().Replace("127.0.0.1", "localhost");
        var (guias, recorridos, s) = (app.Services.GetRequiredService<IGuiaCargaService>(), app.Services.GetRequiredService<IGuiaRecorridoService>(), app.Services.GetRequiredService<IGuiaSeguimientoService>());
        var rg = new GuiaCargaRestaurador(conexion); await rg.TomarAsync(); var rr = new GuiaRecorridoSqlTests.Restaurador(conexion); await rr.TomarAsync();
        try
        {
            var todos = (await guias.PendientesAsync(new())).Filas; GuiaComprobanteClave K(string id) => todos.First(f => f.Comprobante == id).Clave;
            var g = (await guias.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [K("000100000318X"), K("000100000101R")] }, Guid.NewGuid())).Comprobante; rg.Guias.Add(g);
            var r = await recorridos.VerAsync(g); Assert.Null(r.Seguimiento);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.EnlaceAsync(g, false));
            r.Salida = new() { Domicilio = "Córdoba 451", Localidad = "Marcos Paz" }; await recorridos.UbicarAsync(r); r.Paradas[0].Indicaciones = "Entrar por <b>atrás</b>"; r.Paradas[0].EntregaModificada = true; await recorridos.GrabarAsync(r, false);
            Assert.Equal(2, r.Paradas.Count);

            var viejo = await s.EnlaceAsync(g, false); Assert.Equal(viejo, await s.EnlaceAsync(g, false));
            var enlace = await s.EnlaceAsync(g, true); Assert.NotEqual(viejo, enlace); Assert.StartsWith($"{Empresa}/reparto/", enlace);

            using var http = new HttpClient { BaseAddress = new(raiz + "/") };
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(viejo + "/datos")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("otra/reparto/" + enlace[^24..] + "/datos")).StatusCode);
            var pagina = await http.GetAsync(enlace); Assert.Equal("no-referrer", pagina.Headers.GetValues("Referrer-Policy").Single()); Assert.Contains("noindex", pagina.Headers.GetValues("X-Robots-Tag").Single());
            Task<HttpResponseMessage> Enviar(params object[] eventos) => http.PostAsJsonAsync(enlace + "/eventos", new { eventos });
            async Task<GuiaRecorrido> Ver() { var x = await recorridos.VerAsync(g); return x; }
            var (p1, p2) = (r.Paradas[0].Clave, r.Paradas[1].Clave);

            // Antes de salir no se guarda la posición.
            await Enviar(new { tipo = "posicion", lat = -34.7, lng = -58.8 }); Assert.Null((await Ver()).Seguimiento!.Punto);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync(enlace + "/eventos", new { eventos = Array.Empty<object>() })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync(enlace + "/eventos", new StringContent("{mal", System.Text.Encoding.UTF8, "application/json"))).StatusCode);
            // Dos avisos que esperaron señal: la hora es la de cuando pasó. Una parada ajena se rechaza sin perder el resto.
            var rta = await (await Enviar(new { tipo = "inicio", hace = 3_600_000 }, new { tipo = "entrega", clave = "AJENA|X", estado = "E" }, new { tipo = "entrega", clave = p1, estado = "E", recibio = "Ana", hace = 1_800_000, lat = -34.7, lng = -58.8, precision = 12.7 })).Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal([1], rta.GetProperty("rechazados").EnumerateArray().Select(x => x.GetInt32()));
            var v = await Ver(); var e1 = v.Paradas.Single(p => p.Clave == p1).Entrega!;
            Assert.Equal(("E", "Ana", 13), (e1.Estado, e1.Recibio, e1.Precision!.Value)); Assert.InRange((v.Seguimiento!.Ahora - e1.FechaHora).TotalMinutes, 29.8, 30.5); Assert.InRange((v.Seguimiento.Ahora - v.Seguimiento.Inicio!.Value).TotalMinutes, 59.8, 60.5);
            // Uno más viejo no pisa al más nuevo; uno nuevo sí, y se puede deshacer.
            await Enviar(new { tipo = "entrega", clave = p1, estado = "N", motivo = "Viejo", hace = 2_400_000 }); Assert.Equal("E", (await Ver()).Paradas.Single(p => p.Clave == p1).Entrega!.Estado);
            Assert.Contains((await guias.ListarAsync(new() { Texto = g })).Filas, f => f.Comprobante == g && f.Reparto == "En reparto · 1 de 2");
            await Enviar(new { tipo = "entrega", clave = p1, estado = "" }); Assert.Null((await Ver()).Paradas.Single(p => p.Clave == p1).Entrega);
            await cn.ExecuteAsync("DELETE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA WHERE IdComprobante = @g; UPDATE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO SET Inicio = NULL, Fin = NULL, Latitud = NULL, Longitud = NULL, PosicionFecha = NULL WHERE IdComprobante = @g;", new { g });

            if (CargaComprobantesBrowserFactAttribute.BrowserPath is { } navegador) await EnElCelularAsync(navegador, $"{raiz}/{enlace}", Ver, p1, p2);

            // Finalizada o anulada en la oficina, el chofer no marca más.
            await guias.AnularAsync(g);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(enlace + "/datos")).StatusCode); Assert.Equal(HttpStatusCode.NotFound, (await Enviar(new { tipo = "inicio" })).StatusCode);
        }
        finally { await rr.RestaurarAsync(); await rg.RestaurarAsync(); }
    }

    private static async Task EnElCelularAsync(string navegador, string url, Func<Task<GuiaRecorrido>> ver, string p1, string p2)
    {
        var shots = Environment.GetEnvironmentVariable("LOGISTICA_UI_SHOTS");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, ExecutablePath = navegador });
        await using var celular = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 390, Height = 780 }, HasTouch = true, IsMobile = true, Permissions = ["geolocation"], Geolocation = new() { Latitude = -34.78f, Longitude = -58.83f, Accuracy = 15 } });
        var page = await celular.NewPageAsync(); var errores = new List<string>(); page.PageError += (_, e) => errores.Add(e); page.SetDefaultTimeout(10000);
        async Task Foto(string n)
        {
            if (shots is { Length: > 0 }) { Directory.CreateDirectory(shots); await page.ScreenshotAsync(new() { Path = Path.Combine(shots, n + ".png"), FullPage = true }); }
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"), n + ": desborda a lo ancho");
            Assert.DoesNotMatch("false|undefined|null|NaN", await page.InnerTextAsync("body"));
        }
        async Task<GuiaRecorrido> Hasta(Func<GuiaRecorrido, bool> ok) { GuiaRecorrido r; for (var i = 0; ; i++) { r = await ver(); if (ok(r)) return r; Assert.True(i < 40, "No llegó al servidor"); await Task.Delay(250); } }
        ILocator Boton(string t) => page.GetByRole(AriaRole.Button, new() { Name = t, Exact = true });

        await page.GotoAsync(url);
        await Boton("Iniciar el reparto").WaitForAsync(); Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "Entregado", Exact = true }).CountAsync());
        Assert.True(await page.GetByText("Entrar por <b>atrás</b>").IsVisibleAsync());
        await Foto("20-chofer-inicio");
        await Boton("Iniciar el reparto").ClickAsync();
        await Hasta(r => r.Seguimiento is { EnCurso: true, Punto: not null });
        await Foto("21-chofer-en-curso");
        await Boton("Entregado").ClickAsync();
        await page.GetByLabel("Quién recibió (opcional)").FillAsync("Juan Pérez"); await Foto("22-chofer-entregado");
        await Boton("Confirmar").ClickAsync();
        await Hasta(r => r.Paradas.Single(p => p.Clave == p1).Entrega is { Estado: "E", Recibio: "Juan Pérez", Punto: not null });

        // Sin señal: se marca, se recarga la página y nada se pierde.
        await page.WaitForFunctionAsync("async () => (await (await caches.open('reparto-v1')).keys()).length >= 3");
        await celular.SetOfflineAsync(true);
        await Boton("No entregado").ClickAsync(); await Boton("Confirmar").ClickAsync();
        Assert.True(await page.GetByText("Elegí un motivo.").IsVisibleAsync()); await Foto("23-chofer-motivo");
        await page.GetByLabel("No había quien reciba").CheckAsync(); await Boton("Confirmar").ClickAsync();
        await page.GetByText("Sin señal. Lo que marcaste está guardado").WaitForAsync();
        await page.ReloadAsync();
        await page.GetByText("Sin señal. Lo que marcaste está guardado").WaitForAsync(); Assert.True(await page.GetByText("2 de 2").IsVisibleAsync());
        await Foto("24-chofer-sin-senal");
        Assert.Null((await ver()).Paradas.Single(p => p.Clave == p2).Entrega);
        await celular.SetOfflineAsync(false);
        await Hasta(r => r.Paradas.Single(p => p.Clave == p2).Entrega is { Estado: "N", Motivo: "No había quien reciba" });
        await page.GetByText("Sin señal").WaitForAsync(new() { State = WaitForSelectorState.Detached });

        await Boton("Terminar el reparto").ClickAsync(); await Boton("Terminar").ClickAsync();
        await Hasta(r => r.Seguimiento is { Fin: not null });
        await page.GetByText("Reparto terminado.").WaitForAsync(); await Foto("25-chofer-terminado");
        Assert.Empty(errores);
    }
}
