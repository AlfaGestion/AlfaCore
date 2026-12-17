using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlfaCore.Dir.Tools;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Puente entre las herramientas de negocio de AlfaCore.Dir y el chat con OpenAI: qué herramientas se ofrecen, cómo se
/// recortan los costos si el usuario no tiene ese permiso, cómo se pasan los resultados al modelo y a la pantalla, y cómo
/// se guardan las fechas de una consulta frecuente para que "este mes" siga siendo este mes al repetirla.
/// </summary>
internal static class ConsultasIaHerramientas
{
    /// <summary>
    /// Todas las consultas de Alfi (negocio, contabilidad, soporte y consulta libre). Cuáles se ofrecen en cada pregunta lo decide
    /// <see cref="ConsultasIaAccesos"/> con las pantallas que ve el usuario.
    /// </summary>
    public static readonly IReadOnlyList<DefinicionHerramienta> Definiciones = CatalogoHerramientas.Leer(CatalogoHerramientas.TiposAsistente);

    private static readonly Dictionary<string, DefinicionHerramienta> PorNombre = Definiciones.ToDictionary(d => d.Nombre, StringComparer.Ordinal);

    public static DefinicionHerramienta? Buscar(string? nombre) =>
        nombre is not null && PorNombre.TryGetValue(nombre, out var d) ? d : null;

    /// <summary>
    /// Herramienta propia de AlfaCore (no del MCP): la IA deja preparado un email. No manda nada; el usuario lo revisa y lo
    /// confirma en pantalla. Solo se ofrece si la base eligió "La IA prepara el email" y el usuario tiene el permiso.
    /// </summary>
    public const string PrepararEmail = "preparar_email";

    /// <summary>Cómo se hace algo en el sistema (manuales de AlfaCore y, si el cliente lo usa, Alfa Gestión). No lee datos.</summary>
    public const string BuscarAyuda = "buscar_ayuda_sistema";

