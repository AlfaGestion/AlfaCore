using System.Text.Json;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AlfaCore.Tests;

public sealed class GuiaRecorridoUbicadorTests
{
    private const string Osm = """
        [{"lat":"-31.40","lon":"-64.20","address":{"road":"Sarmiento","house_number":"100","city":"Córdoba","state":"Córdoba"}},
         {"lat":"-34.78","lon":"-58.84","address":{"road":"Sarmiento","town":"Marcos Paz","state":"Buenos Aires"}},
         {"lat":"-34.79","lon":"-58.85","address":{"town":"Marcos Paz","state":"Buenos Aires"}},
         {"lat":"-34.60","lon":"-58.38","address":{"road":"Sarmiento","suburb":"San Nicolás","state":"Ciudad Autónoma de Buenos Aires"}}]
        """;
    private sealed class Red(Func<Uri, (System.Net.HttpStatusCode, string)> f) : HttpMessageHandler, IHttpClientFactory
    {
        public List<Uri> Pedidos { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage m, CancellationToken ct) { lock (Pedidos) Pedidos.Add(m.RequestUri!); var (s, t) = f(m.RequestUri!); return Task.FromResult(new HttpResponseMessage(s) { Content = new StringContent(t, System.Text.Encoding.UTF8, "application/json") }); }
    }
    private static Task<GuiaPunto?> Ubicar(Red red, string domicilio = "Sarmiento 100", string localidad = "MARCOS PAZ (M)") => new DireccionesUbicador(new(red), new(red)).UbicarAsync(domicilio, localidad, null);

    [Fact]
    public void NominatimSoloAceptaCallesDeLaLocalidad()
    {
        var json = JsonSerializer.Deserialize<JsonElement>(Osm);
        Assert.Equal(new GuiaPunto(-34.78, -58.84), NominatimUbicador.Elegir(json, "Marcos Paz", "", null));
        Assert.Equal(new GuiaPunto(-34.60, -58.38), NominatimUbicador.Elegir(json, "Capital Federal", "", null));
        Assert.Null(NominatimUbicador.Elegir(json, "Mercedes", "", null)); Assert.NotNull(NominatimUbicador.Elegir(json, "Marcos Paz", "Buenos Aires", null)); Assert.Null(NominatimUbicador.Elegir(json, "Marcos Paz", "Mendoza", null));
        Assert.Null(NominatimUbicador.Elegir(JsonSerializer.Deserialize<JsonElement>("{}"), "Marcos Paz", "", null));
    }

    [Fact]
    public async Task LaProvinciaEscritaEnLaLocalidadEligeElPueblo()
    {
        const string nada = """{"direcciones":[]}""";
        var red = new Red(u => (System.Net.HttpStatusCode.OK, u.Host.StartsWith("apis.datos") ? nada : "[]"));
        Assert.Null(await Ubicar(red, "Pellegrini 344", "marcos paz, bs. as."));
        Assert.Contains("&localidad=marcos%20paz&provincia=Buenos%20Aires&", red.Pedidos[0].AbsoluteUri); Assert.Contains("&city=marcos%20paz&state=Buenos%20Aires&", red.Pedidos[2].AbsoluteUri);
        red.Pedidos.Clear(); await Ubicar(red, "Honduras 4000", "Palermo, CABA");
        Assert.DoesNotContain("localidad=", red.Pedidos[0].Query); Assert.Contains("&provincia=Ciudad%20Aut%C3%B3noma", red.Pedidos[0].AbsoluteUri);
    }

    [Fact]
    public async Task UsaNominatimSoloSiGeorefNoLaTiene()
    {
        var ok = System.Net.HttpStatusCode.OK; bool Georef(Uri u) => u.Host.StartsWith("apis.datos");
        var red = new Red(u => Georef(u) ? (ok, """{"direcciones":[{"ubicacion":{"lat":-34.7,"lon":-58.8}}]}""") : throw new InvalidOperationException());
        Assert.Equal(new GuiaPunto(-34.7, -58.8), await Ubicar(red));
        red = new(u => (ok, Georef(u) ? """{"direcciones":[]}""" : Osm)); Assert.Equal(new GuiaPunto(-34.78, -58.84), await Ubicar(red)); Assert.DoesNotContain("%28M%29", red.Pedidos[^1].Query);
        red = new(u => (Georef(u) ? System.Net.HttpStatusCode.ServiceUnavailable : ok, Osm)); Assert.NotNull(await Ubicar(red));
        red = new(u => (Georef(u) ? ok : System.Net.HttpStatusCode.TooManyRequests, """{"direcciones":[]}""")); Assert.Null(await Ubicar(red));
        await Assert.ThrowsAsync<HttpRequestException>(() => Ubicar(new(_ => (System.Net.HttpStatusCode.ServiceUnavailable, ""))));
        red = new(_ => throw new InvalidOperationException()); Assert.Null(await Ubicar(red, "sin altura"));
    }
}

