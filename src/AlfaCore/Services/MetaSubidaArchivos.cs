using System.Net.Http.Headers;
using System.Text.Json;

namespace AlfaCore.Services;

/// <summary>
/// Resumable Upload API de Meta: 1) abrir sesión en /{app-id}/uploads, 2) subir los bytes con
/// file_offset 0; devuelve el "h" (handle) que piden el ejemplo de encabezado de las plantillas y la
/// foto de perfil. El app id se obtiene del propio token (GET /app), así no hace falta configurarlo.
/// </summary>
internal static class MetaSubidaArchivos
{
    public static async Task<string> SubirAsync(HttpClient client, string graphUrl, string accessToken, byte[] bytes,
        string fileName, string fileType, CancellationToken ct)
    {
        var token = accessToken.Trim();
        var baseUrl = graphUrl.TrimEnd('/');

        using var appRequest = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/app");
        appRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var appId = await EnviarAsync(client, appRequest, "id", "identificar la app para subir el archivo", ct);

        var sessionUrl = $"{baseUrl}/{appId}/uploads"
            + $"?file_name={Uri.EscapeDataString(fileName)}&file_length={bytes.Length}&file_type={Uri.EscapeDataString(fileType)}";
        using var sessionRequest = new HttpRequestMessage(HttpMethod.Post, sessionUrl);
        sessionRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var sessionId = await EnviarAsync(client, sessionRequest, "id", "abrir la subida del archivo", ct);

        using var uploadRequest = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/{sessionId}");
        uploadRequest.Headers.TryAddWithoutValidation("Authorization", $"OAuth {token}");
        uploadRequest.Headers.TryAddWithoutValidation("file_offset", "0");
        uploadRequest.Content = new ByteArrayContent(bytes);
        return await EnviarAsync(client, uploadRequest, "h", "subir el archivo", ct);
    }

    private static async Task<string> EnviarAsync(HttpClient client, HttpRequestMessage request, string propiedad, string accion, CancellationToken ct)
    {
        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Meta devolvió {(int)response.StatusCode} al {accion}: {body}");
        using var doc = JsonDocument.Parse(body);
        var valor = doc.RootElement.TryGetProperty(propiedad, out var elemento) ? elemento.GetString() ?? string.Empty : string.Empty;
        return string.IsNullOrWhiteSpace(valor)
            ? throw new InvalidOperationException($"Meta no devolvió el dato esperado al {accion}.")
            : valor;
    }
}
