using System.Net.Http.Json;
using System.Text.Json;
using AlfaCore.Models;

namespace AlfaCore.Services;

public interface IUbicadorDirecciones
{
    /// <summary>Coordenadas aproximadas de una dirección argentina; null si no aparece. Si hay varias, la más cercana a <paramref name="cerca"/>.</summary>
    Task<GuiaPunto?> UbicarAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default);
    /// <summary>El centro de una localidad, para acercar el mapa cuando no aparece la dirección; null si no se encuentra.</summary>
    Task<GuiaPunto?> UbicarLocalidadAsync(string localidad, CancellationToken ct = default);
}

/// <summary>
/// Georef, el servicio público de direcciones del Estado argentino (apis.datos.gob.ar/georef). No usa clave y sus resultados se pueden
/// guardar. Solo recibe la calle, la altura y la localidad: ni la cuenta ni el nombre del cliente.
/// </summary>
public sealed class GeorefUbicador(IHttpClientFactory http)
{
    public const string HttpClientName = "Georef";

    public async Task<GuiaPunto?> UbicarAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default)
    {
        var (calle, lugar, provincia) = GuiaRecorridoCalculo.DireccionCompleta(domicilio, localidad);
        // Sin altura o sin localidad daría un punto cualquiera: mejor que lo ubique el usuario.
        if (calle is null || lugar.Length < 3) return null;
        // En la Capital, Georef no tiene los barrios como localidad: alcanza con la calle y la altura.
        if (provincia == GuiaRecorridoCalculo.Caba) return await BuscarAsync(calle, "", "", provincia, cerca, ct);
        // La localidad del Alfa Gestión a veces es un partido o departamento.
        return await BuscarAsync(calle, "localidad", lugar, provincia, cerca, ct) ?? await BuscarAsync(calle, "departamento", lugar, provincia, cerca, ct);
    }

    private async Task<GuiaPunto?> BuscarAsync(string calle, string campo, string lugar, string provincia, GuiaPunto? cerca, CancellationToken ct)
    {
        var url = $"https://apis.datos.gob.ar/georef/api/direcciones?direccion={Uri.EscapeDataString(calle)}{(campo.Length > 0 ? $"&{campo}={Uri.EscapeDataString(lugar)}" : "")}{(provincia.Length > 0 ? $"&provincia={Uri.EscapeDataString(provincia)}" : "")}&max=10&campos=nomenclatura,ubicacion.lat,ubicacion.lon";
        using var r = await http.CreateClient(HttpClientName).GetAsync(url, ct);
        if (r.StatusCode == System.Net.HttpStatusCode.BadRequest) return null; // dirección que Georef no interpreta
        r.EnsureSuccessStatusCode();
        return Elegir(await r.Content.ReadFromJsonAsync<JsonElement>(ct), cerca);
    }

    public async Task<GuiaPunto?> UbicarLocalidadAsync(string localidad, CancellationToken ct = default)
    {
        var (lugar, provincia) = GuiaRecorridoCalculo.LugarBuscable(localidad);
        if (lugar.Length < 3 || provincia == GuiaRecorridoCalculo.Caba) return null;
        var url = $"https://apis.datos.gob.ar/georef/api/localidades?nombre={Uri.EscapeDataString(lugar)}{(provincia.Length > 0 ? $"&provincia={Uri.EscapeDataString(provincia)}" : "")}&max=1&campos=nombre,centroide.lat,centroide.lon";
        using var r = await http.CreateClient(HttpClientName).GetAsync(url, ct);
        if (!r.IsSuccessStatusCode) return null;
        return Elegir(await r.Content.ReadFromJsonAsync<JsonElement>(ct), null, "localidades", "centroide");
    }

    internal static GuiaPunto? Elegir(JsonElement respuesta, GuiaPunto? cerca, string lista = "direcciones", string campo = "ubicacion")
    {
        if (!respuesta.TryGetProperty(lista, out var ds) || ds.ValueKind != JsonValueKind.Array) return null;
        static double? N(JsonElement u, string p) => u.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        var puntos = ds.EnumerateArray().Where(d => d.TryGetProperty(campo, out var u) && u.ValueKind == JsonValueKind.Object)
            .Select(d => d.GetProperty(campo)).Select(u => GuiaRecorridoCalculo.Punto(N(u, "lat"), N(u, "lon"))).OfType<GuiaPunto>().ToList();
        return cerca is null ? puntos.FirstOrDefault() : puntos.MinBy(p => GuiaRecorridoCalculo.Km(cerca, p));
    }
}
