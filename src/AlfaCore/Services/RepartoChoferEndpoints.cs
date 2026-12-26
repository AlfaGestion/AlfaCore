using System.Net;
using System.Threading.RateLimiting;
using AlfaCore.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AlfaCore.Services;

/// <summary>
/// Página del chofer: /{empresa}/reparto/{clave}. Es HTML propio (wwwroot/reparto), no Blazor: en la calle la señal se corta y el teléfono se
/// bloquea, y una pantalla conectada al servidor perdería lo marcado. La página guarda los avisos en el teléfono y los manda cuando puede.
/// </summary>
public static class RepartoChoferEndpoints
{
    public const string Limite = "reparto-chofer";
    private const int MaximoCuerpo = 256 * 1024;
    private static readonly string Version = typeof(RepartoChoferEndpoints).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];

    /// <summary>Por conexión: alcanza para varios teléfonos detrás de una misma antena y frena a quien pruebe claves.</summary>
    public static void AgregarLimite(RateLimiterOptions o) => o.AddPolicy(Limite, c => RateLimitPartition.GetFixedWindowLimiter(
        $"reparto|{c.Connection.RemoteIpAddress}", _ => new FixedWindowRateLimiterOptions { PermitLimit = 240, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    public static void MapRepartoChoferEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/{idweb}/reparto").AllowAnonymous().RequireRateLimiting(Limite);
        // El alcance de un service worker es su carpeta: por eso sale de acá y no de /reparto.
        g.MapGet("/sw.js", (HttpContext c, IWebHostEnvironment env) =>
        {
            c.Response.Headers.CacheControl = "no-cache";
            return Results.File(Path.Combine(env.WebRootPath, "reparto", "sw.js"), "text/javascript; charset=utf-8");
        });
        g.MapGet("/{clave}", (HttpContext c) => { Encabezados(c); return Results.Content(Pagina(c.Request.PathBase), "text/html; charset=utf-8"); });
        g.MapGet("/{clave}/datos", async (string idweb, string clave, HttpContext c, IRepartoChoferService s, ILoggerFactory log, CancellationToken ct) =>
        {
            Encabezados(c);
            return await Responder(log, async () => await s.VerAsync(idweb, clave, ct) is { } d ? Results.Json(d) : Results.NotFound(), ct);
        });
        g.MapPost("/{clave}/eventos", async (string idweb, string clave, [FromBody] RepartoEnvio envio, HttpContext c, IRepartoChoferService s, ILoggerFactory log, CancellationToken ct) =>
        {
            Encabezados(c);
            if (envio.Eventos is not { Count: > 0 and <= RepartoChoferService.MaximoEventos } eventos) return Results.BadRequest();
            return await Responder(log, async () => await s.RegistrarAsync(idweb, clave, eventos, ct) is { } rechazados ? Results.Json(new { rechazados }) : Results.NotFound(), ct);
        }).WithMetadata(new RequestSizeLimitAttribute(MaximoCuerpo));
    }

    private static async Task<IResult> Responder(ILoggerFactory log, Func<Task<IResult>> f, CancellationToken ct)
    {
        try { return await f(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Results.StatusCode(499); }
        // El teléfono conserva los avisos y vuelve a probar: no hace falta contarle qué pasó.
        catch (Exception ex) { log.CreateLogger("Reparto").LogError(ex, "Falló un pedido de la página del chofer."); return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
    }

    private static void Encabezados(HttpContext c)
    {
        var h = c.Response.Headers;
        h.CacheControl = "no-store"; h["Referrer-Policy"] = "no-referrer"; h["X-Robots-Tag"] = "noindex, nofollow"; h.XContentTypeOptions = "nosniff"; h.XFrameOptions = "DENY";
        h.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; worker-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
    }

    private static string Pagina(PathString pathBase)
    {
        var raiz = WebUtility.HtmlEncode(pathBase.Value ?? "");
        return $"""
            <!DOCTYPE html>
            <html lang="es-AR">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="theme-color" content="#111827">
            <title>Reparto</title>
            <link rel="stylesheet" href="{raiz}/reparto/reparto.css?v={Version}">
            </head>
            <body>
            <div id="app" aria-live="off"><p class="cargando">Cargando el reparto…</p></div>
            <noscript><p class="cargando">Activá JavaScript en el navegador para usar esta página.</p></noscript>
            <script src="{raiz}/reparto/reparto.js?v={Version}"></script>
            </body>
            </html>
            """;
    }
}