public sealed class GuiaRecorridoCalculoTests
{
    private static GuiaParada P(string cuenta, GuiaPunto? punto = null, string domicilio = "") => new() { Cuenta = cuenta, ClaveDomicilio = "D", Domicilio = domicilio, Localidad = "MARCOS PAZ", Punto = punto };

    [Fact]
    public void UnaParadaPorClienteYDomicilio()
    {
        var p = GuiaRecorridoCalculo.Paradas(
        [
            new() { Cuenta = "1", Domicilio = "Córdoba  451", Localidad = "Marcos Paz", Comprobante = "A" }, new() { Cuenta = "1", Domicilio = "CORDOBA 451.", Localidad = "MARCOS PAZ", Comprobante = "B" },
            new() { Cuenta = "1", Domicilio = "Rivadavia 10", Localidad = "Marcos Paz", Comprobante = "C" }, new() { Cuenta = "2", Domicilio = "Córdoba 451", Localidad = "Marcos Paz", Comprobante = "D" },
            new() { Cuenta = "9", Comprobante = "E", Compra = true }
        ]);
        Assert.Equal([2, 1, 1], p.Select(x => x.Comprobantes.Count));
        Assert.Equal("CORDOBA 451|MARCOS PAZ", p[0].ClaveDomicilio);
        Assert.True(GuiaRecorridoCalculo.Clave(new string('x', 200), "y").Length <= 110);
    }

    [Fact]
    public void LoAgregadoDespuesQuedaAlFinalComoNuevo()
    {
        var o = GuiaRecorridoCalculo.Ordenar([P("1"), P("2"), P("3")], new Dictionary<string, int> { ["3|D"] = 1, ["1|D"] = 2 });
        Assert.Equal(["3", "1", "2"], o.Select(x => x.Cuenta));
        Assert.Equal([false, false, true], o.Select(x => x.Nueva));
        Assert.DoesNotContain(GuiaRecorridoCalculo.Ordenar([P("1")], new Dictionary<string, int>()), x => x.Nueva);
    }

    [Theory]
    [InlineData("Cordoba", "451", "Cordoba 451")]
    [InlineData("AV BUSTILLO 15500", "0", "AV BUSTILLO 15500")]
    [InlineData("AV BUSTILLO 15500", "15500", "AV BUSTILLO 15500")]
    [InlineData("AV BUSTILLO", null, "AV BUSTILLO")]
    public void DomicilioDeLaFicha(string calle, string? numero, string esperado) => Assert.Equal(esperado, GuiaRecorridoCalculo.Domicilio(calle, numero));

    [Theory]
    [InlineData("AV BUSTILLO 15500  Dpto:2", "AV BUSTILLO 15500")]
    [InlineData("San Martín 100, piso 3", "San Martín 100")]
    [InlineData("San Martín", null)]
    [InlineData(".", null)]
    [InlineData("451", null)]
    public void SoloSeBuscaConCalleYAltura(string domicilio, string? esperado) => Assert.Equal(esperado, GuiaRecorridoCalculo.DireccionBuscable(domicilio));

    [Theory]
    [InlineData("ITUZAINGO (I)", "ITUZAINGO")]
    [InlineData("(Parque Patricios)", "Parque Patricios")]
    [InlineData(".", "")]
    public void LocalidadSinAclaraciones(string texto, string esperado) => Assert.Equal(esperado, GuiaRecorridoCalculo.LocalidadLimpia(texto));