    private static JsonObject DefinicionAyuda() => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = BuscarAyuda,
            ["description"] = "Busca cómo se hace una tarea en el sistema (cargar un cheque, anular una factura, dar de alta un artículo...): " +
                              "devuelve las opciones de menú donde se hace y la documentación de AlfaCore y de Alfa Gestión. " +
                              "Usar para preguntas de 'cómo hago', 'dónde está', 'para qué sirve'. No trae datos de la empresa.",
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["consulta"] = new JsonObject { ["type"] = "string", ["description"] = "La tarea en pocas palabras, con los términos del sistema (ej.: 'cobranza con cheque de tercero')." }
                },
                ["required"] = new JsonArray("consulta"),
                ["additionalProperties"] = false
            }
        }
    };

    private static JsonObject DefinicionEmail() => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = PrepararEmail,
            ["description"] = "Deja preparado un email para que el usuario lo revise, lo corrija si hace falta y lo confirme con el botón Enviar. " +
                              "NO lo envía. Usar solo cuando el usuario pide mandar algo por email o correo.",
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["para"] = new JsonObject { ["type"] = "string", ["description"] = "Direcciones de email separadas por ';'. Vacío si no se conoce." },
                    ["asunto"] = new JsonObject { ["type"] = "string", ["description"] = "Asunto corto." },
                    ["mensaje"] = new JsonObject { ["type"] = "string", ["description"] = "Cuerpo en texto simple, en castellano, sin inventar datos." },
                    ["adjuntar_tablas"] = new JsonObject { ["type"] = "boolean", ["description"] = "Adjuntar en Excel las tablas consultadas (las de esta respuesta o, si no hay, las de la anterior)." }
                },
                ["required"] = new JsonArray("para", "asunto", "mensaje", "adjuntar_tablas"),
                ["additionalProperties"] = false
            }
        }
    };

    /// <summary>Herramientas en el formato "tools" de chat/completions.</summary>
    /// <param name="accesos">Las áreas del usuario. Sin accesos no se ofrece ninguna consulta de datos (solo la ayuda).</param>
    public static JsonArray ParaOpenAi(bool conEmail = false, bool conPresupuesto = false, JsonArray? propias = null, ConsultasIaAccesos? accesos = null)
    {
        var arr = new JsonArray { DefinicionAyuda() };
        if (conEmail) arr.Add(DefinicionEmail());
        if (conPresupuesto) arr.Add(ConsultasIaPresupuestoService.Definicion());
        foreach (var p in propias ?? [])
            arr.Add(p!.DeepClone());
        foreach (var d in Definiciones.Where(d => accesos?.PuedeHerramienta(d.Nombre) == true))
            arr.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = d.Nombre,
                    ["description"] = d.Descripcion,
                    ["parameters"] = d.Esquema()
                }
            });
        return arr;
    }

    // ---- Costos y márgenes ---------------------------------------------------------------------------------------------

    private static readonly Regex ColumnaDeCosto = new("costo|margen|ganancia|rentabilidad|utilidad", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool EsColumnaDeCosto(string nombre) => ColumnaDeCosto.IsMatch(nombre);

    /// <summary>
    /// Ajusta los argumentos antes de ejecutar. Sin permiso de costos, el ranking por ganancia pasa a facturación
    /// (el orden por ganancia ya revela el margen). Devuelve el aviso a sumar, si cambió algo.
    /// </summary>
    public static (JsonElement Argumentos, string? Aviso) AjustarArgumentos(string herramienta, JsonElement argumentos, bool veCostos)
    {
        if (veCostos || herramienta != "ranking_articulos") return (argumentos, null);
        var obj = argumentos.ValueKind == JsonValueKind.Object ? JsonNode.Parse(argumentos.GetRawText())!.AsObject() : new JsonObject();
        var criterio = obj["criterio"] is JsonValue jv && jv.TryGetValue<string>(out var c) ? c.Trim().ToLowerInvariant() : null;
        if (criterio is "cantidad" or "facturacion") return (argumentos, null);
        obj["criterio"] = "facturacion";
        var aviso = criterio is null or "" ? null : "Sin permiso para ver costos y márgenes: el ranking se ordenó por facturación.";
        return (JsonSerializer.SerializeToElement(obj), aviso);
    }

    /// <summary>Saca de la respuesta toda columna, total, aviso y criterio que hable de costo, margen o ganancia.</summary>
    public static void QuitarCostos(ToolResponse r)
    {
        foreach (var fila in r.Filas)
            foreach (var k in fila.Keys.Where(EsColumnaDeCosto).ToList())
                fila.Remove(k);
        if (r.Totales is not null)
            foreach (var k in r.Totales.Keys.Where(EsColumnaDeCosto).ToList())
                r.Totales.Remove(k);
        r.Advertencias.RemoveAll(a => ColumnaDeCosto.IsMatch(a));
        if (!string.IsNullOrEmpty(r.Criterio))
            r.Criterio = string.Join(" ", Regex.Split(r.Criterio, @"(?<=\.)\s+").Where(o => !ColumnaDeCosto.IsMatch(o))).Trim();
    }

    // ---- Resultado: al modelo y a la pantalla --------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Máximo de caracteres de un resultado que se manda al modelo (las filas que sobran se cortan con aviso).</summary>
    public const int MaxCaracteresAlModelo = 40_000;

    public static string ParaElModelo(ToolResponse r)
    {
        var texto = JsonSerializer.Serialize(r, Json);
        if (texto.Length <= MaxCaracteresAlModelo || r.Filas.Count == 0) return texto;
        // Se recortan filas (los totales quedan completos) hasta que entre.
        var total = r.Filas.Count;
        var copia = new ToolResponse { Herramienta = r.Herramienta, Criterio = r.Criterio, Totales = r.Totales, Truncado = true };
        copia.Advertencias.AddRange(r.Advertencias);
        var n = total;
        do
        {
            n = Math.Max(1, n / 2);
            copia.Filas = r.Filas.Take(n).ToList();
            texto = JsonSerializer.Serialize(copia, Json);
        } while (texto.Length > MaxCaracteresAlModelo && n > 1);
        copia.Advertencias.Add($"Para la IA se mandaron {n} de {total} filas; el usuario ve la tabla completa en pantalla.");
        return JsonSerializer.Serialize(copia, Json);
    }

    public static ConsultasIaLlamadaDto ParaLaPantalla(DefinicionHerramienta def, string argumentosJson, ToolResponse r, int ms)
    {
        var columnas = new List<string>();
        foreach (var fila in r.Filas)
            foreach (var k in fila.Keys)
                if (!columnas.Contains(k)) columnas.Add(k);
        return new ConsultasIaLlamadaDto
        {
            Herramienta = def.Nombre,
            Titulo = def.Titulo,
            ArgumentosJson = argumentosJson,
            DuracionMs = ms,
            Criterio = r.Criterio,
            Columnas = columnas,
            Filas = r.Filas.Select(f => columnas.Select(c => f.TryGetValue(c, out var v) ? Simple(v) : null).ToList()).ToList(),
            Totales = r.Totales?.ToDictionary(kv => kv.Key, kv => Simple(kv.Value)),
            Truncado = r.Truncado,
            Advertencias = r.Advertencias.ToList()
        };
    }

    /// <summary>Valores aptos para guardar en JSON y mostrar: números, texto, null (los objetos anidados pasan a texto).</summary>
    private static object? Simple(object? v) => v switch
    {
        null => null,
        string or bool or int or long or decimal or double or float or short or byte => v,
        Dictionary<string, object?> d => string.Join(" · ", d.Select(kv => $"{kv.Key}: {Formato(kv.Value)}")),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture)
    };

    /// <summary>Formato argentino para mostrar un valor (números con punto de miles y coma decimal).</summary>
    public static string Formato(object? v) => v switch
    {
        null => "",
        decimal d => d.ToString(d == Math.Truncate(d) ? "#,##0" : "#,##0.00", Ar),
        double d => d.ToString("#,##0.##", Ar),
        int or long or short => Convert.ToInt64(v).ToString("#,##0", Ar),
        JsonElement { ValueKind: JsonValueKind.Number } e => e.TryGetInt64(out var l) ? l.ToString("#,##0", Ar) : e.GetDecimal().ToString("#,##0.00", Ar),
        JsonElement { ValueKind: JsonValueKind.String } e => e.GetString() ?? "",
        JsonElement { ValueKind: JsonValueKind.True } => "Sí",
        JsonElement { ValueKind: JsonValueKind.False } => "No",
        JsonElement { ValueKind: JsonValueKind.Null } => "",
        bool b => b ? "Sí" : "No",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
    };

    public static bool EsNumero(object? v) => v is decimal or double or int or long or short || v is JsonElement { ValueKind: JsonValueKind.Number };

    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    // ---- Fechas relativas de las frecuentes ----------------------------------------------------------------------------

    private static readonly Regex FechaIso = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant);

    private static IEnumerable<(string Marca, DateTime Fecha)> Marcas(DateTime hoy, bool esDesde)
    {
        var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);
        var inicioMesAnt = inicioMes.AddMonths(-1);
        var inicioAnio = new DateTime(hoy.Year, 1, 1);
        (string, DateTime)[] desde =
        [
            ("{inicio_mes}", inicioMes), ("{inicio_mes_anterior}", inicioMesAnt), ("{inicio_anio}", inicioAnio),
            ("{inicio_anio_anterior}", inicioAnio.AddYears(-1)), ("{hoy}", hoy), ("{ayer}", hoy.AddDays(-1))
        ];
        (string, DateTime)[] hasta =
        [
            ("{hoy}", hoy), ("{fin_mes}", inicioMes.AddMonths(1).AddDays(-1)), ("{fin_mes_anterior}", inicioMes.AddDays(-1)),
            ("{fin_anio}", new DateTime(hoy.Year, 12, 31)), ("{fin_anio_anterior}", new DateTime(hoy.Year - 1, 12, 31)), ("{ayer}", hoy.AddDays(-1))
        ];
        return esDesde ? desde : hasta;
    }

    /// <summary>
    /// Para guardar una frecuente: cada fecha AAAA-MM-DD que coincide con hoy, ayer, el principio o fin del mes o del año
    /// (actual o anterior) se reemplaza por su marca. Las demás quedan fijas.
    /// </summary>
    public static string Relativizar(string argumentosJson, DateTime hoy) => Transformar(argumentosJson, (nombre, valor) =>
    {
        if (!FechaIso.IsMatch(valor) || !DateTime.TryParseExact(valor, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
            return valor;
        var marca = Marcas(hoy.Date, EsDesde(nombre)).FirstOrDefault(m => m.Fecha == f.Date).Marca;
        return marca ?? valor;
    });

    /// <summary>Para ejecutar una frecuente: las marcas pasan a fechas de hoy.</summary>
    public static string Resolver(string argumentosJson, DateTime hoy) => Transformar(argumentosJson, (nombre, valor) =>
    {
        if (!valor.StartsWith('{')) return valor;
        var m = Marcas(hoy.Date, true).Concat(Marcas(hoy.Date, false)).FirstOrDefault(x => x.Marca == valor);
        return m.Marca is null ? valor : m.Fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    });

    private static bool EsDesde(string nombre) => nombre.Contains("desde", StringComparison.OrdinalIgnoreCase);

    private static string Transformar(string argumentosJson, Func<string, string, string> f)
    {
        JsonNode? nodo;
        try { nodo = JsonNode.Parse(string.IsNullOrWhiteSpace(argumentosJson) ? "{}" : argumentosJson); }
        catch (JsonException) { return argumentosJson; }
        if (nodo is not JsonObject obj) return argumentosJson;
        foreach (var (k, v) in obj.ToList())
            if (v is JsonValue jv && jv.TryGetValue<string>(out var s))
                obj[k] = f(k, s);
        return obj.ToJsonString();
    }
}
