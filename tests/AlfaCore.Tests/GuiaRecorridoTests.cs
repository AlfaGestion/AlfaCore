using System.Text.Json;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AlfaCore.Tests;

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
        Assert.Equal(22.24, GuiaRecorridoCalculo.KmTotal(a, [P("1", b), P("2")], true), 2);
        Assert.Equal(0, GuiaRecorridoCalculo.KmTotal(null, [P("1")], true));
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

[Collection("StockSql")]
public sealed class GuiaRecorridoSqlTests
{
    private static readonly string[] Tablas = ["ALFACORE_LOGISTICA_UBICACION", "ALFACORE_LOGISTICA_SALIDA", "ALFACORE_LOGISTICA_RECORRIDO", "ALFACORE_LOGISTICA_RECORRIDO_PARADA"];

    /// <summary>Ubica todo menos lo que no tiene altura, sin salir a internet.</summary>
    internal sealed class UbicadorFijo : IUbicadorDirecciones
    {
        public Task<GuiaPunto?> UbicarAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default)
            => Task.FromResult(GuiaRecorridoCalculo.DireccionBuscable(domicilio) is { } d ? new GuiaPunto(-34.78 - d.Length / 1000d, -58.83) : null);
    }
    internal static void Registrar(IServiceCollection s, string conexion)
    {
        GuiaCargaSqlTests.Registrar(s, conexion);
        s.AddSingleton<IUbicadorDirecciones, UbicadorFijo>(); s.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()); s.AddSingleton<IGuiaRecorridoService, GuiaRecorridoService>();
    }

    /// <summary>Lo que la prueba escribe fuera de la guía: fichas de clientes, clave del mapa y tablas del recorrido.</summary>
    internal sealed class Restaurador(string conexion)
    {
        private sealed class Xy { public string Codigo { get; set; } = ""; public double? X { get; set; } public double? Y { get; set; } public int? Transmision { get; set; } }
        private List<Xy> _fichas = []; private readonly Dictionary<string, List<dynamic>> _filas = [];
        public async Task TomarAsync()
        {
            await using var cn = new SqlConnection(conexion);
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
                    await cn.ExecuteAsync($"INSERT INTO dbo.{t} ({string.Join(",", f.Keys)}) VALUES ({string.Join(",", f.Keys.Select(k => "@" + k))})", f);
            }
            await cn.ExecuteAsync("DELETE dbo.TA_CONFIGURACION WHERE CLAVE = 'LOGISTICA_GOOGLE_MAPS_KEY' AND VALOR = 'CLAVE-PRUEBA'");
        }
    }

    [LogisticaSqlFact]
    public async Task CircuitoDelRecorrido()
    {
        var conexion = Environment.GetEnvironmentVariable("LOGISTICA_TEST_SQL")!;
        await using var cn = new SqlConnection(conexion);
        var script = await File.ReadAllTextAsync(Path.Combine(CajaMovimientosSqlTests.Repo(), "src/AlfaCore/App_Data/updates/2026-12-26-003__logistica_recorrido.sql"));
        await cn.ExecuteAsync(script); await cn.ExecuteAsync(script);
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
            r.Salida = new() { Domicilio = "Córdoba 451", Localidad = "Marcos Paz", Vuelve = true };
            await s.UbicarAsync(r);
            Assert.NotNull(r.Salida.Punto);
            var a = r.Paradas[0]; (a.Punto, a.Confirmada, a.Modificada) = (new(-34.5, -58.5), true, true);
            r.Paradas.Reverse();
            var orden = r.Paradas.Select(p => p.Clave).ToList();
            await s.GrabarAsync(r, true);

            var v = await s.VerAsync(g);
            Assert.True(v.Grabado); Assert.Equal(orden, v.Paradas.Select(p => p.Clave)); Assert.Equal("Córdoba 451", v.Salida.Domicilio);
            Assert.DoesNotContain(v.Paradas, p => p.Nueva);
            var b = v.Paradas.Single(p => p.Clave == a.Clave); Assert.Equal((new GuiaPunto(-34.5, -58.5), true), (b.Punto, b.Confirmada));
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
            await guias.AgregarAsync(g, K("000100000097R"), false);
            var n = await s.VerAsync(g);
            if (n.Paradas.Count > orden.Count) Assert.True(n.Paradas[^1].Nueva);
            await guias.QuitarAsync(g, [K("000100000097R")], null);
            var g2 = (await guias.GrabarAsync(new() { Fecha = DateTime.Today, Comprobantes = [K("000100000097R")] }, Guid.NewGuid())).Comprobante; rg.Guias.Add(g2);
            var r2 = await s.VerAsync(g2);
            Assert.False(r2.Grabado); Assert.Equal("Córdoba 451", r2.Salida.Domicilio); Assert.NotNull(r2.Salida.Punto);
            if (r2.ClaveMapa.Length == 0) { await s.GrabarClaveMapaAsync("CLAVE-PRUEBA"); Assert.Equal("CLAVE-PRUEBA", (await s.VerAsync(g2)).ClaveMapa); }
            await guias.AnularAsync(g2);
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => s.GrabarAsync(r2, false));
        }
        finally { await rr.RestaurarAsync(); await rg.RestaurarAsync(); }
    }
}