    [Theory]
    [InlineData("pellegrini 344, buenos aires, argentina", "marcos paz", "pellegrini 344", "marcos paz", "Buenos Aires")]
    [InlineData("Pellegrini 344, Marcos Paz, Bs. As.", "", "Pellegrini 344", "Marcos Paz", "Buenos Aires")]
    [InlineData("Pellegrini 344, Mendoza", "San Martín, Córdoba", "Pellegrini 344", "San Martín", "Córdoba")]
    [InlineData("9 de Julio, 345", "Marcos Paz", "9 de Julio, 345", "Marcos Paz", "")]
    [InlineData("Pellegrini", "Marcos Paz", null, "Marcos Paz", "")]
    public void DireccionEscritaEntera(string domicilio, string localidad, string? calle, string lugar, string provincia) => Assert.Equal((calle, lugar, provincia), GuiaRecorridoCalculo.DireccionCompleta(domicilio, localidad));

    [Theory]
    [InlineData("marcos paz, bs. as.", "marcos paz", "Buenos Aires")]
    [InlineData("Marcos Paz Bs As", "Marcos Paz", "Buenos Aires")]
    [InlineData("San Martín, Mendoza", "San Martín", "Mendoza")]
    [InlineData("Marcos Paz - Pcia. de Buenos Aires, Argentina", "Marcos Paz", "Buenos Aires")]
    [InlineData("Ituzaingó (I), zona norte", "Ituzaingó", "")]
    [InlineData("Capital Federal", "Capital Federal", "Ciudad Autónoma de Buenos Aires")]
    [InlineData("Córdoba", "Córdoba", "")]
    [InlineData("Buenos Aires", "Buenos Aires", "")]
    [InlineData(" , ", "", "")]
    [InlineData(null, "", "")]
    public void LocalidadYProvincia(string? texto, string localidad, string provincia) => Assert.Equal((localidad, provincia), GuiaRecorridoCalculo.LugarBuscable(texto));

    [Theory]
    [InlineData("-34.783293, -58.835707", -34.783293, -58.835707)]
    [InlineData("(-34.783293,-58.835707)", -34.783293, -58.835707)]
    [InlineData("https://www.google.com/maps/@-34.7,-58.8,15z", -34.7, -58.8)]
    [InlineData("https://www.google.com/maps/place/X/@-34.7,-58.8,15z/data=!3m1!3d-34.75!4d-58.85", -34.75, -58.85)]
    [InlineData("https://www.google.com/maps/search/?api=1&query=-34.5%2C-58.5", -34.5, -58.5)]
    public void CoordenadasPegadas(string texto, double lat, double lng) => Assert.Equal(new GuiaPunto(lat, lng), GuiaRecorridoCalculo.LeerCoordenadas(texto));

    [Theory]
    [InlineData("")]
    [InlineData("Marcos Paz")]
    [InlineData("0.0, 0.0")]
    [InlineData("-134.78, -58.83")]
    public void CoordenadasQueNoSirven(string texto) => Assert.Null(GuiaRecorridoCalculo.LeerCoordenadas(texto));

    [Fact]
    public void LosTramosNoPasanDelMaximoYEncadenanElOrigen()
    {
        var paradas = Enumerable.Range(1, 12).Select(i => P($"{i}", new(-34 - i / 100d, -58.5))).ToList();
        paradas[1] = P("2", null, "Córdoba 451");
        var t = GuiaRecorridoCalculo.Tramos("-34,-58", paradas, true, 10);
        Assert.Equal(["Paradas 1 a 10", "Paradas 11 a 12 y vuelta"], t.Select(x => x.Texto));
        Assert.Contains("&origin=-34%2C-58&destination=-34.1%2C-58.5&waypoints=-34.01%2C-58.5%7CC%C3%B3rdoba%20451%2C%20MARCOS%20PAZ%2C%20Argentina%7C", t[0].Url);
        Assert.Contains("&origin=-34.1%2C-58.5&destination=-34%2C-58&", t[1].Url);
        Assert.All(t, x => Assert.True(x.Url.Length < 2048));
        var qr = GuiaRecorridoCalculo.Tramos("-34,-58", paradas, false, 4, desdeElTelefono: true);
        Assert.Equal(3, qr.Count); Assert.All(qr, x => Assert.DoesNotContain("origin=", x.Url));
        Assert.Equal("Vuelta", GuiaRecorridoCalculo.Tramos("-34,-58", paradas.Take(4).ToList(), true, 4)[1].Texto);
        Assert.Empty(GuiaRecorridoCalculo.Tramos("", [P("1") is var s ? new GuiaParada { Cuenta = s.Cuenta } : s], true, 4));
    }

