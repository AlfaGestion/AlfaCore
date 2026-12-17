using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>Un parametro de herramienta, leido de la firma del metodo y de su [Description].</summary>
public sealed record ParametroHerramienta(string Nombre, Type Tipo, string? Descripcion, bool Requerido);

/// <summary>Una herramienta [McpServerTool] lista para ofrecerse a otro cliente de IA (OpenAI con function calling).</summary>
public sealed record DefinicionHerramienta(
    string Nombre, string Titulo, string Descripcion, Type Tipo, MethodInfo Metodo, IReadOnlyList<ParametroHerramienta> Parametros)
{
    /// <summary>JSON Schema de los parametros (formato "parameters" de las funciones de OpenAI).</summary>
    public JsonObject Esquema()
    {
        var props = new JsonObject();
        foreach (var p in Parametros)
        {
            var prop = new JsonObject { ["type"] = CatalogoHerramientas.TipoJson(p.Tipo) };
            if (!string.IsNullOrWhiteSpace(p.Descripcion)) prop["description"] = p.Descripcion;
            props[p.Nombre] = prop;
        }
        var req = new JsonArray();
        foreach (var p in Parametros.Where(p => p.Requerido)) req.Add(p.Nombre);
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = req, ["additionalProperties"] = false };
    }
}

/// <summary>
/// Las mismas herramientas del servidor MCP, para usarlas desde AlfaCore sin pasar por el protocolo MCP: se leen las
/// definiciones de los atributos ([McpServerTool], [Description]) y se invocan los metodos con los argumentos que manda el
/// modelo. Asi la definicion de cada herramienta (texto, parametros, SQL) vive en un solo lugar.
/// </summary>
public static class CatalogoHerramientas
{
    /// <summary>Herramientas de negocio (ventas, compras, fichas, stock, deudas y cheques). NO incluye soporte ni SQL libre.</summary>
    public static readonly IReadOnlyList<Type> TiposNegocio = [typeof(NegocioTools), typeof(FichaTools), typeof(ComprasTools), typeof(ChequesTools), typeof(StockTools), typeof(RemitosTools), typeof(CobranzasPagosTools)];

    /// <summary>
    /// Todo lo que puede consultar el Asistente IA de AlfaCore (Alfi): negocio, contabilidad, soporte y la consulta libre sobre el
    /// esquema dir. Qué usa cada pregunta lo decide AlfaCore según las pantallas que ve el usuario (ConsultasIaAccesos).
    /// </summary>
    public static readonly IReadOnlyList<Type> TiposAsistente = [.. TiposNegocio, typeof(ContabilidadTools), typeof(SoporteTools), typeof(SqlTools)];

    public static IReadOnlyList<DefinicionHerramienta> Leer(IEnumerable<Type> tipos) =>
        tipos.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Select(m => (Metodo: m, Attr: m.GetCustomAttribute<McpServerToolAttribute>()))
                .Where(x => x.Attr?.Name is not null)
                .Select(x => new DefinicionHerramienta(
                    x.Attr!.Name!,
                    x.Attr.Title ?? x.Attr.Name!,
                    x.Metodo.GetCustomAttribute<DescriptionAttribute>()?.Description ?? "",
                    t,
                    x.Metodo,
                    x.Metodo.GetParameters()
                        .Where(p => p.ParameterType != typeof(CancellationToken))
                        .Select(p => new ParametroHerramienta(p.Name!, p.ParameterType, p.GetCustomAttribute<DescriptionAttribute>()?.Description, !p.HasDefaultValue))
                        .ToList())))
            .OrderBy(d => d.Nombre, StringComparer.Ordinal)
            .ToList();

    internal static string TipoJson(Type t)
    {
        var b = Nullable.GetUnderlyingType(t) ?? t;
        if (b == typeof(int) || b == typeof(long) || b == typeof(short)) return "integer";
        if (b == typeof(decimal) || b == typeof(double) || b == typeof(float)) return "number";
        if (b == typeof(bool)) return "boolean";
        return "string";
    }

    /// <summary>
    /// Invoca la herramienta sobre <paramref name="instancia"/> con los argumentos JSON del modelo. Los argumentos que no son
    /// parametros se ignoran; un valor que no se puede convertir al tipo se pasa como null (la herramienta valida y explica).
    /// Los errores para el usuario llegan como <see cref="ModelContextProtocol.McpException"/>, igual que en el MCP.
    /// </summary>
    public static async Task<ToolResponse> InvocarAsync(DefinicionHerramienta def, object instancia, JsonElement argumentos, CancellationToken ct)
    {
        var parametros = def.Metodo.GetParameters();
        var valores = new object?[parametros.Length];
        for (var i = 0; i < parametros.Length; i++)
        {
            var p = parametros[i];
            if (p.ParameterType == typeof(CancellationToken)) { valores[i] = ct; continue; }
            if (argumentos.ValueKind == JsonValueKind.Object && argumentos.TryGetProperty(p.Name!, out var v) && v.ValueKind != JsonValueKind.Null)
                valores[i] = Convertir(v, p.ParameterType);
            else
                valores[i] = p.HasDefaultValue ? p.DefaultValue : null;
        }
        try
        {
            return await (Task<ToolResponse>)def.Metodo.Invoke(instancia, valores)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    internal static object? Convertir(JsonElement v, Type tipo)
    {
        var b = Nullable.GetUnderlyingType(tipo) ?? tipo;
        var texto = v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
        if (b == typeof(string)) return texto;
        if (b == typeof(int))
            return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n
                : int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n
                : decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d == Math.Truncate(d) && d is >= int.MinValue and <= int.MaxValue ? (int)d
                : null;
        if (b == typeof(bool))
            return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : bool.TryParse(texto, out var x) ? x : null;
        if (b == typeof(decimal))
            return decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var d2) ? d2 : null;
        return null;
    }
}
