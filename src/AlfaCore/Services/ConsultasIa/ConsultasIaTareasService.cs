using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlfaCore.Common;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Tareas del Asistente IA (2026-12-09): cambiar precios por lote y dar de alta artículos. La IA solo las prepara: se arma
/// la vista previa con los datos reales de la base y la tarea queda pendiente en la respuesta. Se ejecuta recién cuando el
/// usuario toca Confirmar, con las mismas rutinas que la pantalla de Artículos (acción por lote, alta del editor), así que
/// respeta el borrador de precios, la cascada de fórmulas, las políticas y los triggers de la base.
/// También ofrece un resumen del maestro de artículos (cuántos hay, por rubro, sin precio o sin costo), que es solo lectura.
/// </summary>
public interface IConsultasIaTareasService
{
    /// <summary>El usuario ve Archivos > Maestros > Artículos en su menú (permiso + módulo).</summary>
    Task<bool> DisponibleAsync(CancellationToken ct = default);
    Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string herramienta, string argumentosJson, bool veCostos, CancellationToken ct = default);
    /// <summary>Alta de artículos con las filas de una planilla adjunta: la IA dice qué columna es cada dato y acá se usan todas las filas.</summary>
    Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAltaDesdePlanillaAsync(ConsultasIaPlanilla planilla, string argumentosJson, bool veCostos, CancellationToken ct = default)
        => throw new NotSupportedException();
    /// <summary>Precios y costos de los artículos que ya existen, con las filas de una planilla adjunta.</summary>
    Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararPreciosDesdePlanillaAsync(ConsultasIaPlanilla planilla, string argumentosJson, bool veCostos, CancellationToken ct = default)
        => throw new NotSupportedException();
    /// <summary>Hace la tarea ya confirmada. Devuelve el resultado para el usuario.</summary>
    Task<string> EjecutarAsync(ConsultasIaTareaDto tarea, CancellationToken ct = default);
}