    [Fact]
    public void DistanciaEnLineaRecta()
    {
        GuiaPunto a = new(-34.6, -58.4), b = new(-34.7, -58.4);
        Assert.Equal(11.12, GuiaRecorridoCalculo.Km(a, b), 2);
    }

    [Fact]
    public void DeVariasDireccionesIgualesLaMasCercanaALaSalida()
    {
        var json = JsonSerializer.Deserialize<JsonElement>("""{"direcciones":[{"ubicacion":{"lat":-31.4,"lon":-64.2}},{"ubicacion":{"lat":null,"lon":null}},{"ubicacion":{"lat":-34.7,"lon":-58.8}}]}""");
        Assert.Equal(new GuiaPunto(-34.7, -58.8), GeorefUbicador.Elegir(json, new(-34.6, -58.4)));
        Assert.Equal(new GuiaPunto(-31.4, -64.2), GeorefUbicador.Elegir(json, null));
        Assert.Null(GeorefUbicador.Elegir(JsonSerializer.Deserialize<JsonElement>("""{"direcciones":[]}"""), null));
    }
}

public sealed class GuiaRecorridoOptimizadorTests
{
    // 28/12/2026 es lunes.
    private static GuiaRecorrido R(params GuiaParada[] paradas) => new() { Guia = new() { Fecha = new(2026, 12, 28) }, Salida = new() { Punto = new(-34.6, -58.5), Hora = 480 }, Paradas = [.. paradas] };
    private static GuiaParada P(string id, double lat, double lng, params GuiaHorario[] horarios) => new() { Cuenta = id, ClaveDomicilio = "D", Nombre = id, Punto = new(lat, lng), Horarios = horarios };
    private static string Orden(IEnumerable<GuiaParada> p) => string.Concat(p.Select(x => x.Cuenta));
    private static GuiaRecorrido Azar(int semilla, int n, bool horarios)
    {
        var a = new Random(semilla);
        return R(Enumerable.Range(0, n).Select(i => P($"{(char)('A' + i)}", -34.6 + (a.NextDouble() - .5) * .3, -58.5 + (a.NextDouble() - .5) * .3,
            !horarios || a.Next(3) > 0 ? [] : a.Next(2) == 0 ? [new(1, 480, 600)] : [new(1, 480, 540), new(1, 660, 780)])).ToArray());
    }
    private static (int Fuera, int Termina) Medida(GuiaRecorrido r) { var p = GuiaRecorridoOptimizador.Planificar(r); return (p.Llegadas.Count(l => l.Fuera), p.Termina); }

    [Fact]
    public void LasHorasSalenDeLaDistanciaLaDescargaYLaEspera()
    {
        var r = R(P("A", -34.7, -58.5, new GuiaHorario(1, 540, 600)), P("B", -34.7, -58.5, new GuiaHorario(1, 480, 500)), P("C", -34.7, -58.5, new GuiaHorario(2, 480, 500)));
        r.Paradas[0].Minutos = 20;
        var p = GuiaRecorridoOptimizador.Planificar(r);
        // 11,12 km rectos = 14,46 por calle; a 30 km/h, 29 minutos. Espera a que abra a las 9.
        Assert.Equal((509, 31, false), (p.Llegadas[0].Hora!.Value, p.Llegadas[0].Espera, p.Llegadas[0].Fuera));
        Assert.Equal((560, true, "Recibe hasta las 08:20"), (p.Llegadas[1].Hora!.Value, p.Llegadas[1].Fuera, p.Llegadas[1].Motivo));
        Assert.Equal("No recibe ese día", p.Llegadas[2].Motivo);
        Assert.Equal(28.9, p.Km, 1); Assert.Equal(609, p.Termina);
    }

    [Fact]
    public void ElHorarioMandaSobreLaDistancia()
    {
        // B queda más lejos, pero cierra 9:00.
        var r = R(P("A", -34.62, -58.5), P("B", -34.68, -58.5, new GuiaHorario(1, 480, 510)));
        r.Paradas[0].Minutos = 40;
        Assert.Equal("BA", Orden(GuiaRecorridoOptimizador.Armar(r)));
        r.Paradas[1].Horarios = []; r.Salida.Vuelve = false;
        Assert.Equal("AB", Orden(GuiaRecorridoOptimizador.Armar(r)));
    }

