using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>Opción de menú donde se hace algo: en AlfaCore (web) o en Alfa Gestión (programa de escritorio).</summary>
public sealed record AyudaOpcionMenu(string Sistema, string Camino);

/// <summary>Fragmento de documentación: manual de AlfaCore o base de conocimientos de Alfa Gestión (AlfaKnowledge).</summary>
public sealed record AyudaFragmento(string Sistema, string Fuente, string Titulo, string Texto, string? ComoLlegar = null, string? Id = null);

public sealed class AyudaSistemaResultado
{
    /// <summary>El cliente usa Alfa Gestión (cliente legacy): se busca también en su menú y en la base de conocimientos.</summary>
    public bool UsaAlfaGestion { get; init; }
    public List<AyudaOpcionMenu> Opciones { get; init; } = [];
    public List<AyudaFragmento> Fragmentos { get; init; } = [];
    public List<string> Avisos { get; init; } = [];
}

public interface IAyudaSistemaService
{
    /// <summary>Cómo se hace algo en el sistema: opciones de menú y documentación de AlfaCore y, si el cliente lo usa, de Alfa Gestión.</summary>
    Task<AyudaSistemaResultado> BuscarAsync(string consulta, CancellationToken ct = default);
}

/// <summary>
/// "¿Cómo cargo un cheque?" desde el Asistente IA (2026-12-04). Se decide por tema y no por cliente: un cliente
/// legacy cobra en Alfa Gestión pero puede usar el punto de venta de AlfaCore. La IA recibe las dos fuentes con su
/// sistema y responde primero con AlfaCore; lo de Alfa Gestión va como nota. Un cliente SaaS nunca ve Alfa Gestión.
/// La base de conocimientos es una sola, la de ALFA NET: su configuración se lee de ALFANET2007 (conexión AlfaGestion).
/// </summary>
public sealed class AyudaSistemaService(
    IMenuService menu,
    ISessionService session,
    ICentralAdminService central,
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory,
    IAppEventService events) : IAyudaSistemaService
{
    public const string AlfaCore = "AlfaCore";
    public const string AlfaGestion = "Alfa Gestión";
    private const string Modulo = "ConsultasIA";
    private const int MaxOpciones = 6;
    private const int MaxFragmentos = 4;

    private static readonly ConcurrentDictionary<string, (DateTime Hasta, IReadOnlyList<OpcionEscritorio> Opciones)> MenuEscritorio = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AyudaSistemaResultado> BuscarAsync(string consulta, CancellationToken ct = default)
    {
        consulta = (consulta ?? string.Empty).Trim();
        if (consulta.Length > 500) consulta = consulta[..500];
        var terminos = AyudaManuales.TerminosBusqueda(consulta).Where(t => t.Length > 2).ToArray();
        var resultado = new AyudaSistemaResultado { UsaAlfaGestion = await UsaAlfaGestionAsync(ct) };
        if (terminos.Length == 0) return resultado;

        // AlfaCore: el menú web que ve el usuario y los manuales.
        IReadOnlyList<ShellMenuSearchItemDto> web = [];
        try { web = await menu.GetSearchItemsAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { resultado.Avisos.Add("No se pudo leer el menú de AlfaCore."); }
        resultado.Opciones.AddRange(OpcionesWeb(web, terminos));
        resultado.Fragmentos.AddRange(AyudaIaService.Recuperar(consulta, string.Empty).Take(MaxFragmentos)
            .Select(f => new AyudaFragmento(AlfaCore, "Manual de AlfaCore", f.Titulo, f.Contenido, AyudaIaService.ComoLlegar(f, web), f.Id)));

        if (!resultado.UsaAlfaGestion) return resultado;

        // Alfa Gestión: su menú de escritorio (TA_MENU) y la base de conocimientos de ALFA NET.
        try { resultado.Opciones.AddRange(OpcionesEscritorio(await LeerMenuEscritorioAsync(ct), terminos)); }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException) { resultado.Avisos.Add("No se pudo leer el menú de Alfa Gestión."); }
        var (fragmentos, aviso) = await BuscarConocimientoAsync(consulta, ct);
        resultado.Fragmentos.AddRange(fragmentos);
        if (aviso is not null) resultado.Avisos.Add(aviso);
        return resultado;
    }

    private async Task<bool> UsaAlfaGestionAsync(CancellationToken ct)
    {
        try { return await central.EsClienteLegacyActualAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
    }

    // ---- menú -------------------------------------------------------------------------------------------------------

    internal static IEnumerable<AyudaOpcionMenu> OpcionesWeb(IEnumerable<ShellMenuSearchItemDto> items, IReadOnlyCollection<string> terminos) =>
        items.Where(i => !i.EsModulo && !string.IsNullOrWhiteSpace(i.Nombre))
            .Select(i => (i, puntos: Puntaje(i.Nombre, $"{i.SeccionNombre} {i.Descripcion}", terminos)))
            .Where(x => x.puntos > 0).OrderByDescending(x => x.puntos).ThenBy(x => x.i.Nombre.Length)
            .Select(x => new AyudaOpcionMenu(AlfaCore, Camino(x.i.ModuloNombre, x.i.SeccionNombre, x.i.Nombre)))
            .DistinctBy(o => o.Camino).Take(MaxOpciones);

    internal static IEnumerable<AyudaOpcionMenu> OpcionesEscritorio(IEnumerable<OpcionEscritorio> opciones, IReadOnlyCollection<string> terminos) =>
        opciones.Select(o => (o, puntos: Puntaje(o.Nombre, $"{o.Seccion} {o.Descripcion}", terminos)))
            .Where(x => x.puntos > 0).OrderByDescending(x => x.puntos).ThenBy(x => x.o.Nombre.Length)
            .Select(x => new AyudaOpcionMenu(AlfaGestion, Camino(x.o.Modulo, x.o.Seccion, x.o.Nombre)))
            .DistinctBy(o => o.Camino).Take(MaxOpciones);

    /// <summary>3 puntos por palabra en el nombre de la opción, 1 si está solo en la sección o la descripción (como la ayuda).</summary>
    internal static int Puntaje(string nombre, string resto, IReadOnlyCollection<string> terminos)
    {
        var n = AyudaManuales.Normalizar(nombre);
        var r = AyudaManuales.Normalizar(resto);
        return terminos.Sum(t => n.Contains(t, StringComparison.Ordinal) ? 3 : r.Contains(t, StringComparison.Ordinal) ? 1 : 0);
    }

    internal static string Camino(params string?[] partes) =>
        string.Join(" → ", partes.Select(p => (p ?? string.Empty).Trim()).Where(p => p.Length > 0)
            .Aggregate(new List<string>(), (acc, p) => { if (acc.Count == 0 || !string.Equals(acc[^1], p, StringComparison.OrdinalIgnoreCase)) acc.Add(p); return acc; }));

    internal sealed record OpcionEscritorio(string Modulo, string Seccion, string Nombre, string Descripcion);

    /// <summary>Opciones habilitadas del programa de escritorio (PROCESO "Shell:X"). Se guardan 10 minutos por base.</summary>
    private async Task<IReadOnlyList<OpcionEscritorio>> LeerMenuEscritorioAsync(CancellationToken ct)
    {
        var cs = session.GetConnectionString();
        if (string.IsNullOrWhiteSpace(cs)) return [];
        if (MenuEscritorio.TryGetValue(cs, out var guardado) && guardado.Hasta > DateTime.UtcNow) return guardado.Opciones;
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);
        var filas = (await cn.QueryAsync<OpcionEscritorio>(new CommandDefinition("""
            SELECT ISNULL(LTRIM(RTRIM(m.Nombre)), N'') AS Modulo, ISNULL(LTRIM(RTRIM(s.Nombre)), N'') AS Seccion,
                   LTRIM(RTRIM(o.Nombre)) AS Nombre, ISNULL(CAST(o.DESCRIPCION AS nvarchar(400)), N'') AS Descripcion
            FROM dbo.TA_MENU o
            OUTER APPLY (SELECT TOP (1) x.Nombre, x.Titulo FROM dbo.TA_MENU x WHERE x.Clave = o.Titulo AND x.Clave <> o.Clave) s
            OUTER APPLY (SELECT TOP (1) y.Nombre FROM dbo.TA_MENU y WHERE y.Clave = s.Titulo AND y.Clave <> o.Titulo) m
            WHERE o.Habilitado = 1 AND LTRIM(o.Proceso) LIKE N'shell:%' AND ISNULL(o.Nombre, N'') <> N'';
            """, cancellationToken: ct))).ToList();
        MenuEscritorio[cs] = (DateTime.UtcNow.AddMinutes(10), filas);
        return filas;
    }

    // ---- base de conocimientos (AlfaKnowledge de ALFA NET) ------------------------------------------------------------

    private async Task<(IReadOnlyList<AyudaFragmento> Fragmentos, string? Aviso)> BuscarConocimientoAsync(string consulta, CancellationToken ct)
    {
        const string sinConocimiento = "La base de conocimientos de Alfa Gestión no respondió; se contesta solo con lo de AlfaCore.";
        Conexion? cfg;
        try { cfg = await LeerConexionAsync(ct); }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            await events.LogErrorAsync(Modulo, "AyudaConfig", ex, "No se pudo leer la configuración de AlfaKnowledge de ALFA NET.", ct: CancellationToken.None);
            return ([], sinConocimiento);
        }
        if (cfg is null) return ([], "La base de conocimientos de Alfa Gestión no está configurada.");

        try
        {
            var http = httpClientFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSegundos, 10, 40));
            http.DefaultRequestHeaders.Add("X-Api-Key", cfg.ApiKey);
            if (!string.IsNullOrWhiteSpace(cfg.KnowledgeBaseId)) http.DefaultRequestHeaders.Add("X-Knowledge-Base-Id", cfg.KnowledgeBaseId);

            // Búsqueda sin redactar (rápida). Un AlfaKnowledge que todavía no la tiene devuelve 404: se usan las citas de suggest-reply.
            using var resp = await http.PostAsJsonAsync($"{cfg.BaseUrl}/api/external/search", new { query = consulta, limit = MaxFragmentos, externalSystem = "AlfaCore" }, Json, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                using var viejo = await http.PostAsJsonAsync($"{cfg.BaseUrl}/api/external/suggest-reply",
                    new { customerMessage = consulta, mode = "reply-suggestion", externalSystem = "AlfaCore", limit = MaxFragmentos }, Json, ct);
                viejo.EnsureSuccessStatusCode();
                return (Fragmentos(await viejo.Content.ReadFromJsonAsync<Respuesta>(Json, ct), r => r.Citations), null);
            }
            resp.EnsureSuccessStatusCode();
            return (Fragmentos(await resp.Content.ReadFromJsonAsync<Respuesta>(Json, ct), r => r.Results), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            await events.LogErrorAsync(Modulo, "AyudaConocimiento", ex, "AlfaKnowledge no respondió a la búsqueda de ayuda.", ct: CancellationToken.None);
            return ([], sinConocimiento);
        }
    }

    internal static IReadOnlyList<AyudaFragmento> Fragmentos(Respuesta? r, Func<Respuesta, List<Cita>?> lista) =>
        (r is null ? null : lista(r) ?? [])?
            .Where(c => !string.IsNullOrWhiteSpace(c.PlainText))
            .Take(MaxFragmentos)
            .Select(c => new AyudaFragmento(AlfaGestion, "Base de conocimientos de Alfa Gestión",
                string.IsNullOrWhiteSpace(c.Title) ? "Alfa Gestión" : c.Title.Trim(),
                c.PlainText!.Length > 3000 ? c.PlainText[..3000] : c.PlainText))
            .ToList() ?? [];

    internal sealed class Respuesta
    {
        public List<Cita>? Results { get; set; }
        public List<Cita>? Citations { get; set; }
    }

    internal sealed class Cita
    {
        public string? Title { get; set; }
        public string? PlainText { get; set; }
    }

    private sealed record Conexion(string BaseUrl, string ApiKey, string KnowledgeBaseId, int TimeoutSegundos);

    /// <summary>La de ALFA NET (ALFANET2007, la que usa su propio WhatsApp): CONV_ALFAKNOWLEDGE_* de TA_CONFIGURACION.</summary>
    private async Task<Conexion?> LeerConexionAsync(CancellationToken ct)
    {
        var cs = configuration.GetConnectionString("AlfaGestion");
        if (string.IsNullOrWhiteSpace(cs)) return null;
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);
        var valores = (await cn.QueryAsync<(string Clave, string? Valor)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(CLAVE)), LTRIM(RTRIM(CAST(VALOR AS nvarchar(2000))))
            FROM dbo.TA_CONFIGURACION
            WHERE CLAVE IN (N'CONV_ALFAKNOWLEDGE_BASE_URL', N'CONV_ALFAKNOWLEDGE_API_KEY', N'CONV_ALFAKNOWLEDGE_KNOWLEDGE_BASE_ID', N'CONV_ALFAKNOWLEDGE_TIMEOUT_SECONDS');
            """, cancellationToken: ct))).ToDictionary(x => x.Clave, x => x.Valor ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        string V(string clave) => valores.TryGetValue(clave, out var v) ? v.Trim() : string.Empty;
        var url = V("CONV_ALFAKNOWLEDGE_BASE_URL").TrimEnd('/');
        var clave = V("CONV_ALFAKNOWLEDGE_API_KEY");
        if (url.Length == 0 || clave.Length == 0) return null;
        return new Conexion(url, clave, V("CONV_ALFAKNOWLEDGE_KNOWLEDGE_BASE_ID"),
            int.TryParse(V("CONV_ALFAKNOWLEDGE_TIMEOUT_SECONDS"), out var s) ? s : 20);
    }
}
