using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Marca un método como acción que Alfi puede hacer (etapa 2, 2026-12-17). El método vive en una clase de acciones del módulo
/// (ej. <see cref="TicketsAccionesAlfi"/>), recibe parámetros simples (los que completa la IA, con [Description]) y llama a la
/// MISMA rutina que usa la pantalla. No hace nada al ser llamado: valida, arma la vista previa y devuelve en
/// <see cref="AccionPreparada.Hacer"/> lo que se ejecuta recién cuando el usuario toca Confirmar.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AccionAlfiAttribute(string nombre, string titulo, string ruta) : Attribute
{
    /// <summary>Nombre de la herramienta para la IA (snake_case, único).</summary>
    public string Nombre { get; } = nombre;
    /// <summary>Título corto para el usuario ("Cambiar el estado de un ticket").</summary>
    public string Titulo { get; } = titulo;
    /// <summary>Pantalla que da permiso: la acción se ofrece solo a quien la ve en su menú. Vacía: es personal, la tiene cualquiera.</summary>
    public string Ruta { get; } = ruta;
    /// <summary>Se hace en el momento, sin el paso de «Confirmar» (2026-12-17: crear un recordatorio tiene que ser rápido).
    /// Solo para acciones personales y sin riesgo; queda igual en la charla como hecha.</summary>
    public bool SinConfirmar { get; set; }
}

/// <summary>Lo que va a hacer una acción: el resumen y los datos que ve el usuario antes de confirmar, y la ejecución.</summary>
public sealed class AccionPreparada
{
    public required string Resumen { get; init; }
    /// <summary>Filas "Dato / Valor" de la vista previa (ej. "Estado" → "En proceso → Cerrado").</summary>
    public List<(string Dato, string Valor)> Datos { get; init; } = [];
    public List<string> Avisos { get; init; } = [];
    /// <summary>Hace la acción y devuelve el texto de resultado ("Listo: ..."). Solo se llama al confirmar.</summary>
    public required Func<CancellationToken, Task<string>> Hacer { get; init; }
    /// <summary>La acción contraria, para el botón «Deshacer» (2026-12-30): nombre de otra acción y sus argumentos. Se pide después
    /// de <see cref="Hacer"/> (ahí ya se conoce, por ejemplo, el número del recordatorio creado). Null: no se puede deshacer.</summary>
    public Func<(string Accion, object Argumentos)?>? Reversa { get; init; }
}

/// <summary>Una acción leída de su atributo y de la firma del método.</summary>
public sealed record DefinicionAccion(string Nombre, string Titulo, string Descripcion, string Ruta, Type Tipo, MethodInfo Metodo,
    IReadOnlyList<(string Nombre, Type Tipo, string? Descripcion, bool Requerido)> Parametros, bool SinConfirmar = false)
{
    public JsonObject ParaOpenAi()
    {
        var props = new JsonObject();
        foreach (var p in Parametros)
        {
            var prop = new JsonObject { ["type"] = AlfiAcciones.TipoJson(p.Tipo) };
            if (!string.IsNullOrWhiteSpace(p.Descripcion)) prop["description"] = p.Descripcion;
            props[p.Nombre] = prop;
        }
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = Nombre,
                ["description"] = Descripcion + (SinConfirmar
                                      ? " Se hace en el momento, sin confirmar. "
                                      : " NO lo hace: queda preparado y se hace cuando el usuario toca 'Confirmar'. ") +
                                  "Llamarla SOLO si el último mensaje del usuario pide hacer exactamente esto; nunca para mostrar o listar.",
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = props,
                    ["required"] = new JsonArray(Parametros.Where(p => p.Requerido).Select(p => (JsonNode)JsonValue.Create(p.Nombre)!).ToArray())
                }
            }
        };
    }
}

/// <summary>
/// Mecanismo único de acciones de Alfi: lee las acciones marcadas con <see cref="AccionAlfiAttribute"/>, se las ofrece a la IA
/// según las pantallas del usuario, prepara la vista previa (tarea pendiente) y la ejecuta al confirmar, volviendo a validar
/// con los datos de ese momento. Para sumar un módulo: una clase con métodos [AccionAlfi] y agregarla a <see cref="Modulos"/>.
/// </summary>
public sealed class AlfiAcciones(IServiceProvider servicios)
{
    /// <summary>Clases de acciones habilitadas (se registran en el contenedor desde Program.cs).</summary>
    public static readonly IReadOnlyList<Type> Modulos = [typeof(TicketsAccionesAlfi), typeof(RecordatoriosAccionesAlfi), typeof(PlantillasAccionesAlfi),
        typeof(CobranzaAccionesAlfi)];

    public static readonly IReadOnlyList<DefinicionAccion> Definiciones = Leer(Modulos);

    private static readonly Dictionary<string, DefinicionAccion> PorNombre = Definiciones.ToDictionary(d => d.Nombre, StringComparer.Ordinal);

    public static DefinicionAccion? Buscar(string? nombre) => nombre is not null && PorNombre.TryGetValue(nombre, out var d) ? d : null;

    public static bool EsAccion(string? nombre) => Buscar(nombre) is not null;

