using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlfaCore.Services.ConsultasIa;

public sealed partial class ConsultasIaService
{
    /// <summary>
    /// Una llamada a la IA. Con <paramref name="alEscribir"/> la pide "en vivo" (stream) y le pasa el texto a medida que llega, para
    /// que la burbuja lo muestre escribiéndose (2026-12-17: con los puntitos la espera se sentía larga). Devuelve el cuerpo con la
    /// misma forma que la respuesta normal (choices[0].message, usage, model), así el resto del circuito no cambia.
    /// </summary>
    private static async Task<(bool Ok, int Status, string Cuerpo)> LlamarIaAsync(HttpClient http, JsonObject payload, Action<string>? alEscribir,
        CancellationToken ct)
    {
        if (alEscribir is not null)
        {
            payload["stream"] = true;
            payload["stream_options"] = new JsonObject { ["include_usage"] = true };
        }
        using var pedido = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        using var resp = await http.SendAsync(pedido, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode || alEscribir is null)
            return (resp.IsSuccessStatusCode, (int)resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));

        await using var flujo = await resp.Content.ReadAsStreamAsync(ct);
        using var lector = new StreamReader(flujo, Encoding.UTF8);
        return (true, (int)resp.StatusCode, await ArmarDesdeFlujoAsync(lector, alEscribir, ct));
    }

    /// <summary>
    /// Junta los pedazos del flujo (líneas "data: {...}") en una respuesta completa. El texto se avisa solo mientras no aparezca
    /// un pedido de herramientas: si la IA va a consultar algo, lo que escribió antes no es la respuesta final.
    /// </summary>
    internal static async Task<string> ArmarDesdeFlujoAsync(TextReader lector, Action<string>? alEscribir, CancellationToken ct)
    {
        var texto = new StringBuilder();
        var herramientas = new SortedDictionary<int, (string? Id, string? Nombre, StringBuilder Args)>();
        string? modelo = null, fin = null;
        JsonNode? uso = null;
        while (await lector.ReadLineAsync(ct) is { } linea)
        {
            if (!linea.StartsWith("data:", StringComparison.Ordinal)) continue;
            var dato = linea[5..].Trim();
            if (dato == "[DONE]") break;
            if (dato.Length == 0) continue;
            JsonNode? pedazo;
            try { pedazo = JsonNode.Parse(dato); }
            catch (JsonException) { continue; }
            if (pedazo is null) continue;
            modelo ??= pedazo["model"]?.GetValue<string>();
            if (pedazo["usage"] is JsonObject u) uso = u.DeepClone();
            if (pedazo["choices"] is not JsonArray { Count: > 0 } opciones) continue;
            var opcion = opciones[0]!;
            if (opcion["finish_reason"]?.GetValue<string>() is { } f) fin = f;
            var delta = opcion["delta"];
            if (delta?["tool_calls"] is JsonArray llamadas)
            {
                foreach (var l in llamadas)
                {
                    var i = l?["index"]?.GetValue<int>() ?? 0;
                    var h = herramientas.TryGetValue(i, out var previa) ? previa : (null, null, new StringBuilder());
                    h.Id ??= l?["id"]?.GetValue<string>();
                    h.Nombre ??= l?["function"]?["name"]?.GetValue<string>();
                    if (l?["function"]?["arguments"]?.GetValue<string>() is { } a) h.Args.Append(a);
                    herramientas[i] = h;
                }
            }
            if (delta?["content"]?.GetValue<string>() is { Length: > 0 } c)
            {
                texto.Append(c);
                if (herramientas.Count == 0) alEscribir?.Invoke(texto.ToString());
            }
        }

        var mensaje = new JsonObject { ["role"] = "assistant", ["content"] = texto.Length > 0 ? texto.ToString() : null };
        if (herramientas.Count > 0)
            mensaje["tool_calls"] = new JsonArray(herramientas.Values.Select(h => (JsonNode)new JsonObject
            {
                ["id"] = h.Id ?? "",
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = h.Nombre ?? "", ["arguments"] = h.Args.ToString() }
            }).ToArray());
        var cuerpo = new JsonObject
        {
            ["model"] = modelo,
            ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["message"] = mensaje, ["finish_reason"] = fin }),
        };
        if (uso is not null) cuerpo["usage"] = uso;
        return cuerpo.ToJsonString();
    }
}