    [Fact]
    public void LasFijasNoSeMuevenYLasSinUbicarVanAlFinal()
    {
        var r = Azar(3, 7, false);
        r.Paradas[0].Punto = null; r.Paradas[2].Fija = true; r.Paradas[6].Fija = true;
        var o = GuiaRecorridoOptimizador.Armar(r);
        Assert.Equal(7, o.Distinct().Count()); Assert.Equal("C", o[2].Cuenta); Assert.Equal("G", o[5].Cuenta); Assert.Equal("A", o[6].Cuenta);
        foreach (var p in r.Paradas) p.Fija = true;
        Assert.Equal("ABCDEFG", Orden(GuiaRecorridoOptimizador.Armar(r)));
        r.Salida.Punto = null; Assert.Equal("ABCDEFG", Orden(GuiaRecorridoOptimizador.Armar(r)));
        Assert.Empty(GuiaRecorridoOptimizador.Armar(R()));
    }

    /// <summary>Con 7 paradas se pueden probar los 5.040 órdenes: el propuesto tiene que ser de los mejores.</summary>
    [Fact]
    public void ComparadoConTodosLosOrdenesPosibles()
    {
        static IEnumerable<List<GuiaParada>> Todos(List<GuiaParada> p) => p.Count < 2 ? [p] : p.SelectMany(x => Todos(p.Where(y => y != x).ToList()).Select(r => r.Prepend(x).ToList()));
        for (var s = 0; s < 12; s++)
        {
            var r = Azar(s, 7, s % 2 == 0);
            var mejor = Todos(r.Paradas).Select(o => Medida(new() { Guia = r.Guia, Salida = r.Salida, Paradas = o })).Min();
            r.Paradas = GuiaRecorridoOptimizador.Armar(r); var m = Medida(r);
            Assert.Equal(mejor.Fuera, m.Fuera); Assert.InRange(m.Termina, mejor.Termina, mejor.Termina + (mejor.Fuera > 0 ? 45 : 3));
        }
    }

    [Fact]
    public void UnRepartoGrandeNoTardaYNoEmpeora()
    {
        var r = Azar(5, 60, true); var antes = Medida(r); var reloj = System.Diagnostics.Stopwatch.StartNew();
        r.Paradas = GuiaRecorridoOptimizador.Armar(r);
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(8), $"{reloj.Elapsed}"); Assert.Equal(60, r.Paradas.Distinct().Count()); Assert.True(Medida(r).CompareTo(antes) < 0);
    }

    [Fact]
    public void TextosYControlesDeHorarios()
    {
        Assert.Equal((510, null, null), (GuiaRecorridoOptimizador.LeerHora("08:30"), GuiaRecorridoOptimizador.LeerHora("25:00"), GuiaRecorridoOptimizador.LeerHora("")));
        Assert.Equal("01:05 (+1)", GuiaRecorridoOptimizador.Hora(1505));
        Assert.Equal((1, 7), (GuiaRecorridoOptimizador.Dia(new(2026, 12, 28)), GuiaRecorridoOptimizador.Dia(new(2026, 12, 27))));
        Assert.Equal("Lun a Mar 08:00 a 12:00 y 16:00 a 20:00; Sáb 08:00 a 13:00", GuiaRecorridoOptimizador.Texto([new(1, 960, 1200), new(1, 480, 720), new(2, 480, 720), new(2, 960, 1200), new(6, 480, 780)]));
        Assert.Equal("", GuiaRecorridoOptimizador.Validar([new(1, 480, 720), new(1, 960, 1200)]));
        Assert.NotEqual("", GuiaRecorridoOptimizador.Validar([new(1, 720, 480)])); Assert.NotEqual("", GuiaRecorridoOptimizador.Validar([new(1, 480, 720), new(1, 700, 800)]));
    }
}

[Collection("StockSql")]
public sealed class GuiaRecorridoSqlTests
{
    private static readonly string[] Tablas = ["ALFACORE_LOGISTICA_UBICACION", "ALFACORE_LOGISTICA_SALIDA", "ALFACORE_LOGISTICA_RECORRIDO", "ALFACORE_LOGISTICA_RECORRIDO_PARADA", "ALFACORE_LOGISTICA_ENTREGA", "ALFACORE_LOGISTICA_ENTREGA_HORARIO", "ALFACORE_LOGISTICA_SEGUIMIENTO", "ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA"];

