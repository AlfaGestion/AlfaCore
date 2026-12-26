using System.Net.Http.Json;
using System.Text.Json;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Nominatim, el buscador de OpenStreetMap: segunda opción cuando Georef no encuentra la dirección. Copia de la rutina geocode-cliente de
/// wsAlfa (functions/alfago_geocode.py), sin depender de ese servicio. No usa clave y sus resultados se pueden guardar. Su política pide
/// identificarse y no más de una consulta por segundo: la espera es una sola para todo el servidor.
/// </summary>
public sealed class NominatimUbicador(IHttpClientFactory http, TimeProvider? reloj = null)
{
    public const string HttpClientName = "Nominatim";
    private static readonly SemaphoreSlim Turno = new(1, 1);
    private static long _ultima;
    private readonly TimeProvider _reloj = reloj ?? TimeProvider.System;

    public async Task<GuiaPunto?> UbicarAsync(string calle, string localidad, string provincia, GuiaPunto? cerca, CancellationToken ct = default)
    {
        const string comunes = "format=jsonv2&addressdetails=1&limit=5&countrycodes=ar";
        var (c, l) = (Uri.EscapeDataString(calle), Uri.EscapeDataString(localidad));
        // Por campos y, si no da con la localidad, como texto libre.
        return Elegir(await PedirAsync($"{comunes}&street={c}&city={l}{(provincia.Length > 0 ? $"&state={Uri.EscapeDataString(provincia)}" : "")}&country=Argentina", ct), localidad, provincia, cerca)
            ?? Elegir(await PedirAsync($"{comunes}&q={Uri.EscapeDataString($"{calle}, {localidad}, {(provincia.Length > 0 ? provincia + ", " : "")}Argentina")}", ct), localidad, provincia, cerca);
    }

    private async Task<JsonElement> PedirAsync(string consulta, CancellationToken ct)
    {
        await Turno.WaitAsync(ct);
        try
        {
            var espera = TimeSpan.FromSeconds(1.1) - _reloj.GetElapsedTime(_ultima);
            if (_ultima != 0 && espera > TimeSpan.Zero) await Task.Delay(espera, ct);
            try
            {
                using var r = await http.CreateClient(HttpClientName).GetAsync($"https://nominatim.openstreetmap.org/search?{consulta}", ct);
                r.EnsureSuccessStatusCode();
                return await r.Content.ReadFromJsonAsync<JsonElement>(ct);
            }
            finally { _ultima = _reloj.GetTimestamp(); }
        }
        finally { Turno.Release(); }
    }

    private static readonly string[] Lugares = ["city", "town", "village", "hamlet", "municipality", "suburb", "city_district", "neighbourhood", "county", "state_district"];

    /// <summary>Un resultado que sea una calle y esté en la localidad pedida: el mismo nombre de calle existe en muchos pueblos.</summary>
    internal static GuiaPunto? Elegir(JsonElement respuesta, string localidad, string provincia, GuiaPunto? cerca)
    {
        if (respuesta.ValueKind != JsonValueKind.Array) return null;
        // La Capital se reconoce por la provincia ("Ciudad Autónoma de…"): "Buenos Aires" solo también es la provincia.
        bool EnElLugar(Func<string, string> dato) => EsCaba(localidad) || provincia == GuiaRecorridoCalculo.Caba ? GuiaRecorridoCalculo.Normalizar(dato("state")).Contains("AUTONOMA") : EnProvincia(provincia, dato("state")) && Lugares.Any(k => MismoLugar(localidad, dato(k)));
        var puntos = new List<(GuiaPunto Punto, bool ConAltura)>();
        foreach (var x in respuesta.EnumerateArray())
        {
            if (!x.TryGetProperty("address", out var a) || a.ValueKind != JsonValueKind.Object) continue;
            string T(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (T(a, "road").Length == 0 || !EnElLugar(k => T(a, k))) continue;
            var punto = GuiaRecorridoCalculo.LeerCoordenadas($"{T(x, "lat")},{T(x, "lon")}");
            // Argentina, con las islas.
            if (punto is { Lat: >= -56 and <= -21, Lng: >= -74.5 and <= -53 }) puntos.Add((punto, T(a, "house_number").Length > 0));
        }
        return puntos.OrderByDescending(p => p.ConAltura).ThenBy(p => cerca is null ? 0 : GuiaRecorridoCalculo.Km(cerca, p.Punto)).Select(p => p.Punto).FirstOrDefault();
    }

    private static string Plano(string lugar)
    {
        var v = $" {GuiaRecorridoCalculo.Normalizar(lugar)} ";
        foreach (var p in new[] { " CIUDAD AUTONOMA DE ", " CIUDAD DE ", " LOCALIDAD DE ", " PARTIDO DE ", " MUNICIPIO DE ", " DEPARTAMENTO ", " GENERAL " }) v = v.Replace(p, p == " GENERAL " ? " GRAL " : " ");
        v = v.Trim();
        return v is "CABA" or "C A B A" or "CAPITAL FEDERAL" or "CAPITAL" ? "BUENOS AIRES" : v;
    }
    private static bool EsCaba(string lugar) => Plano(lugar) == "BUENOS AIRES";
    private static bool EnProvincia(string pedida, string encontrada)
    {
        var (p, e) = (GuiaRecorridoCalculo.Normalizar(pedida), GuiaRecorridoCalculo.Normalizar(encontrada));
        return p.Length == 0 || e.StartsWith(p, StringComparison.Ordinal); // "Tierra del Fuego, Antártida e Islas…"
    }
    private static bool MismoLugar(string a, string b)
    {
        var (x, y) = (Plano(a), Plano(b));
        return x.Length > 0 && y.Length > 0 && (x == y || $" {x} ".Contains($" {y} ") || $" {y} ".Contains($" {x} "));
    }
}

/// <summary>Busca en Georef y, si no aparece o no responde, en Nominatim.</summary>
public sealed class DireccionesUbicador(GeorefUbicador georef, NominatimUbicador nominatim) : IUbicadorDirecciones
{
    public async Task<GuiaPunto?> UbicarAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default)
    {
        Exception? falla = null;
        try { if (await georef.UbicarAsync(domicilio, localidad, cerca, ct) is { } p) return p; }
        catch (Exception ex) when (SinServicio(ex, ct)) { falla = ex; }
        var (calle, lugar, provincia) = GuiaRecorridoCalculo.DireccionCompleta(domicilio, localidad);
        if (calle is null || lugar.Length < 3) return null;
        try { return await nominatim.UbicarAsync(calle, lugar, provincia, cerca, ct); }
        // Si Georef contestó que no la tiene, alcanza con esa respuesta; si fallaron los dos, se avisa.
        catch (Exception ex) when (SinServicio(ex, ct)) { return falla is null ? null : throw new HttpRequestException("No responde ningún servicio de direcciones.", falla); }
    }

    public async Task<GuiaPunto?> UbicarLocalidadAsync(string localidad, CancellationToken ct = default)
    {
        try { return await georef.UbicarLocalidadAsync(localidad, ct); } catch (Exception ex) when (SinServicio(ex, ct)) { return null; }
    }

    private static bool SinServicio(Exception ex, CancellationToken ct) => ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested;
}