    /// <summary>Las acciones que puede pedir este usuario (las de las pantallas que ve).</summary>
    public static IEnumerable<JsonObject> ParaOpenAi(ConsultasIaAccesos accesos) =>
        Definiciones.Where(d => accesos.PuedeRuta(d.Ruta)).Select(d => d.ParaOpenAi());

    internal static IReadOnlyList<DefinicionAccion> Leer(IEnumerable<Type> tipos) =>
        tipos.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Select(m => (Metodo: m, Attr: m.GetCustomAttribute<AccionAlfiAttribute>()))
                .Where(x => x.Attr is not null)
                .Select(x => new DefinicionAccion(x.Attr!.Nombre, x.Attr.Titulo,
                    x.Metodo.GetCustomAttribute<DescriptionAttribute>()?.Description ?? x.Attr.Titulo, x.Attr.Ruta, t, x.Metodo,
                    x.Metodo.GetParameters().Where(p => p.ParameterType != typeof(CancellationToken))
                        .Select(p => (p.Name!, p.ParameterType, p.GetCustomAttribute<DescriptionAttribute>()?.Description, !p.HasDefaultValue))
                        .ToList(), x.Attr.SinConfirmar)))
            .OrderBy(d => d.Nombre, StringComparer.Ordinal)
            .ToList();

    internal static string TipoJson(Type t)
    {
        var b = Nullable.GetUnderlyingType(t) ?? t;
        if (b == typeof(int) || b == typeof(long)) return "integer";
        if (b == typeof(decimal) || b == typeof(double)) return "number";
        if (b == typeof(bool)) return "boolean";
        return "string";
    }

    /// <summary>Llama al método de la acción con los argumentos de la IA. No ejecuta nada: devuelve la acción preparada.</summary>
    internal async Task<AccionPreparada> ArmarAsync(DefinicionAccion def, JsonElement args, CancellationToken ct)
    {
        var parametros = def.Metodo.GetParameters();
        var valores = new object?[parametros.Length];
        for (var i = 0; i < parametros.Length; i++)
        {
            var p = parametros[i];
            if (p.ParameterType == typeof(CancellationToken)) { valores[i] = ct; continue; }
            var tiene = args.ValueKind == JsonValueKind.Object && args.TryGetProperty(p.Name!, out var v) && v.ValueKind != JsonValueKind.Null;
            if (!tiene)
            {
                if (!p.HasDefaultValue) throw new InvalidOperationException($"Falta el dato '{p.Name}'.");
                valores[i] = p.DefaultValue;
                continue;
            }
            valores[i] = Convertir(args.GetProperty(p.Name!), p.ParameterType)
                ?? throw new InvalidOperationException($"El dato '{p.Name}' no tiene un valor válido.");
        }
        var instancia = servicios.GetRequiredService(def.Tipo);
        try
        {
            return await (Task<AccionPreparada>)def.Metodo.Invoke(instancia, valores)!;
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
        var texto = v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : v.GetRawText();
        if (b == typeof(string)) return texto;
        if (string.IsNullOrEmpty(texto)) return null;
        if (b == typeof(int)) return int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
        if (b == typeof(long)) return long.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : null;
        if (b == typeof(decimal)) return decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
        if (b == typeof(bool)) return bool.TryParse(texto, out var s) ? s : texto is "1" or "si" or "sí" ? true : texto is "0" or "no" ? false : null;
        return null;
    }

    /// <summary>Prepara la acción que pidió la IA: queda como tarea pendiente con su vista previa. No graba nada.</summary>
    public async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string nombre, string argumentosJson, ConsultasIaAccesos accesos,
        bool haceTareas, CancellationToken ct)
    {
        var def = Buscar(nombre) ?? throw new InvalidOperationException($"La acción '{nombre}' no existe.");
        var llamada = new ConsultasIaLlamadaDto { Herramienta = def.Nombre, Titulo = def.Titulo, ArgumentosJson = argumentosJson };
        var sw = Stopwatch.StartNew();
        try
        {
            if (!haceTareas)
                throw new InvalidOperationException("Tu usuario no tiene permiso para que el Asistente IA haga tareas (lo habilita quien administra el sistema en Asistente IA > Configuración).");
            if (!accesos.PuedeRuta(def.Ruta))
                throw new InvalidOperationException("Tu usuario no tiene acceso a la pantalla donde se hace eso, así que el asistente tampoco puede hacerlo.");
            var args = Parsear(argumentosJson);
            var a = await ArmarAsync(def, args, ct);
            llamada.Columnas = ["Dato", "Valor"];
            llamada.Filas = a.Datos.Select(x => new List<object?> { x.Dato, x.Valor }).ToList();
            llamada.Advertencias.AddRange(a.Avisos);
            llamada.Criterio = a.Resumen;
            llamada.Tarea = new ConsultasIaTareaDto
            {
                Tipo = ConsultasIaTareaDto.TipoAccion, Resumen = a.Resumen, Accion = def.Nombre, ArgumentosAccion = args.GetRawText()
            };
            if (def.SinConfirmar)
            {
                // Se hace ya; en la charla queda como tarea hecha, igual que una confirmada.
                var hecho = await a.Hacer(ct);
                llamada.Tarea.Estado = ConsultasIaTareaDto.Hecha;
                llamada.Tarea.Resultado = hecho;
                llamada.Tarea.FechaHecha = DateTime.Now;
                llamada.Tarea.Deshacer = Contraria(a);
                return (JsonSerializer.Serialize(new
                {
                    resultado = "hecho",
                    hecho = true,
                    resumen = a.Resumen,
                    detalle = hecho,
                    indicacion = "Ya quedó hecho (no necesita confirmación). Decíselo en una frase corta."
                }), llamada);
            }
            return (JsonSerializer.Serialize(new
            {
                resultado = "preparado",
                hecho = false,
                resumen = a.Resumen,
                datos = a.Datos.Select(x => new { dato = x.Dato, valor = x.Valor }),
                avisos = a.Avisos,
                indicacion = "No se hizo nada todavía. El usuario tiene que revisar y tocar 'Confirmar'. No digas que ya está hecho."
            }), llamada);
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            llamada.Error = ex is AppUserFacingException u ? u.UserMessage : ex.Message;
            llamada.Tarea = null;
            return (JsonSerializer.Serialize(new { resultado = "error", indicacion = llamada.Error }), llamada);
        }
        finally { llamada.DuracionMs = (int)sw.ElapsedMilliseconds; }
    }

    /// <summary>
    /// Hace la acción confirmada: vuelve a controlar el permiso de la pantalla, la arma de nuevo con los datos de ahora (si algo
    /// cambió y ya no corresponde, falla con el motivo) y la ejecuta con la rutina de la pantalla.
    /// </summary>
    public async Task<string> EjecutarAsync(ConsultasIaTareaDto tarea, ConsultasIaAccesos accesos, CancellationToken ct)
    {
        var def = Buscar(tarea.Accion) ?? throw new InvalidOperationException("Esa acción ya no existe.");
        if (!accesos.PuedeRuta(def.Ruta))
            throw new InvalidOperationException("Tu usuario no tiene acceso a la pantalla donde se hace eso.");
        var a = await ArmarAsync(def, Parsear(tarea.ArgumentosAccion), ct);
        var hecho = await a.Hacer(ct);
        tarea.Deshacer = Contraria(a);
        return hecho;
    }

    private static ConsultasIaDeshacerDto? Contraria(AccionPreparada a) => a.Reversa?.Invoke() is { } r
        ? new ConsultasIaDeshacerDto { Accion = r.Accion, ArgumentosAccion = JsonSerializer.Serialize(r.Argumentos) } : null;

    /// <summary>Vuelve atrás una acción hecha con la acción contraria: pasa por los mismos controles que cualquier otra.</summary>
    public Task<string> DeshacerAsync(ConsultasIaTareaDto tarea, ConsultasIaAccesos accesos, CancellationToken ct) =>
        tarea.Deshacer is { Accion: { Length: > 0 } accion } d
            ? EjecutarAsync(new ConsultasIaTareaDto { Tipo = ConsultasIaTareaDto.TipoAccion, Accion = accion, ArgumentosAccion = d.ArgumentosAccion }, accesos, ct)
            : throw new InvalidOperationException("Esta tarea no se puede deshacer.");

    private static JsonElement Parsear(string? json)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json).RootElement.Clone(); }
        catch (JsonException) { return JsonDocument.Parse("{}").RootElement.Clone(); }
    }

    internal const string ReglasPrompt =
        "- Acciones (cambiar estado, asignar, agregar notas, crear, cancelar, etc.): usalas SOLO cuando el usuario te pide explícitamente HACER " +
        "eso. Nunca prepares una acción por iniciativa propia: si pide ver o listar algo, solo mostralo (podés ofrecer, con una pregunta, " +
        "hacer algo más). " +
        "Salvo las que dicen 'Se hace en el momento', la herramienta NO lo hace: deja la acción preparada y el usuario la ve y toca 'Confirmar'. " +
        "Decile qué va a pasar y que lo confirme; nunca digas que ya está hecho. Si te falta un dato indispensable (por ejemplo, de qué ticket se trata), buscalo con las consultas o preguntalo. " +
        "Para varias cosas iguales (ej. cerrar 3 tickets), prepará una acción por cada una. Prepará SOLO lo que pide el último mensaje: " +
        "lo de mensajes anteriores ya está hecho, descartado o esperando su confirmación (lo dice el estado al final de cada respuesta).\n" +
        "- Recordatorios: si el usuario dice 'recordame...', 'avisame...' o 'no me dejes olvidar...', usá crear_recordatorio con la fecha y hora " +
        "calculadas desde ahora (si no dice la hora, preguntala); se crea en el momento, sin confirmar. Vos le RECORDÁS a él: no mandás el mensaje ni hacés la tarea; si pide que le " +
        "escribas a alguien a esa hora, aclaráselo con amabilidad. Para ver o cancelar los suyos usá la lista de recordatorios pendientes.\n" +
        PlantillasAccionesAlfi.ReglasPrompt;
}