public sealed partial class ConsultasIaTareasService(IMenuService menu, IArticulosService articulos, ISessionService? sesion = null,
    ConsultasIaClientesTareas? clientes = null, ConsultasIaCrmTareas? crm = null) : IConsultasIaTareasService
{
    public const string ResumenArticulos = "resumen_articulos";
    public const string CambioPrecios = "preparar_cambio_precios";
    public const string AltaArticulos = "preparar_alta_articulos";
    public const string AltaArticulosPlanilla = "preparar_alta_articulos_planilla";
    public const string RutaArticulos = "/articulos";
    public const string RutaBorradorPrecios = "/articulos/borrador-precios";
    internal const int MaxAltas = 100;
    private const int PaginaBusqueda = 200;
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    public static bool EsHerramienta(string? nombre) => nombre is ResumenArticulos || EsTarea(nombre);
    public static bool EsTarea(string? nombre) => nombre is CambioPrecios or AltaArticulos or AltaArticulosPlanilla or PreciosArticulos or PreciosPlanilla;
    /// <summary>Herramientas que trabajan sobre la planilla adjunta.</summary>
    public static bool UsaPlanilla(string? nombre) => nombre is AltaArticulosPlanilla or PreciosPlanilla;

    public async Task<bool> DisponibleAsync(CancellationToken ct = default) => await menu.GetNodeByRouteAsync(RutaArticulos, ct) is not null;

    // ---- definiciones para OpenAI -----------------------------------------------------------------------------------

    internal static JsonArray Definiciones(bool conTareas, bool conPlanilla = false)
    {
        var arr = new JsonArray { DefinicionResumen() };
        if (conTareas)
        {
            arr.Add(DefinicionPrecios());
            arr.Add(DefinicionPreciosArticulos());
            arr.Add(DefinicionAlta());
            if (conPlanilla)
            {
                arr.Add(DefinicionAltaPlanilla());
                arr.Add(DefinicionPreciosPlanilla());
            }
        }
        return arr;
    }

    private static JsonObject DefinicionAltaPlanilla() => Funcion(AltaArticulosPlanilla,
        "Prepara el alta de artículos con TODAS las filas de la planilla que adjuntó el usuario. NO graba: arma la vista previa y el usuario confirma. " +
        "Indicá el título exacto de la columna que tiene cada dato (como aparece en 'Columnas'), o vacío si la planilla no lo trae. " +
        "Usar cuando el usuario adjuntó una planilla y pide cargar, importar o dar de alta los artículos o productos que tiene.",
        new JsonObject
        {
            ["columna_codigo"] = Texto("Columna con el código del artículo, o vacío para que el sistema proponga los códigos."),
            ["columna_descripcion"] = Texto("Columna con la descripción o nombre del producto (obligatoria)."),
            ["columna_codigo_barra"] = Texto("Columna con el código de barras (EAN), o vacío."),
            ["columna_rubro"] = Texto("Columna con el rubro, categoría o familia, o vacío."),
            ["columna_unidad"] = Texto("Columna con la unidad de medida, o vacío."),
            ["columna_costo"] = Texto("Columna con el costo, o vacío."),
            ["columna_precio"] = Texto("Columna con el precio de venta, o vacío."),
            ["rubro_para_todos"] = Texto("Rubro para todos los artículos si el usuario lo dijo y la planilla no tiene columna de rubro; si no, vacío.")
        }, "columna_codigo", "columna_descripcion", "columna_codigo_barra", "columna_rubro", "columna_unidad", "columna_costo", "columna_precio", "rubro_para_todos");

    private static JsonObject Funcion(string nombre, string descripcion, JsonObject propiedades, params string[] requeridos) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = nombre,
            ["description"] = descripcion,
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = propiedades,
                ["required"] = new JsonArray(requeridos.Select(r => (JsonNode)r).ToArray()),
                ["additionalProperties"] = false
            }
        }
    };

    private static JsonObject Texto(string descripcion) => new() { ["type"] = "string", ["description"] = descripcion };
    private static JsonObject Numero(string descripcion) => new() { ["type"] = "number", ["description"] = descripcion };

    private static JsonObject DefinicionResumen() => Funcion(ResumenArticulos,
        "Resumen del maestro de artículos: cuántos artículos activos hay, cuántos por rubro, cuántos sin precio de venta y sin costo. " +
        "Usar para '¿cuántos artículos tengo?', '¿cuántos hay en tal rubro?', '¿qué artículos no tienen precio?'.",
        new JsonObject { ["rubro"] = Texto("Rubro a filtrar (nombre o código), o vacío para todos.") }, "rubro");

    private static JsonObject DefinicionPrecios() => Funcion(CambioPrecios,
        "Prepara un cambio de precios por lote (aumento o baja por porcentaje, o recálculo desde la utilidad) sobre los artículos que cumplen el filtro. " +
        "NO cambia nada: muestra cómo quedan los precios y el usuario lo confirma con el botón 'Confirmar'. " +
        "Usar cuando el usuario pide aumentar, subir, bajar, actualizar o remarcar precios o costos.",
        new JsonObject
        {
            ["rubro"] = Texto("Rubro (nombre o código) o vacío."),
            ["marca"] = Texto("Marca (nombre o código) o vacío."),
            ["texto"] = Texto("Palabras de la descripción o código de los artículos, o vacío. Ej.: 'leche', 'galletitas'. Si el usuario nombra un rubro o una marca ('las bebidas', 'los sandwiches'), va en rubro o marca, no acá."),
            ["codigos"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Códigos de artículo puntuales, o vacío." },
            ["accion"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("aumento", "utilidad"),
                ["description"] = "'aumento' = subir (o bajar con porcentaje negativo) un porcentaje; 'utilidad' = fijar el % de utilidad y recalcular el precio desde el costo." },
            ["porcentaje"] = Numero("Aumento: el porcentaje (negativo para bajar). Utilidad: 0."),
            ["aplicar_a"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("precios", "costo", "costo_y_precios"),
                ["description"] = "Aumento: a qué se aplica. Si el usuario dice 'precios' es 'precios'; si dice 'costos' es 'costo'. Si no queda claro, preguntá." },
            ["utilidad"] = Numero("Utilidad: el % de utilidad sobre el costo. Aumento: 0."),
            ["redondeo"] = new JsonObject { ["type"] = "number", ["enum"] = new JsonArray(0, 1, 10, 100),
                ["description"] = "Redondear los precios a múltiplos de 1, 10 o 100; 0 = sin redondeo (2 decimales)." }
        }, "rubro", "marca", "texto", "codigos", "accion", "porcentaje", "aplicar_a", "utilidad", "redondeo");

    private static JsonObject DefinicionAlta() => Funcion(AltaArticulos,
        $"Prepara el alta de artículos nuevos (hasta {MaxAltas}). NO los graba: muestra la lista con el código que va a tener cada uno y el usuario " +
        "la confirma con el botón 'Confirmar'. Usar cuando el usuario pide cargar, crear o dar de alta artículos o productos.",
        new JsonObject
        {
            ["articulos"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["codigo"] = Texto("Código que pidió el usuario, o vacío para proponer uno."),
                        ["descripcion"] = Texto("Descripción del artículo, en mayúsculas, como se vende (ej.: 'ACEITE GIRASOL 900 ML')."),
                        ["codigo_barra"] = Texto("Código de barras si lo dio, o vacío."),
                        ["rubro"] = Texto("Rubro (nombre o código). Usá uno existente si corresponde; vacío si no se sabe."),
                        ["unidad"] = Texto("Unidad de medida (UNIDAD, KG, LITROS...), o vacío."),
                        ["costo"] = Numero("Costo, o 0 si no lo dio."),
                        ["precio"] = Numero("Precio de venta, o 0 si no lo dio."),
                        ["utilidad"] = Numero("% de utilidad si lo dio en lugar del precio, o 0.")
                    },
                    ["required"] = new JsonArray("codigo", "descripcion", "codigo_barra", "rubro", "unidad", "costo", "precio", "utilidad"),
                    ["additionalProperties"] = false
                }
            }
        }, "articulos");

    internal const string ReglasPrompt =
        "- Podés hacer tareas sobre los artículos: cambiar precios por lote (preparar_cambio_precios) y dar de alta artículos (preparar_alta_articulos). " +
        "Vos NO cambiás nada: las herramientas arman la vista previa y la tarea queda en pantalla con el botón 'Confirmar'; se hace recién cuando el usuario lo toca. " +
        "Nunca digas que ya se hizo: decile que revise la vista previa y confirme. " +
        "Antes de preparar un cambio de precios tienen que estar claros los artículos (rubro, marca, texto o códigos), el porcentaje y si va a los precios, " +
        "al costo o a ambos; si falta algo, preguntá. Si la herramienta encuentra varios rubros o marcas parecidos, mostrale las opciones y preguntá cuál. " +
        "Para dar de alta, si el usuario no dio rubro, unidad o precio, armá igual la propuesta con lo que tengas y avisale qué quedó sin completar. " +
        "Si el usuario adjuntó una planilla y pide cargar sus artículos, usá preparar_alta_articulos_planilla indicando qué columna es cada dato (no copies las filas a mano). " +
        "Si no queda claro qué columna es la descripción, preguntá. Los artículos que ya existen no se tocan: se listan aparte. " +
        "Al terminar resumí qué va a pasar (cuántos artículos, de cuánto a cuánto), contale las advertencias (por ejemplo, si algún precio baja) y recordale que tiene que confirmar.\n" +
        ReglasPromptValores;

    internal const string ReglasPromptSinPermiso =
        "- Vos no podés cambiar precios ni dar de alta artículos para este usuario. Si lo pide, explicale que su usuario no tiene el permiso " +
        "'Hace tareas' del Asistente IA (lo da quien administra el sistema en Asistente IA > Configuración) o que no tiene acceso a Artículos.";

    // ---- preparar ---------------------------------------------------------------------------------------------------

    public async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string herramienta, string argumentosJson, bool veCostos, CancellationToken ct = default)
    {
        var llamada = new ConsultasIaLlamadaDto { Herramienta = herramienta, ArgumentosJson = argumentosJson };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var args = Args.Leer(argumentosJson);
            return herramienta switch
            {
                ResumenArticulos => await ResumenAsync(llamada, args, ct),
                CambioPrecios => await PrepararPreciosAsync(llamada, args, veCostos, ct),
                AltaArticulos => await PrepararAltaAsync(llamada, args, veCostos, ct),
                PreciosArticulos => await PrepararPreciosArticulosAsync(llamada, args, veCostos, ct),
                _ => throw new InvalidOperationException($"La herramienta '{herramienta}' no existe.")
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            llamada.Error = ex.Message;
            llamada.Tarea = null;
            return (Json(new { resultado = "error", indicacion = ex.Message }), llamada);
        }
        finally { llamada.DuracionMs = (int)sw.ElapsedMilliseconds; }
    }

    // ---- resumen (solo lectura) --------------------------------------------------------------------------------------

    private async Task<(string, ConsultasIaLlamadaDto)> ResumenAsync(ConsultasIaLlamadaDto llamada, Args args, CancellationToken ct)
    {
        llamada.Titulo = "Resumen de artículos";
        var lookups = await articulos.GetLookupDataAsync(ct);
        var rubro = args.Texto("rubro").Length == 0 ? null : ResolverUno(lookups.Rubros, args.Texto("rubro"), "rubro");
        var todos = await BuscarTodosAsync(new ArticuloFilters { RubroCodigo = rubro?.Codigo ?? string.Empty }, int.MaxValue, ct);
        var grupos = todos.GroupBy(a => string.IsNullOrWhiteSpace(a.RubroDescripcion) ? "(sin rubro)" : a.RubroDescripcion.Trim())
            .Select(g => new { Rubro = g.Key, Cantidad = g.Count(), SinPrecio = g.Count(a => a.PrecioParaMostrar.Importe <= 0), SinCosto = g.Count(a => a.Costo <= 0) })
            .OrderByDescending(g => g.Cantidad).ThenBy(g => g.Rubro).ToList();
        llamada.Columnas = ["Rubro", "Artículos", "Sin precio", "Sin costo"];
        llamada.Filas = grupos.Select(g => new List<object?> { g.Rubro, g.Cantidad, g.SinPrecio, g.SinCosto }).ToList();
        llamada.Totales = new Dictionary<string, object?> { ["Artículos"] = todos.Count, ["Sin precio"] = grupos.Sum(g => g.SinPrecio), ["Sin costo"] = grupos.Sum(g => g.SinCosto) };
        llamada.Criterio = "Artículos activos (no suspendidos)" + (rubro is null ? "." : $" del rubro {rubro.Descripcion.Trim()}.");
        return (Json(new
        {
            resultado = "ok",
            articulos_activos = todos.Count,
            rubro = rubro?.Descripcion.Trim(),
            sin_precio = grupos.Sum(g => g.SinPrecio),
            sin_costo = grupos.Sum(g => g.SinCosto),
            por_rubro = grupos.Take(40)
        }), llamada);
    }

    // ---- cambio de precios -------------------------------------------------------------------------------------------

    private async Task<(string, ConsultasIaLlamadaDto)> PrepararPreciosAsync(ConsultasIaLlamadaDto llamada, Args args, bool veCostos, CancellationToken ct)
    {
        llamada.Titulo = "Cambio de precios preparado";
        var lookups = await articulos.GetLookupDataAsync(ct);
        var accion = args.Texto("accion").ToLowerInvariant() == "utilidad" ? ArticuloLoteAcciones.Utilidad : ArticuloLoteAcciones.Aumento;
        var porcentaje = Math.Round(args.Numero("porcentaje"), 2);
        var utilidad = Math.Round(args.Numero("utilidad"), 2);
        var redondeo = args.Numero("redondeo");
        if (redondeo != 0 && !ArticulosService.PasosRedondeoLote.Contains(redondeo)) redondeo = 0;
        var aplicarA = args.Texto("aplicar_a").ToLowerInvariant() switch
        {
            "costo" => ArticuloLoteAumentoDestino.Costo,
            "costo_y_precios" => ArticuloLoteAumentoDestino.CostoYPrecios,
            _ => ArticuloLoteAumentoDestino.Precios
        };

        if (accion == ArticuloLoteAcciones.Aumento)
        {
            if (lookups.ModoRetail)
                throw new InvalidOperationException("Esta base trabaja en modo Retail: los precios de venta salen de las listas de precios y no se aumentan por porcentaje desde Artículos. Se hace en Listas de precios.");
            if (porcentaje == 0) throw new InvalidOperationException("Falta el porcentaje del cambio: preguntale al usuario cuánto.");
            if (porcentaje <= -100 || porcentaje > 1000) throw new InvalidOperationException("El porcentaje tiene que estar entre -99,99 y 1000.");
            if (aplicarA != ArticuloLoteAumentoDestino.Precios && !veCostos)
                throw new InvalidOperationException("El usuario no tiene permiso para ver costos: solo se pueden cambiar los precios de venta.");
        }
        else if (utilidad < 0 || utilidad > 10000)
            throw new InvalidOperationException("La utilidad tiene que estar entre 0 y 10000 %.");
        else if (!veCostos)
            throw new InvalidOperationException("El usuario no tiene permiso para ver costos: no se puede recalcular el precio desde la utilidad.");

        var filtro = new ArticuloFilters();
        var descripcionFiltro = new List<string>();
        if (args.Texto("rubro") is { Length: > 0 } r)
        {
            var rubro = ResolverUno(lookups.Rubros, r, "rubro");
            filtro.RubroCodigo = rubro.Codigo;
            descripcionFiltro.Add($"del rubro {rubro.Descripcion.Trim()}");
        }
        if (args.Texto("marca") is { Length: > 0 } mtxt)
        {
            var marca = ResolverUno(lookups.Marcas, mtxt, "marca");
            filtro.MarcaCodigo = marca.Codigo;
            descripcionFiltro.Add($"de la marca {marca.Descripcion.Trim()}");
        }
        var texto = args.Texto("texto");
        var codigos = args.Lista("codigos").Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (filtro.RubroCodigo.Length == 0 && filtro.MarcaCodigo.Length == 0 && texto.Length == 0 && codigos.Count == 0)
            throw new InvalidOperationException("Falta decir a qué artículos: un rubro, una marca, palabras de la descripción o códigos. Preguntale al usuario (no se cambian todos los artículos de una vez).");

        List<ArticuloGridItemDto> encontrados;
        if (codigos.Count > 0)
        {
            encontrados = [];
            var faltan = new List<string>();
            foreach (var c in codigos.Take(ArticulosService.MaxArticulosLote))
            {
                var porCodigo = await BuscarTodosAsync(new ArticuloFilters { Texto = c, RubroCodigo = filtro.RubroCodigo, MarcaCodigo = filtro.MarcaCodigo }, 50, ct);
                var exacto = porCodigo.FirstOrDefault(a => string.Equals(a.Codigo.Trim(), c, StringComparison.OrdinalIgnoreCase));
                if (exacto is null) faltan.Add(c); else encontrados.Add(exacto);
            }
            if (faltan.Count > 0) llamada.Advertencias.Add($"No se encontraron (o están suspendidos): {string.Join(", ", faltan)}.");
            descripcionFiltro.Add(codigos.Count == 1 ? $"código {codigos[0]}" : $"{codigos.Count} códigos indicados");
        }
        else
        {
            filtro.Texto = texto;
            encontrados = await BuscarTodosAsync(filtro, ArticulosService.MaxArticulosLote + 1, ct);
            if (encontrados.Count == 0 && texto.Length > 0 && filtro.RubroCodigo.Length == 0 && filtro.MarcaCodigo.Length == 0
                && RubroOMarcaDelTexto(lookups, texto) is { } grupo)
            {
                // "subí los sandwiches": la IA a veces manda el nombre del rubro como texto de la descripción.
                filtro.Texto = string.Empty;
                if (grupo.EsRubro) filtro.RubroCodigo = grupo.Opcion.Codigo; else filtro.MarcaCodigo = grupo.Opcion.Codigo;
                encontrados = await BuscarTodosAsync(filtro, ArticulosService.MaxArticulosLote + 1, ct);
                descripcionFiltro.Add($"{(grupo.EsRubro ? "del rubro" : "de la marca")} {grupo.Opcion.Descripcion.Trim()}");
            }
            else if (texto.Length > 0) descripcionFiltro.Add($"que dicen «{texto}»");
        }
        if (encontrados.Count == 0)
            throw new InvalidOperationException("No hay artículos activos con ese filtro. Revisá con el usuario el rubro, la marca o las palabras.");
        if (encontrados.Count > ArticulosService.MaxArticulosLote)
            throw new InvalidOperationException($"Son más de {ArticulosService.MaxArticulosLote} artículos: pedile al usuario que lo haga por partes (por rubro o marca).");

        var clase = lookups.ClasePrecioVenta;
        var filas = encontrados.Select(a => PrevisualizarPrecio(a, accion, porcentaje, aplicarA, utilidad, redondeo, clase, lookups.PrecioIncluyeIva, lookups.TasaIvaDefault)).ToList();
        var conCosto = veCostos && (accion == ArticuloLoteAcciones.Utilidad || aplicarA != ArticuloLoteAumentoDestino.Precios);
        llamada.Columnas = conCosto
            ? ["Código", "Descripción", "Rubro", "Costo actual", "Costo nuevo", "Precio actual", "Precio nuevo"]
            : ["Código", "Descripción", "Rubro", "Precio actual", "Precio nuevo"];
        llamada.Filas = filas.Select(f => conCosto
            ? new List<object?> { f.Codigo, f.Descripcion, f.Rubro, f.CostoAntes, f.CostoDespues, f.PrecioAntes, f.PrecioDespues }
            : new List<object?> { f.Codigo, f.Descripcion, f.Rubro, f.PrecioAntes, f.PrecioDespues }).ToList();
        var sinCosto = accion == ArticuloLoteAcciones.Utilidad ? filas.Count(f => f.CostoAntes <= 0) : 0;
        if (sinCosto > 0) llamada.Advertencias.Add($"{sinCosto} artículo(s) sin costo: se les guarda la utilidad pero el precio no cambia.");
        if (accion == ArticuloLoteAcciones.Utilidad && AvisoBajas(filas) is { } bajas) llamada.Advertencias.Add(bajas);
        var sinPrecio = accion == ArticuloLoteAcciones.Aumento && aplicarA != ArticuloLoteAumentoDestino.Costo ? filas.Count(f => f.PrecioAntes <= 0) : 0;
        if (sinPrecio > 0) llamada.Advertencias.Add($"{sinPrecio} artículo(s) sin precio de venta: siguen en 0.");

        var que = accion == ArticuloLoteAcciones.Utilidad
            ? $"Fijar {Num(utilidad)} % de utilidad y recalcular el precio"
            : (porcentaje > 0 ? "Aumentar " : "Bajar ") + $"{Num(Math.Abs(porcentaje))} % " + (aplicarA switch
            {
                ArticuloLoteAumentoDestino.Costo => "el costo",
                ArticuloLoteAumentoDestino.CostoYPrecios => "el costo y los precios",
                _ => "los precios"
            });
        var resumen = $"{que} de {encontrados.Count} artículo(s) {string.Join(" y ", descripcionFiltro)}" +
                      (redondeo > 0 ? $", redondeando a {Num(redondeo)}" : "") + ".";
        llamada.Criterio = resumen + (accion == ArticuloLoteAcciones.Aumento && aplicarA != ArticuloLoteAumentoDestino.Costo
            ? " Se aplica a todas las clases de precio del artículo; la tabla muestra la de venta." : "");
        llamada.Tarea = new ConsultasIaTareaDto
        {
            Tipo = ConsultasIaTareaDto.TipoPrecios,
            Resumen = resumen,
            Precios = new ArticuloLoteRequest
            {
                Codigos = encontrados.Select(a => a.Codigo.Trim()).ToList(),
                Accion = accion,
                Porcentaje = porcentaje,
                AplicarA = aplicarA,
                Redondeo = redondeo,
                Utilidad = utilidad
            }
        };
        return (Json(new
        {
            resultado = "preparado",
            hecho = false,
            resumen,
            articulos = encontrados.Count,
            ejemplos = filas.Take(15).Select(f => new { f.Codigo, f.Descripcion, precio_actual = f.PrecioAntes, precio_nuevo = f.PrecioDespues }),
            advertencias = llamada.Advertencias,
            indicacion = "No se cambió nada. El usuario tiene que revisar la vista previa y tocar 'Confirmar'. " +
                         "Si la base usa el borrador de precios, al confirmar los precios nuevos quedan en el borrador hasta que los aplique."
        }), llamada);
    }

    internal sealed record PrecioPrevisto(string Codigo, string Descripcion, string Rubro, decimal CostoAntes, decimal CostoDespues, decimal PrecioAntes, decimal PrecioDespues);

    /// <summary>Mismo cálculo que la acción por lote de Artículos (ArticuloLoteCalculo), sobre la clase de precio de venta.</summary>
    internal static PrecioPrevisto PrevisualizarPrecio(ArticuloGridItemDto a, string accion, decimal porcentaje, string aplicarA, decimal utilidad,
        decimal redondeo, int claseVenta, bool precioIncluyeIva, decimal ivaDefault)
    {
        var precio = a.PrecioDeClase(claseVenta);
        if (precio == 0 && a.Precio != 0) precio = a.Precio;
        decimal costoNuevo = a.Costo, precioNuevo = precio;
        if (accion == ArticuloLoteAcciones.Aumento)
        {
            if (aplicarA != ArticuloLoteAumentoDestino.Precios) costoNuevo = ArticuloLoteCalculo.Aumentar(a.Costo, porcentaje, 0);
            if (aplicarA != ArticuloLoteAumentoDestino.Costo) precioNuevo = ArticuloLoteCalculo.Aumentar(precio, porcentaje, redondeo);
        }
        else if (a.Costo > 0)
        {
            var alicuota = a.TasaIva > 0 ? a.TasaIva : ivaDefault;
            precioNuevo = ArticuloLoteCalculo.PrecioDesdeUtilidad(a.Costo, utilidad, precioIncluyeIva && !a.Exento ? alicuota : 0, redondeo);
        }
        return new PrecioPrevisto(a.Codigo.Trim(), a.Descripcion.Trim(), (a.RubroDescripcion ?? string.Empty).Trim(), a.Costo, costoNuevo, precio, precioNuevo);
    }

    // ---- alta de artículos -------------------------------------------------------------------------------------------

    /// <summary>Un artículo pedido (por chat o por una fila de planilla), antes de validarlo.</summary>
    internal sealed record ItemAlta(string Codigo, string Descripcion, string CodigoBarra, string Rubro, string Unidad, decimal Costo, decimal Precio, decimal Utilidad);

    private Task<(string, ConsultasIaLlamadaDto)> PrepararAltaAsync(ConsultasIaLlamadaDto llamada, Args args, bool veCostos, CancellationToken ct)
    {
        var items = args.Objetos("articulos");
        if (items.Count == 0) throw new InvalidOperationException("No hay artículos para dar de alta: pedile al usuario la lista.");
        if (items.Count > MaxAltas) throw new InvalidOperationException($"Se pueden preparar hasta {MaxAltas} artículos por vez: pedile que lo haga por partes.");
        return PrepararAltasAsync(llamada, items.Select(it => new ItemAlta(it.Texto("codigo"), it.Texto("descripcion"), it.Texto("codigo_barra"),
            it.Texto("rubro"), it.Texto("unidad"), it.Numero("costo"), it.Numero("precio"), it.Numero("utilidad"))).ToList(), veCostos, null, ct);
    }

    public async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAltaDesdePlanillaAsync(ConsultasIaPlanilla planilla, string argumentosJson,
        bool veCostos, CancellationToken ct = default)
    {
        var llamada = new ConsultasIaLlamadaDto { Herramienta = AltaArticulosPlanilla, ArgumentosJson = argumentosJson };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var args = Args.Leer(argumentosJson);
            var (items, faltan) = FilasDePlanilla(planilla, args);
            if (faltan is not null) throw new InvalidOperationException(faltan);
            var existentes = await LeerExistentesAsync(ct);
            var r = await PrepararAltasAsync(llamada, items, veCostos, existentes, ct);
            llamada.Titulo = $"Alta de artículos desde {planilla.Nombre}";
            if (planilla.Recortada) llamada.Advertencias.Insert(0, $"La planilla tiene más de {ConsultasIaPlanilla.MaxFilas} filas: se tomaron las primeras {ConsultasIaPlanilla.MaxFilas}.");
            return r;
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            llamada.Error = ex.Message;
            llamada.Tarea = null;
            return (Json(new { resultado = "error", indicacion = ex.Message }), llamada);
        }
        finally { llamada.DuracionMs = (int)sw.ElapsedMilliseconds; }
    }

    /// <summary>Filas de la planilla con las columnas que eligió la IA. Error si la columna de descripción no existe.</summary>
    internal static (List<ItemAlta> Items, string? Error) FilasDePlanilla(ConsultasIaPlanilla planilla, string columnaCodigo, string columnaDescripcion,
        string columnaBarra, string columnaRubro, string columnaUnidad, string columnaCosto, string columnaPrecio, string rubroParaTodos)
    {
        var desc = planilla.Indice(columnaDescripcion);
        if (desc < 0)
            return ([], $"La planilla no tiene la columna '{columnaDescripcion}'. Las columnas son: {string.Join(", ", planilla.Columnas)}. Elegí la que tiene la descripción.");
        int cod = planilla.Indice(columnaCodigo), barra = planilla.Indice(columnaBarra), rubro = planilla.Indice(columnaRubro),
            unidad = planilla.Indice(columnaUnidad), costo = planilla.Indice(columnaCosto), precio = planilla.Indice(columnaPrecio);
        var items = planilla.Filas.Select(f => new ItemAlta(
            ConsultasIaPlanilla.Valor(f, cod), ConsultasIaPlanilla.Valor(f, desc), ConsultasIaPlanilla.Valor(f, barra),
            rubro >= 0 ? ConsultasIaPlanilla.Valor(f, rubro) : (rubroParaTodos ?? string.Empty).Trim(), ConsultasIaPlanilla.Valor(f, unidad),
            ConsultasIaPlanilla.Numero(ConsultasIaPlanilla.Valor(f, costo)), ConsultasIaPlanilla.Numero(ConsultasIaPlanilla.Valor(f, precio)), 0)).ToList();
        return (items, null);
    }

    private static (List<ItemAlta>, string?) FilasDePlanilla(ConsultasIaPlanilla planilla, Args a) => FilasDePlanilla(planilla,
        a.Texto("columna_codigo"), a.Texto("columna_descripcion"), a.Texto("columna_codigo_barra"), a.Texto("columna_rubro"),
        a.Texto("columna_unidad"), a.Texto("columna_costo"), a.Texto("columna_precio"), a.Texto("rubro_para_todos"));

    /// <summary>Los artículos de la base, leídos una vez: con una planilla de cientos de filas no se busca fila por fila.</summary>
    internal sealed class Existentes
    {
        public HashSet<string> Codigos { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, (string Codigo, string Descripcion)> PorBarra { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> PorDescripcion { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> PorRubro { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Agregar(string codigo, string descripcion, string barra, string rubro)
        {
            codigo = codigo.Trim(); descripcion = descripcion.Trim(); barra = barra.Trim(); rubro = rubro.Trim();
            if (codigo.Length == 0) return;
            Codigos.Add(codigo);
            if (barra.Length > 0) PorBarra.TryAdd(barra, (codigo, descripcion));
            if (descripcion.Length > 0) PorDescripcion.TryAdd(descripcion, codigo);
            if (rubro.Length > 0)
            {
                if (!PorRubro.TryGetValue(rubro, out var l)) PorRubro[rubro] = l = [];
                l.Add(codigo);
            }
        }
    }

    private async Task<Existentes?> LeerExistentesAsync(CancellationToken ct)
    {
        if (sesion?.GetConnectionString() is not { Length: > 0 } cs) return null;
        await using var cn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await cn.OpenAsync(ct);
        var filas = await Dapper.SqlMapper.QueryAsync<(string Codigo, string Descripcion, string Barra, string Rubro)>(cn, new Dapper.CommandDefinition("""
            SELECT LTRIM(RTRIM(IDARTICULO)), ISNULL(LTRIM(RTRIM(DESCRIPCION)), ''), ISNULL(LTRIM(RTRIM(CODIGOBARRA)), ''), ISNULL(LTRIM(RTRIM(IDRUBRO)), '')
            FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IS NOT NULL;
            """, cancellationToken: ct, commandTimeout: 60));
        var e = new Existentes();
        foreach (var f in filas) e.Agregar(f.Codigo, f.Descripcion, f.Barra, f.Rubro);
        return e;
    }

    private async Task<(string, ConsultasIaLlamadaDto)> PrepararAltasAsync(ConsultasIaLlamadaDto llamada, List<ItemAlta> items, bool veCostos,
        Existentes? existentes, CancellationToken ct)
    {
        llamada.Titulo = "Alta de artículos preparada";
        var lookups = await articulos.GetLookupDataAsync(ct);
        var avisos = new List<string>();
        var yaExisten = new List<string>();
        var propuestos = new List<ConsultasIaAltaArticuloDto>();
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? siguienteNumerico = null;
        var sinDescripcion = 0;

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            var descripcion = Regex.Replace(it.Descripcion ?? string.Empty, @"\s+", " ").Trim().ToUpperInvariant();
            if (descripcion.Length == 0) { sinDescripcion++; continue; }
            if (descripcion.Length > 100) descripcion = descripcion[..100];

            var codigoBarra = (it.CodigoBarra ?? string.Empty).Trim();
            var pedido = (it.Codigo ?? string.Empty).Trim().ToUpperInvariant();
            if (existentes is not null)
            {
                // Planilla: lo que ya existe no se toca (ni precio ni descripción); se lista aparte.
                if (pedido.Length > 0 && existentes.Codigos.Contains(pedido)) { yaExisten.Add($"{pedido} {descripcion}"); continue; }
                if (codigoBarra.Length > 0 && existentes.PorBarra.TryGetValue(codigoBarra, out var b)) { yaExisten.Add($"{b.Codigo} {b.Descripcion} (mismo código de barras)"); continue; }
                if (existentes.PorDescripcion.TryGetValue(descripcion, out var c)) { yaExisten.Add($"{c} {descripcion}"); continue; }
            }
            else
            {
                if (codigoBarra.Length > 0 && (await BuscarTodosAsync(new ArticuloFilters { Texto = codigoBarra, Activo = null }, 20, ct))
                        .FirstOrDefault(a => string.Equals(a.CodigoBarra.Trim(), codigoBarra, StringComparison.OrdinalIgnoreCase)) is { } conBarra)
                {
                    avisos.Add($"{descripcion}: ya existe con ese código de barras ({conBarra.Codigo.Trim()} {conBarra.Descripcion.Trim()}); no se da de alta.");
                    continue;
                }
                if ((await BuscarTodosAsync(new ArticuloFilters { Texto = descripcion, Activo = null }, 50, ct))
                        .FirstOrDefault(a => string.Equals(a.Descripcion.Trim(), descripcion, StringComparison.OrdinalIgnoreCase)) is { } igual)
                {
                    avisos.Add($"{descripcion}: ya existe ({igual.Codigo.Trim()}); no se da de alta.");
                    continue;
                }
            }
            if (propuestos.Any(p => p.Descripcion == descripcion)) { avisos.Add($"{descripcion}: estaba repetido en la lista; va una sola vez."); continue; }

            var alta = new ConsultasIaAltaArticuloDto { Descripcion = descripcion, CodigoBarra = codigoBarra };
            if (it.Rubro is { Length: > 0 } rubroTxt)
            {
                var rubro = ResolverOpcional(lookups.Rubros, rubroTxt);
                if (rubro is not null) { alta.RubroCodigo = rubro.Codigo; alta.RubroDescripcion = rubro.Descripcion.Trim(); }
                else { alta.RubroDescripcion = rubroTxt.Trim().ToUpperInvariant(); alta.RubroNuevo = true; }
            }
            if (it.Unidad is { Length: > 0 } unidadTxt)
            {
                var unidad = ResolverOpcional(lookups.Unidades, unidadTxt);
                if (unidad is not null) { alta.UnidadCodigo = unidad.Codigo; alta.UnidadDescripcion = unidad.Descripcion.Trim(); }
                else { alta.UnidadDescripcion = unidadTxt.Trim().ToUpperInvariant(); alta.UnidadNueva = true; }
            }

            alta.Costo = veCostos ? Math.Max(0, Math.Round(it.Costo, 2)) : 0;
            alta.Utilidad = veCostos ? Math.Max(0, Math.Round(it.Utilidad, 2)) : 0;
            alta.Precio = Math.Max(0, Math.Round(it.Precio, 2));
            if (alta.Precio == 0 && alta.Costo > 0 && alta.Utilidad > 0)
                alta.Precio = ArticuloLoteCalculo.PrecioDesdeUtilidad(alta.Costo, alta.Utilidad, lookups.PrecioIncluyeIva ? lookups.TasaIvaDefault : 0, 0);
            else if (alta.Precio > 0 && alta.Costo > 0 && alta.Utilidad == 0)
                alta.Utilidad = UtilidadDesdePrecio(alta.Costo, alta.Precio, lookups.PrecioIncluyeIva ? lookups.TasaIvaDefault : 0);

            // Código: el pedido si está libre; si no, el que sigue al de su rubro (MP031 -> MP032) o el próximo numérico.
            if (pedido.Length > 25) { avisos.Add($"{descripcion}: el código {pedido} es muy largo (máximo 25); se propone otro."); pedido = string.Empty; }
            if (pedido.Length > 0 && !usados.Contains(pedido) && !await ExisteAsync(pedido, existentes, ct))
                alta.Codigo = pedido;
            else
            {
                if (pedido.Length > 0) avisos.Add($"{descripcion}: el código {pedido} ya está usado; se propone otro.");
                var delRubro = alta.RubroCodigo.Length == 0 ? []
                    : existentes is not null ? (existentes.PorRubro.TryGetValue(alta.RubroCodigo.Trim(), out var r) ? r : [])
                    : (await BuscarTodosAsync(new ArticuloFilters { RubroCodigo = alta.RubroCodigo, Activo = null }, 2000, ct)).Select(a => a.Codigo.Trim()).ToList();
                var sugerido = SiguienteCodigoDelRubro(delRubro, usados);
                if (sugerido is null)
                {
                    siguienteNumerico ??= await articulos.GetNextCodigoAsync(ct);
                    while (usados.Contains(siguienteNumerico) || await ExisteAsync(siguienteNumerico, existentes, ct))
                        siguienteNumerico = (long.Parse(siguienteNumerico, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
                    sugerido = siguienteNumerico;
                    siguienteNumerico = (long.Parse(siguienteNumerico, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
                }
                alta.Codigo = sugerido;
            }
            usados.Add(alta.Codigo);
            propuestos.Add(alta);
        }

        if (sinDescripcion > 0) avisos.Add(sinDescripcion == 1 ? "Se salteó un renglón sin descripción." : $"Se saltearon {sinDescripcion} renglones sin descripción.");
        if (yaExisten.Count > 0)
            avisos.Insert(0, $"{yaExisten.Count} ya existen y no se tocan: {string.Join(", ", yaExisten.Take(8))}{(yaExisten.Count > 8 ? $" y {yaExisten.Count - 8} más" : "")}.");
        if (propuestos.Count == 0)
            throw new InvalidOperationException("No queda ningún artículo para dar de alta: " + string.Join(" ", avisos));

        var rubrosNuevos = propuestos.Where(p => p.RubroNuevo).Select(p => p.RubroDescripcion).Distinct().ToList();
        var unidadesNuevas = propuestos.Where(p => p.UnidadNueva).Select(p => p.UnidadDescripcion).Distinct().ToList();
        if (rubrosNuevos.Count > 0) avisos.Add($"Se crean rubros nuevos: {string.Join(", ", rubrosNuevos)}.");
        if (unidadesNuevas.Count > 0) avisos.Add($"Se crean unidades nuevas: {string.Join(", ", unidadesNuevas)}.");
        var sinRubro = propuestos.Count(p => p.RubroDescripcion.Length == 0);
        if (sinRubro > 0) avisos.Add($"{sinRubro} artículo(s) sin rubro.");
        var sinPrecio = propuestos.Count(p => p.Precio == 0);
        if (sinPrecio > 0) avisos.Add($"{sinPrecio} artículo(s) sin precio de venta.");
        llamada.Advertencias.AddRange(avisos);

        llamada.Columnas = veCostos
            ? ["Código", "Descripción", "Rubro", "Unidad", "Costo", "Precio", "Cód. barras"]
            : ["Código", "Descripción", "Rubro", "Unidad", "Precio", "Cód. barras"];
        llamada.Filas = propuestos.Select(p =>
        {
            var rubro = p.RubroDescripcion + (p.RubroNuevo ? " (nuevo)" : "");
            var unidad = (p.UnidadDescripcion.Length > 0 ? p.UnidadDescripcion : "UNIDAD") + (p.UnidadNueva ? " (nueva)" : "");
            return veCostos
                ? new List<object?> { p.Codigo, p.Descripcion, rubro, unidad, p.Costo, p.Precio, p.CodigoBarra }
                : new List<object?> { p.Codigo, p.Descripcion, rubro, unidad, p.Precio, p.CodigoBarra };
        }).ToList();
        var resumen = $"Dar de alta {propuestos.Count} artículo(s) nuevo(s).";
        llamada.Criterio = resumen + " Se agregan a todas las listas de venta, como en el alta de Artículos.";
        llamada.Tarea = new ConsultasIaTareaDto { Tipo = ConsultasIaTareaDto.TipoAltaArticulos, Resumen = resumen, Altas = propuestos };
        return (Json(new
        {
            resultado = "preparado",
            hecho = false,
            resumen,
            articulos = propuestos.Take(20).Select(p => new { p.Codigo, p.Descripcion, rubro = p.RubroDescripcion, unidad = p.UnidadDescripcion, p.Precio }),
            total = propuestos.Count,
            ya_existen = yaExisten.Count,
            avisos,
            indicacion = "No se grabó nada. El usuario tiene que revisar la lista y tocar 'Confirmar'."
        }), llamada);
    }

    /// <summary>
    /// Código que sigue en un rubro que usa prefijo + número (MP001..MP031 -> MP032, respetando el ancho). Null si el rubro
    /// no tiene códigos con ese formato (se usa el próximo numérico de la base).
    /// </summary>
    internal static string? SiguienteCodigoDelRubro(IEnumerable<string> codigosDelRubro, ISet<string> yaUsados)
    {
        var conFormato = codigosDelRubro
            .Select(c => Regex.Match(c.Trim().ToUpperInvariant(), @"^([A-Z]+)(\d+)$"))
            .Where(m => m.Success)
            .Select(m => (Prefijo: m.Groups[1].Value, Numero: long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), Ancho: m.Groups[2].Value.Length))
            .ToList();
        if (conFormato.Count == 0) return null;
        var prefijo = conFormato.GroupBy(x => x.Prefijo).OrderByDescending(g => g.Count()).First();
        var ancho = prefijo.Max(x => x.Ancho);
        var siguiente = prefijo.Max(x => x.Numero) + 1;
        foreach (var u in yaUsados)
        {
            var m = Regex.Match(u.ToUpperInvariant(), $@"^{prefijo.Key}(\d+)$");
            if (m.Success) siguiente = Math.Max(siguiente, long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 1);
        }
        return prefijo.Key + siguiente.ToString(CultureInfo.InvariantCulture).PadLeft(ancho, '0');
    }

    /// <summary>Inversa de PrecioDesdeUtilidad: qué utilidad da ese precio con ese costo.</summary>
    internal static decimal UtilidadDesdePrecio(decimal costo, decimal precio, decimal alicuotaIva)
    {
        if (costo <= 0 || precio <= 0) return 0;
        var neto = alicuotaIva > 0 ? precio / (1 + alicuotaIva / 100m) : precio;
        return Math.Max(0, Math.Round((neto - costo) * 100m / costo, 2));
    }

    // ---- ejecutar (ya confirmada) ------------------------------------------------------------------------------------

    public async Task<string> EjecutarAsync(ConsultasIaTareaDto tarea, CancellationToken ct = default)
    {
        // Clientes: su propio permiso (la pantalla de Clientes), no el de Artículos.
        // Oportunidades: su propio permiso (el CRM).
        if (tarea.Tipo == ConsultasIaTareaDto.TipoAltaOportunidades)
            return await (crm ?? throw new InvalidOperationException("La carga de oportunidades no está disponible.")).EjecutarAsync(tarea.Oportunidades ?? [], ct);
        if (tarea.Tipo is ConsultasIaTareaDto.TipoAltaClientes or ConsultasIaTareaDto.TipoAltaProveedores)
            return await (clientes ?? throw new InvalidOperationException("El alta de clientes y proveedores no está disponible."))
                .EjecutarAsync(tarea.Tipo == ConsultasIaTareaDto.TipoAltaProveedores ? CuentaComercialTipo.Proveedor : CuentaComercialTipo.Cliente, tarea.Clientes ?? [], ct);
        if (!await DisponibleAsync(ct))
            throw new InvalidOperationException("Tu usuario no tiene acceso a Artículos: no se puede hacer la tarea.");
        return tarea.Tipo switch
        {
            ConsultasIaTareaDto.TipoPrecios => await EjecutarPreciosAsync(tarea.Precios ?? throw new InvalidOperationException("La tarea no tiene los artículos."), ct),
            ConsultasIaTareaDto.TipoAltaArticulos => await EjecutarAltaAsync(tarea.Altas ?? [], ct),
            _ => throw new InvalidOperationException("Tarea desconocida.")
        };
    }

    private async Task<string> EjecutarPreciosAsync(ArticuloLoteRequest pedido, CancellationToken ct)
    {
        var r = await articulos.AplicarLoteAsync(pedido, ct);
        var partes = new List<string> { $"Listo: se actualizaron {r.Actualizados} artículo(s)." };
        if (r.PreciosAlBorrador)
        {
            partes.Add($"Los precios nuevos de {Math.Max(r.ArticulosAlBorrador, 1)} artículo(s) quedaron en el Borrador de precios: se aplican desde Artículos › Borrador de precios.");
            if (await menu.GetNodeByRouteAsync(RutaBorradorPrecios, ct) is null)
                partes.Add("Tu usuario no tiene acceso al Borrador de precios: avisale a quien lo maneja para que los aplique.");
        }
        if (r.ProductosRecalculados > 0)
            partes.Add($"Se recalcularon {r.ProductosRecalculados} producto(s) que los usan en su fórmula.");
        if (r.Observaciones.Count > 0)
            partes.Add("Observaciones: " + string.Join(" ", r.Observaciones.Take(10)) + (r.Observaciones.Count > 10 ? $" (y {r.Observaciones.Count - 10} más)" : ""));
        return string.Join(" ", partes);
    }

    private async Task<string> EjecutarAltaAsync(List<ConsultasIaAltaArticuloDto> altas, CancellationToken ct)
    {
        if (altas.Count == 0) throw new InvalidOperationException("La tarea no tiene artículos.");
        var lookups = await articulos.GetLookupDataAsync(ct);
        var clase = lookups.ClasePrecioVenta;
        var creados = new List<string>();
        var fallidos = new List<string>();
        foreach (var a in altas)
        {
            var req = new ArticuloSaveRequest
            {
                Codigo = a.Codigo,
                Descripcion = a.Descripcion,
                CodigoBarra = a.CodigoBarra,
                RubroCodigo = a.RubroNuevo ? string.Empty : a.RubroCodigo,
                RubroDescripcion = a.RubroDescripcion,
                UnidadCodigo = a.UnidadNueva ? string.Empty : a.UnidadCodigo,
                UnidadDescripcion = a.UnidadDescripcion,
                Costo = a.Costo,
                Utilidad = a.Utilidad,
                Precio = a.Precio,
                TasaIva = lookups.TasaIvaDefault,
                IncluirEnTodasLasListas = true
            };
            PonerPrecioClase(req, clase, a.Precio);
            try
            {
                await articulos.SaveAsync(req, ct);
                creados.Add(a.Codigo);
            }
            catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
            {
                fallidos.Add($"{a.Codigo} {a.Descripcion}: {ex.Message}");
            }
        }
        var texto = creados.Count == 0 ? "No se pudo dar de alta ningún artículo." : $"Listo: se dieron de alta {creados.Count} artículo(s) ({Rango(creados)}).";
        if (fallidos.Count > 0) texto += " No se pudieron grabar: " + string.Join(" ", fallidos.Take(10)) + (fallidos.Count > 10 ? $" (y {fallidos.Count - 10} más)." : "");
        if (creados.Count == 0) throw new InvalidOperationException(texto);
        return texto;
    }

    private static string Rango(IReadOnlyList<string> codigos) => codigos.Count <= 3 ? string.Join(", ", codigos) : $"{codigos[0]} a {codigos[^1]}";

    private static void PonerPrecioClase(ArticuloSaveRequest r, int clase, decimal v)
    {
        switch (clase)
        {
            case 2: r.Precio2 = v; break;
            case 3: r.Precio3 = v; break;
            case 4: r.Precio4 = v; break;
            case 5: r.Precio5 = v; break;
            case 6: r.Precio6 = v; break;
            case 7: r.Precio7 = v; break;
            case 8: r.Precio8 = v; break;
            default: r.Precio1 = v; break;
        }
    }

    // ---- apoyo -------------------------------------------------------------------------------------------------------

    /// <summary>Todos los artículos del filtro (la búsqueda de Artículos pagina de a 200), hasta <paramref name="maximo"/>.</summary>
    private async Task<List<ArticuloGridItemDto>> BuscarTodosAsync(ArticuloFilters filtro, int maximo, CancellationToken ct)
    {
        var todos = new List<ArticuloGridItemDto>();
        filtro.PageSize = PaginaBusqueda;
        for (var pagina = 1; todos.Count < maximo; pagina++)
        {
            filtro.PageNumber = pagina;
            var r = await articulos.SearchAsync(filtro, ct);
            todos.AddRange(r.Items);
            if (r.Items.Count < PaginaBusqueda || todos.Count >= r.Total) break;
        }
        return todos.Count > maximo ? todos.Take(maximo).ToList() : todos;
    }

    private async Task<bool> ExisteAsync(string codigo, Existentes? existentes, CancellationToken ct) =>
        existentes is not null ? existentes.Codigos.Contains(codigo.Trim()) : await ExisteCodigoAsync(codigo, ct);

    private async Task<bool> ExisteCodigoAsync(string codigo, CancellationToken ct) =>
        (await BuscarTodosAsync(new ArticuloFilters { Texto = codigo, Activo = null }, 50, ct))
            .Any(a => string.Equals(a.Codigo.Trim(), codigo.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Con utilidad el precio puede bajar (la utilidad nueva es menor que la que tenía): se avisa con un ejemplo.</summary>
    internal static string? AvisoBajas(IReadOnlyList<PrecioPrevisto> filas)
    {
        var bajan = filas.Where(f => f.PrecioAntes > 0 && f.PrecioDespues < f.PrecioAntes).ToList();
        if (bajan.Count == 0) return null;
        var ej = bajan.OrderBy(f => f.PrecioDespues / f.PrecioAntes).First();
        return $"{bajan.Count} artículo(s) BAJAN de precio con esa utilidad (ej.: {ej.Descripcion} pasa de {Num(ej.PrecioAntes)} a {Num(ej.PrecioDespues)}).";
    }

    /// <summary>Un texto que en realidad es el nombre de un rubro o de una marca (rubro primero).</summary>
    internal static (bool EsRubro, ArticuloLookupOptionDto Opcion)? RubroOMarcaDelTexto(ArticuloLookupDataDto lookups, string texto) =>
        ResolverOpcional(lookups.Rubros, texto) is { } rubro ? (true, rubro)
        : ResolverOpcional(lookups.Marcas, texto) is { } marca ? (false, marca)
        : null;

    /// <summary>Rubro/marca/unidad por código exacto, descripción exacta o, si no, una sola descripción que contenga el texto.</summary>
    internal static ArticuloLookupOptionDto? ResolverOpcional(IEnumerable<ArticuloLookupOptionDto> opciones, string texto)
    {
        var lista = opciones.ToList();
        var t = Normalizar(texto);
        if (t.Length == 0) return null;
        return lista.FirstOrDefault(o => Normalizar(o.Codigo) == t)
               ?? lista.FirstOrDefault(o => Normalizar(o.Descripcion) == t)
               ?? (lista.Where(o => Normalizar(o.Descripcion).Contains(t, StringComparison.Ordinal)).ToList() is { Count: 1 } una ? una[0] : null)
               ?? (lista.Where(o => SinPlural(Normalizar(o.Descripcion)) == SinPlural(t)).ToList() is { Count: 1 } plural ? plural[0] : null);
    }

    private static ArticuloLookupOptionDto ResolverUno(IEnumerable<ArticuloLookupOptionDto> opciones, string texto, string que)
    {
        var lista = opciones.ToList();
        if (ResolverOpcional(lista, texto) is { } una) return una;
        var t = Normalizar(texto);
        var parecidas = lista.Where(o => Normalizar(o.Descripcion).Contains(SinPlural(t), StringComparison.Ordinal)).Take(10).ToList();
        if (parecidas.Count > 1)
            throw new InvalidOperationException($"Hay varios con '{texto}': {string.Join(", ", parecidas.Select(o => o.Descripcion.Trim()))}. Preguntale al usuario cuál {que}.");
        throw new InvalidOperationException($"No existe el {que} '{texto}'. Opciones: {string.Join(", ", lista.Take(30).Select(o => o.Descripcion.Trim()))}.");
    }

    private static string Normalizar(string? s)
    {
        var t = (s ?? string.Empty).Trim().Normalize(System.Text.NormalizationForm.FormD);
        t = new string(t.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(t, @"\s+", " ").ToUpperInvariant();
    }

    private static string SinPlural(string s) => s.EndsWith("ES", StringComparison.Ordinal) && s.Length > 4 ? s[..^2] : s.EndsWith('S') && s.Length > 3 ? s[..^1] : s;

    private static string Num(decimal v) => v.ToString(v == Math.Truncate(v) ? "#,##0" : "#,##0.##", Ar);

    private static string Json(object o) => JsonSerializer.Serialize(o);

    /// <summary>Lectura tolerante de los argumentos que manda el modelo.</summary>
    private sealed class Args(JsonElement raiz)
    {
        public static Args Leer(string json)
        {
            try { return new Args(JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json).RootElement.Clone()); }
            catch (JsonException) { throw new InvalidOperationException("Los datos de la tarea no se pudieron leer. Volvé a intentarlo."); }
        }

        private JsonElement? Prop(string nombre) =>
            raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty(nombre, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;

        public string Texto(string nombre) => Prop(nombre) is { } v
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.ToString()).Trim()
            : string.Empty;

        public decimal Numero(string nombre) => Prop(nombre) is { } v
            ? v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d
              : v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString()?.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) ? s : 0m
            : 0m;

        public List<string> Lista(string nombre) => Prop(nombre) is { ValueKind: JsonValueKind.Array } v
            ? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? string.Empty : x.ToString()).ToList()
            : [];

        public List<Args> Objetos(string nombre) => Prop(nombre) is { ValueKind: JsonValueKind.Array } v
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(x => new Args(x.Clone())).ToList()
            : [];
    }
}