    internal static async Task ScriptsAsync(SqlConnection cn)
    {
        foreach (var f in new[] { "2026-12-26-003__logistica_recorrido.sql", "2026-12-26-004__logistica_recorrido_horarios.sql", "2026-12-26-005__logistica_seguimiento.sql" })
            await cn.ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(CajaMovimientosSqlTests.Repo(), "src/AlfaCore/App_Data/updates", f)));
    }

    /// <summary>Ubica todo menos lo que no tiene altura, sin salir a internet.</summary>
    internal sealed class UbicadorFijo : IUbicadorDirecciones
    {
        public Task<GuiaPunto?> UbicarAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default)
            => Task.FromResult(domicilio.StartsWith("Inexistente") ? null : GuiaRecorridoCalculo.DireccionBuscable(domicilio) is { } d ? new GuiaPunto(-34.78 - d.Length / 1000d, -58.83) : null);
        public Task<GuiaPunto?> UbicarLocalidadAsync(string localidad, CancellationToken ct = default) => Task.FromResult<GuiaPunto?>(new(-34.78, -58.83));
    }
    internal static void Registrar(IServiceCollection s, string conexion)
    {
        GuiaCargaSqlTests.Registrar(s, conexion);
        s.AddSingleton<IUbicadorDirecciones, UbicadorFijo>(); s.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build()); s.AddSingleton<IGuiaRecorridoService, GuiaRecorridoService>();
        GuiaSeguimientoSqlTests.Registrar(s, conexion);
    }

    /// <summary>Lo que la prueba escribe fuera de la guía: fichas de clientes, clave del mapa y tablas del recorrido.</summary>
    internal sealed class Restaurador(string conexion)
    {
        private sealed class Xy { public string Codigo { get; set; } = ""; public double? X { get; set; } public double? Y { get; set; } public int? Transmision { get; set; } }
        private List<Xy> _fichas = []; private readonly Dictionary<string, List<dynamic>> _filas = []; private List<(string Clave, string? Valor)> _config = [];
        private const string Claves = "('LOGISTICA_GOOGLE_MAPS_KEY','LOGISTICA_RECORRIDO_MINUTOS','LOGISTICA_RECORRIDO_KMH','LOGISTICA_RECIBIO_OBLIGATORIO')";
        public async Task TomarConfiguracionAsync(SqlConnection cn)
            => _config = (await cn.QueryAsync<(string, string?)>($"SELECT CLAVE, VALOR FROM dbo.TA_CONFIGURACION WHERE CLAVE IN {Claves}")).ToList();
        public async Task RestaurarConfiguracionAsync(SqlConnection cn)
        {
            await cn.ExecuteAsync($"DELETE dbo.TA_CONFIGURACION WHERE CLAVE IN {Claves}");
            foreach (var (clave, valor) in _config) await cn.ExecuteAsync("INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR) VALUES (N'LOGISTICA', @clave, @valor)", new { clave, valor });
        }
        public async Task TomarAsync()
        {
            await using var cn = new SqlConnection(conexion);
            await TomarConfiguracionAsync(cn);
            _fichas = (await cn.QueryAsync<Xy>("SELECT CODIGO Codigo, X, Y, CONVERT(int,TRANSMISION) Transmision FROM dbo.MA_CUENTASADIC WHERE CODIGO IN (SELECT CUENTA FROM dbo.V_MV_CPTE WHERE IdReparto = -1)")).ToList();
            foreach (var t in Tablas) _filas[t] = (await cn.QueryAsync($"SELECT * FROM dbo.{t}")).ToList();
        }
        public async Task RestaurarAsync()
        {
            await using var cn = new SqlConnection(conexion);
            foreach (var f in _fichas) await cn.ExecuteAsync("UPDATE dbo.MA_CUENTASADIC SET X = @X, Y = @Y, TRANSMISION = @Transmision WHERE CODIGO = @Codigo", f);
            foreach (var t in Tablas)
            {
                await cn.ExecuteAsync($"DELETE dbo.{t}");
                foreach (IDictionary<string, object> f in _filas[t])
                    await cn.ExecuteAsync((t == "ALFACORE_LOGISTICA_SEGUIMIENTO" ? $"SET IDENTITY_INSERT dbo.{t} ON; " : "") + $"INSERT INTO dbo.{t} ({string.Join(",", f.Keys)}) VALUES ({string.Join(",", f.Keys.Select(k => "@" + k))})", f);
            }
            await RestaurarConfiguracionAsync(cn);
        }
    }

    /// <summary>La clave general del servidor vale si la base no tiene una propia, y no se copia en la base. Solo toca la configuración.</summary>
    [LogisticaSqlFact]
    public async Task ClaveDelMapaGeneralYPropia()
    {
        var conexion = Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")!;
        await using var cn = new SqlConnection(conexion);
        if (await cn.ExecuteScalarAsync<string>("SELECT TOP 1 IDCOMPROBANTE FROM dbo.MV_VIAJES WHERE TC = 'VJ' ORDER BY IDCOMPROBANTE") is not { } guia) return;
        var sc = new ServiceCollection(); sc.AddLogging(); Registrar(sc, conexion);
        await using var sp = sc.BuildServiceProvider();
        var s = sp.GetRequiredService<IGuiaRecorridoService>(); sp.GetRequiredService<IConfiguration>()["GoogleMaps:ApiKey"] = "CLAVE-SERVIDOR";
        var rr = new Restaurador(conexion); await rr.TomarConfiguracionAsync(cn);
        try
        {
            await s.GrabarConfiguracionAsync("CLAVE-PROPIA", 12, 25, true); var x = await s.VerAsync(guia); Assert.Equal(("CLAVE-PROPIA", true), (x.ClaveMapa, x.RecibioObligatorio));
            foreach (var clave in new[] { "", "CLAVE-SERVIDOR" })
            {
                await s.GrabarConfiguracionAsync(clave, 12, 25, false); var r = await s.VerAsync(guia); Assert.False(r.RecibioObligatorio); Assert.Equal(("CLAVE-SERVIDOR", ""), (r.ClaveMapa, r.ClaveMapaPropia));
                Assert.Equal("", await cn.ExecuteScalarAsync<string>("SELECT VALOR FROM dbo.TA_CONFIGURACION WHERE CLAVE = 'LOGISTICA_GOOGLE_MAPS_KEY'"));
            }
        }
        finally { await rr.RestaurarConfiguracionAsync(cn); }
    }

    [LogisticaSqlFact]
    public async Task CircuitoDelRecorrido()
    {
        var conexion = Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")!;
        await using var cn = new SqlConnection(conexion);
        await ScriptsAsync(cn); await ScriptsAsync(cn);
        var sc = new ServiceCollection(); sc.AddLogging(); Registrar(sc, conexion);
        await using var sp = sc.BuildServiceProvider();
        var (guias, s) = (sp.GetRequiredService<IGuiaCargaService>(), sp.GetRequiredService<IGuiaRecorridoService>());
        var rg = new GuiaCargaRestaurador(conexion); await rg.TomarAsync();
        var rr = new Restaurador(conexion); await rr.TomarAsync();
        try
        {
            await cn.ExecuteAsync("DELETE dbo.ALFACORE_LOGISTICA_SALIDA; DELETE dbo.ALFACORE_LOGISTICA_UBICACION;");
            var todos = (await guias.PendientesAsync(new())).Filas;
            GuiaComprobanteClave K(string id) => todos.First(f => f.Comprobante == id).Clave;
            var g = (await guias.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [K("000100000318X"), K("000100000101R")] }, Guid.NewGuid())).Comprobante; rg.Guias.Add(g);
            Assert.False((await guias.VerAsync(g)).TieneRecorrido);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => guias.ReporteAsync(g, GuiaReporte.Recorrido, false, true));

            var r = await s.VerAsync(g);
            Assert.False(r.Grabado); Assert.Equal(2, r.Paradas.SelectMany(p => p.Comprobantes).Count());
            r.Salida = new() { Domicilio = "Córdoba 451", Localidad = "Marcos Paz", Vuelve = true, Hora = 450 };
            await s.UbicarAsync(r);
            Assert.NotNull(r.Salida.Punto);
            var a = r.Paradas[0]; (a.Punto, a.Confirmada, a.Modificada) = (new(-34.5, -58.5), true, true);
            (a.Horarios, a.Minutos, a.Indicaciones, a.EntregaModificada, a.Fija) = ([new(1, 480, 720), new(1, 960, 1200)], 25, "Por el portón", true, true);
            r.Paradas.Reverse();
            var orden = r.Paradas.Select(p => p.Clave).ToList();
            await s.GrabarAsync(r, true);

            var v = await s.VerAsync(g);
            Assert.True(v.Grabado); Assert.Equal(orden, v.Paradas.Select(p => p.Clave)); Assert.Equal("Córdoba 451", v.Salida.Domicilio);
            Assert.DoesNotContain(v.Paradas, p => p.Nueva);
            var b = v.Paradas.Single(p => p.Clave == a.Clave); Assert.Equal((new GuiaPunto(-34.5, -58.5), true), (b.Punto, b.Confirmada));
            Assert.Equal(450, v.Salida.Hora); Assert.Equal((25, "Por el portón", true), (b.Minutos, b.Indicaciones, b.Fija)); Assert.Equal([new(1, 480, 720), new(1, 960, 1200)], b.Horarios);
            v.Paradas[0].Horarios = [new(1, 700, 600)]; v.Paradas[0].EntregaModificada = true;
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GrabarAsync(v, false));
            v = await s.VerAsync(g); b = v.Paradas.Single(p => p.Clave == a.Clave);
            // La confirmada del domicilio principal queda también en la ficha del cliente, donde la lee la app.
            if (b.Principal) Assert.Equal((-34.5, -58.5), await cn.QueryFirstAsync<(double, double)>("SELECT X, Y FROM dbo.MA_CUENTASADIC WHERE CODIGO = @c", new { c = b.Cuenta }));
            // Una aproximada no pisa a la confirmada.
            (b.Punto, b.Confirmada, b.Modificada) = (new(-30, -60), false, true); await s.GrabarAsync(v, false);
            Assert.Equal(new GuiaPunto(-34.5, -58.5), (await s.VerAsync(g)).Paradas.Single(p => p.Clave == a.Clave).Punto);

            var d = await guias.VerAsync(g);
            Assert.True(d.TieneRecorrido); Assert.Equal(d.Comprobantes.Select(c => c.Parada).Order(), d.Comprobantes.Select(c => c.Parada)); Assert.Equal(1, d.Comprobantes[0].Parada);
            foreach (var pdf in new[] { true, false })
            {
                var f = await guias.ReporteAsync(g, GuiaReporte.Recorrido | GuiaReporte.Guia, false, pdf);
                if (Environment.GetEnvironmentVariable("LOGISTICA_UI_SHOTS") is { Length: > 0 } dir) { Directory.CreateDirectory(dir); await File.WriteAllBytesAsync(Path.Combine(dir, pdf ? "recorrido.pdf" : "recorrido.xlsx"), f.Contenido); }
            }

            // Un comprobante sumado después aparece al final, y otra guía propone la salida habitual.
            await guias.AgregarAsync(g, [K("000100000097R")], false);
            var n = await s.VerAsync(g);
            if (n.Paradas.Count > orden.Count) Assert.True(n.Paradas[^1].Nueva);
            await guias.QuitarAsync(g, [K("000100000097R")], null);
            var g2 = (await guias.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [K("000100000097R")] }, Guid.NewGuid())).Comprobante; rg.Guias.Add(g2);
            var r2 = await s.VerAsync(g2);
            Assert.False(r2.Grabado); Assert.True(r2.TieneSalidaHabitual); Assert.Equal(450, r2.Salida.Hora); Assert.Equal("Córdoba 451", r2.Salida.Domicilio); Assert.NotNull(r2.Salida.Punto);
            if (r2.ClaveMapa.Length == 0) { await s.GrabarConfiguracionAsync("CLAVE-PRUEBA", 12, 25, false); var c = await s.VerAsync(g2); Assert.Equal(("CLAVE-PRUEBA", 12, 25), (c.ClaveMapa, c.MinutosParada, c.Velocidad)); }
            await guias.AnularAsync(g2);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GrabarAsync(r2, false));
        }
        finally { await rr.RestaurarAsync(); await rg.RestaurarAsync(); }
    }
}
