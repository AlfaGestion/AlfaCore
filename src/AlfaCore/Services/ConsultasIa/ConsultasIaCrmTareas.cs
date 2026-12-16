using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Alta de oportunidades del CRM desde el Asistente IA (2026-12-16). Sirve para lo que el usuario escribe en el chat, para
/// un PDF, una foto o un texto adjunto (la IA lee el archivo y pasa los datos por la herramienta del chat) y para una
/// planilla (la IA dice qué columna es cada dato y acá se procesan todas las filas). Como las demás tareas: se arma la
/// vista previa y se graba recién cuando el usuario confirma, con el mismo guardado que la pantalla del CRM.
/// Si el cliente que nombra ya existe, la oportunidad queda asociada a él; si no, se anota su nombre en la descripción
/// (no se crea un cliente sin que lo pida). Las oportunidades con el mismo nombre que una que ya existe no se cargan.
/// Permiso: "Hace tareas" del Asistente IA y acceso a la pantalla del CRM.
/// </summary>
public sealed class ConsultasIaCrmTareas(
    IMenuService menu,
    ICrmService crm,
    ISessionService? sesion = null,
    IAppUserSessionService? usuario = null)
{
    public const string Herramienta = "preparar_alta_oportunidades";
    public const string HerramientaPlanilla = "preparar_alta_oportunidades_planilla";
    public const string Ruta = "/crm";
    internal const int MaxPorChat = 50;

    public async Task<bool> DisponibleAsync(CancellationToken ct = default) => await menu.GetNodeByRouteAsync(Ruta, ct) is not null;

    public static bool EsHerramienta(string? nombre) => nombre is Herramienta or HerramientaPlanilla;

    internal static IEnumerable<JsonObject> Definiciones(bool conPlanilla)
    {
        if (conPlanilla) yield return DefinicionPlanilla();
        yield return DefinicionChat();
    }

    internal static string Reglas(bool permitido) => permitido
        ? "- Podés cargar oportunidades en el CRM. Si las escribe en el chat, o vienen en un PDF, una foto o un texto adjunto, leé los datos " +
          "y usá preparar_alta_oportunidades. Si adjuntó una planilla, usá preparar_alta_oportunidades_planilla indicando qué columna es cada dato. " +
          "Solo el nombre de la oportunidad es obligatorio: si no lo da, armalo con el cliente y lo que se ofrece. No inventes importes, fechas ni etapas. " +
          "Si el cliente que nombra ya está cargado, queda asociado; si no, se anota en la descripción."
        : "- Vos no podés cargar oportunidades del CRM para este usuario. Si lo pide, decile que no lo podés hacer y que puede cargarlas él en " +
          "CRM > CRM oportunidades con «Nueva oportunidad» (si no ve esa pantalla, que pida acceso a quien administra el sistema, o el permiso 'Hace tareas' del Asistente IA).";

    private static JsonObject Texto(string d) => new() { ["type"] = "string", ["description"] = d };

    private static readonly (string Clave, string Descripcion)[] Campos =
    [
        ("titulo", "Nombre de la oportunidad. Si el usuario dio nombres para las oportunidades, usalos tal cual, sin cambiarlos ni agregarles palabras. Si no dio ninguno, armalo con el cliente y lo que se ofrece."),
        ("cliente", "Cliente o empresa interesada, solo si está claro cuál es (no lo deduzcas del nombre de la oportunidad), o vacío."),
        ("contacto", "Persona de contacto, o vacío."),
        ("email", "Email del contacto, o vacío."),
        ("telefono", "Teléfono o celular del contacto, o vacío."),
        ("importe", "Importe estimado como lo dio el usuario (\"$ 150.000\"), o vacío."),
        ("fecha_cierre", "Fecha estimada de cierre en AAAA-MM-DD, o vacío."),
        ("etapa", "Etapa del embudo si la nombró (\"nuevo\", \"propuesta\", \"negociación\"…), o vacío."),
        ("descripcion", "Notas o detalle de lo que necesita, o vacío.")
    ];

    private static JsonObject DefinicionChat()
    {
        var item = new JsonObject();
        foreach (var (clave, d) in Campos) item[clave] = Texto(d);
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = Herramienta,
                ["description"] = "Prepara la carga de oportunidades en el CRM con lo que el usuario escribió o con lo que dice un PDF, una foto o un texto adjunto. " +
                                  "NO graba: arma la vista previa y el usuario confirma.",
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["oportunidades"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["description"] = $"Las oportunidades a cargar (hasta {MaxPorChat}). No inventes datos.",
                            ["items"] = new JsonObject
                            {
                                ["type"] = "object",
                                ["properties"] = item,
                                ["required"] = new JsonArray(Campos.Select(c => (JsonNode)c.Clave).ToArray()),
                                ["additionalProperties"] = false
                            }
                        }
                    },
                    ["required"] = new JsonArray("oportunidades"),
                    ["additionalProperties"] = false
                }
            }
        };
    }

    private static JsonObject DefinicionPlanilla()
    {
        var columnas = new JsonObject();
        foreach (var (clave, _) in Campos)
            columnas[clave] = Texto(clave == "titulo"
                ? "Título exacto de la columna con el nombre de la oportunidad, o vacío si no hay (se arma con el cliente)."
                : $"Título exacto de la columna con {clave.Replace('_', ' ')}, o vacío si no hay.");
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = HerramientaPlanilla,
                ["description"] = "Prepara la carga en el CRM de una oportunidad por cada fila de la planilla adjunta. Decí qué columna tiene cada dato; " +
                                  "se procesan todas las filas. NO graba: el usuario confirma.",
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["columnas"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = columnas,
                            ["required"] = new JsonArray(Campos.Select(c => (JsonNode)c.Clave).ToArray()),
                            ["additionalProperties"] = false
                        },
                        ["etapa_para_todas"] = Texto("Etapa para todas si el usuario la dijo (\"son todas nuevas\"), o vacío.")
                    },
                    ["required"] = new JsonArray("columnas", "etapa_para_todas"),
                    ["additionalProperties"] = false
                }
            }
        };
    }

    internal sealed record Item(int Fila, string Titulo, string Cliente, string Contacto, string Email, string Telefono,
        string Importe, string FechaCierre, string Etapa, string Descripcion);

    private static string S(JsonElement e, string nombre) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    internal static List<Item> ItemsDelChat(JsonElement args)
    {
        var lista = new List<Item>();
        if (!args.TryGetProperty("oportunidades", out var arr) || arr.ValueKind != JsonValueKind.Array) return lista;
        var i = 0;
        foreach (var o in arr.EnumerateArray())
        {
            i++;
            lista.Add(new Item(i, S(o, "titulo"), S(o, "cliente"), S(o, "contacto"), S(o, "email"), S(o, "telefono"),
                S(o, "importe"), S(o, "fecha_cierre"), S(o, "etapa"), S(o, "descripcion")));
        }
        return lista;
    }

    internal static (List<Item> Items, string? Error) FilasDePlanilla(ConsultasIaPlanilla planilla, JsonElement args)
    {
        var col = args.TryGetProperty("columnas", out var c) ? c : default;
        var indices = Campos.ToDictionary(x => x.Clave, x => planilla.Indice(S(col, x.Clave)));
        if (indices["titulo"] < 0 && indices["cliente"] < 0)
            return ([], "Hace falta una columna con el nombre de la oportunidad o con el cliente.");
        var etapaTodas = S(args, "etapa_para_todas");
        var items = new List<Item>();
        for (var f = 0; f < planilla.Filas.Count; f++)
        {
            var fila = planilla.Filas[f];
            string V(string clave) => ConsultasIaPlanilla.Valor(fila, indices[clave]).Trim();
            var etapa = V("etapa");
            items.Add(new Item(f + 2, V("titulo"), V("cliente"), V("contacto"), V("email"), V("telefono"), V("importe"), V("fecha_cierre"),
                etapa.Length > 0 ? etapa : etapaTodas, V("descripcion")));
        }
        return (items, null);
    }

    public async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string herramienta, ConsultasIaPlanilla? planilla, string argumentosJson,
        CancellationToken ct = default)
    {
        var llamada = new ConsultasIaLlamadaDto
        {
            Herramienta = herramienta, ArgumentosJson = argumentosJson,
            Titulo = herramienta == HerramientaPlanilla && planilla is not null ? $"Oportunidades desde {planilla.Nombre}" : "Oportunidades para el CRM"
        };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!await DisponibleAsync(ct))
                throw new InvalidOperationException("Tu usuario no tiene acceso al CRM: no se pueden cargar oportunidades.");
            JsonElement args;
            try { args = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentosJson) ? "{}" : argumentosJson).RootElement.Clone(); }
            catch (JsonException) { args = JsonDocument.Parse("{}").RootElement.Clone(); }

            List<Item> items;
            var avisos = new List<string>();
            if (herramienta == HerramientaPlanilla)
            {
                if (planilla is not { EsTabla: true })
                    throw new InvalidOperationException("No hay ninguna planilla adjunta en este mensaje: pedile que la adjunte de nuevo.");
                var (filas, error) = FilasDePlanilla(planilla, args);
                if (error is not null) throw new InvalidOperationException(error);
                items = filas;
                if (planilla.Recortada) avisos.Add($"La planilla tiene más de {ConsultasIaPlanilla.MaxFilas} filas: se tomaron las primeras {ConsultasIaPlanilla.MaxFilas}.");
            }
            else
            {
                items = ItemsDelChat(args);
                if (items.Count > MaxPorChat)
                {
                    avisos.Add($"Se toman las primeras {MaxPorChat}: para más, pasalas en una planilla.");
                    items = items.Take(MaxPorChat).ToList();
                }
            }
            if (items.Count == 0) throw new InvalidOperationException("Falta decir qué oportunidades cargar.");

            var lookups = await crm.GetLookupsAsync(ct);
            var (clientes, titulos) = await LeerExistentesAsync(ct);
            var r = Armar(items, lookups.Etapas, clientes, titulos, DateTime.Today);
            avisos.AddRange(r.Avisos);
            llamada.Advertencias.AddRange(avisos);
            if (r.Oportunidades.Count == 0)
                throw new InvalidOperationException("No queda ninguna oportunidad para cargar. " + string.Join(" ", avisos));

            var es = CultureInfo.GetCultureInfo("es-AR");
            llamada.Columnas = ["Oportunidad", "Cliente", "Importe", "Cierre", "Etapa"];
            llamada.Filas = r.Oportunidades.Select(o => new List<object?>
            {
                o.Titulo,
                o.ClienteCodigo.Length > 0 ? o.ClienteNombre : o.ClienteNombre.Length > 0 ? o.ClienteNombre + " (no está cargado)" : "",
                o.Importe > 0 ? o.Importe.ToString("$ #,##0.##", es) : "",
                o.FechaCierre?.ToString("dd/MM/yyyy", es) ?? "",
                o.EtapaNombre
            }).ToList();
            var resumen = $"Cargar {r.Oportunidades.Count} oportunidad{(r.Oportunidades.Count == 1 ? "" : "es")} en el CRM.";
            llamada.Criterio = resumen + " Quedan en la etapa que se muestra; después las podés mover desde el tablero del CRM.";
            llamada.Tarea = new ConsultasIaTareaDto { Tipo = ConsultasIaTareaDto.TipoAltaOportunidades, Resumen = resumen, Oportunidades = r.Oportunidades };
            return (JsonSerializer.Serialize(new
            {
                resultado = "preparado",
                hecho = false,
                resumen,
                oportunidades = r.Oportunidades.Take(20).Select(o => new { o.Titulo, cliente = o.ClienteNombre, cliente_cargado = o.ClienteCodigo.Length > 0, o.Importe, etapa = o.EtapaNombre }),
                total = r.Oportunidades.Count,
                ya_existen = r.YaExisten,
                avisos,
                indicacion = "No se grabó nada. El usuario tiene que revisar la lista y tocar 'Confirmar'."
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

    private async Task<(Dictionary<string, (string Codigo, string Nombre)> Clientes, HashSet<string> Titulos)> LeerExistentesAsync(CancellationToken ct)
    {
        var clientes = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var titulos = new HashSet<string>(StringComparer.Ordinal);
        if (sesion?.GetConnectionString() is not { Length: > 0 } cs) return (clientes, titulos);
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);
        foreach (var (codigo, razon) in await cn.QueryAsync<(string, string)>(new CommandDefinition(
                     "SELECT LTRIM(RTRIM(CODIGO)), ISNULL(LTRIM(RTRIM(RAZON_SOCIAL)), '') FROM dbo.VT_CLIENTES WHERE CODIGO IS NOT NULL;",
                     cancellationToken: ct, commandTimeout: 60)))
        {
            var k = Normalizar(razon);
            if (k.Length > 0) clientes.TryAdd(k, (codigo, razon));
        }
        foreach (var t in await cn.QueryAsync<string>(new CommandDefinition(
                     "SELECT ISNULL(Titulo, '') FROM dbo.CRM_OPORTUNIDADES WHERE ISNULL(Baja, 0) = 0;", cancellationToken: ct, commandTimeout: 60)))
            titulos.Add(Normalizar(t));
        return (clientes, titulos);
    }

    internal sealed record Armado(List<ConsultasIaAltaOportunidadDto> Oportunidades, List<string> Avisos, int YaExisten);

    internal static Armado Armar(List<Item> items, IReadOnlyList<CrmEtapaDto> etapas, IReadOnlyDictionary<string, (string Codigo, string Nombre)> clientes,
        ISet<string> titulosExistentes, DateTime hoy)
    {
        var lista = new List<ConsultasIaAltaOportunidadDto>();
        var avisos = new List<string>();
        var yaExisten = new List<string>();
        var sinNombre = new List<int>();
        var etapasNoEncontradas = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        var abiertas = etapas.Where(e => !e.EsPerdida).OrderBy(e => e.Orden).ToList();
        var porDefecto = abiertas.FirstOrDefault(e => !e.EsGanada) ?? abiertas.FirstOrDefault();

        foreach (var it in items)
        {
            var titulo = it.Titulo.Length > 0 ? it.Titulo : it.Cliente;
            titulo = System.Text.RegularExpressions.Regex.Replace(titulo, @"\s+", " ").Trim();
            if (titulo.Length == 0) { sinNombre.Add(it.Fila); continue; }
            if (titulo.Length > 180) titulo = titulo[..180];
            var clave = Normalizar(titulo);
            if (titulosExistentes.Contains(clave) || !vistos.Add(clave)) { yaExisten.Add(titulo); continue; }

            var o = new ConsultasIaAltaOportunidadDto { Titulo = titulo, Importe = Math.Max(0, ConsultasIaPlanilla.Numero(it.Importe)) };
            if (it.Cliente.Length > 0)
            {
                o.ClienteNombre = it.Cliente;
                if (clientes.TryGetValue(Normalizar(it.Cliente), out var c)) { o.ClienteCodigo = c.Codigo; o.ClienteNombre = c.Nombre; }
            }
            o.FechaCierre = Fecha(it.FechaCierre, hoy);

            var etapa = it.Etapa.Length == 0 ? null : BuscarEtapa(abiertas, it.Etapa);
            if (it.Etapa.Length > 0 && etapa is null) etapasNoEncontradas.Add(it.Etapa);
            etapa ??= porDefecto;
            o.IdEtapa = etapa?.IdEtapa;
            o.EtapaNombre = etapa?.Nombre ?? "";

            var notas = new List<string>();
            if (it.Descripcion.Length > 0) notas.Add(it.Descripcion);
            if (it.Cliente.Length > 0 && o.ClienteCodigo.Length == 0) notas.Add($"Cliente: {it.Cliente} (no está cargado como cliente).");
            if (it.Contacto.Length > 0) notas.Add($"Contacto: {it.Contacto}");
            if (it.Email.Length > 0) notas.Add($"Correo electrónico del contacto: {it.Email}");
            if (it.Telefono.Length > 0) notas.Add($"Teléfono del contacto: {it.Telefono}");
            o.Descripcion = string.Join(Environment.NewLine, notas);
            lista.Add(o);
        }

        if (yaExisten.Count > 0)
            avisos.Add($"No se cargan {yaExisten.Count} porque ya hay una oportunidad con ese nombre: {Lista(yaExisten)}.");
        if (sinNombre.Count > 0)
            avisos.Add($"No se cargan {sinNombre.Count} sin nombre ni cliente (fila{(sinNombre.Count == 1 ? "" : "s")} {string.Join(", ", sinNombre.Take(8))}{(sinNombre.Count > 8 ? "…" : "")}).");
        if (etapasNoEncontradas.Count > 0)
            avisos.Add($"No encontré la etapa {Lista(etapasNoEncontradas.ToList())}: esas quedan en «{porDefecto?.Nombre}».");
        var sinCliente = lista.Count(o => o.ClienteNombre.Length > 0 && o.ClienteCodigo.Length == 0);
        if (sinCliente > 0)
            avisos.Add($"{sinCliente} {(sinCliente == 1 ? "tiene un cliente que no está cargado" : "tienen clientes que no están cargados")}: el nombre queda en la descripción. Si querés, pedime que los dé de alta.");
        return new Armado(lista, avisos, yaExisten.Count);
    }

    private static string Lista(IReadOnlyList<string> xs) =>
        string.Join(", ", xs.Take(5).Select(x => $"«{x}»")) + (xs.Count > 5 ? $" y {xs.Count - 5} más" : "");

    private static CrmEtapaDto? BuscarEtapa(IReadOnlyList<CrmEtapaDto> etapas, string texto)
    {
        var t = Normalizar(texto);
        return etapas.FirstOrDefault(e => Normalizar(e.Nombre) == t)
            ?? etapas.FirstOrDefault(e => Normalizar(e.Nombre).Contains(t, StringComparison.Ordinal) || t.Contains(Normalizar(e.Nombre), StringComparison.Ordinal));
    }

    internal static DateTime? Fecha(string? texto, DateTime hoy)
    {
        var t = (texto ?? "").Trim();
        if (t.Length == 0) return null;
        string[] formatos = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d/M/yy", "dd/MM/yy"];
        if (DateTime.TryParseExact(t, formatos, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) && f.Year >= hoy.Year - 1)
            return f.Date;
        return null;
    }

    internal static string Normalizar(string? s)
    {
        var d = (s ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public async Task<string> EjecutarAsync(List<ConsultasIaAltaOportunidadDto> oportunidades, CancellationToken ct = default)
    {
        if (!await DisponibleAsync(ct))
            throw new InvalidOperationException("Tu usuario no tiene acceso al CRM: no se puede hacer la tarea.");
        if (oportunidades.Count == 0) throw new InvalidOperationException("La tarea no tiene oportunidades.");
        var creadas = 0;
        var fallidas = new List<string>();
        foreach (var o in oportunidades)
        {
            try
            {
                await crm.SaveOpportunityAsync(new CrmOpportunitySaveRequest
                {
                    Titulo = o.Titulo,
                    Descripcion = o.Descripcion,
                    IdEtapa = o.IdEtapa,
                    ImporteEstimado = o.Importe,
                    FechaCierreEstimada = o.FechaCierre,
                    ClienteCodigo = o.ClienteCodigo.Length > 0 ? o.ClienteCodigo : null,
                    UsuarioAccion = usuario?.CurrentUser?.UserName
                }, ct);
                creadas++;
            }
            catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
            {
                fallidas.Add($"{o.Titulo}: {(ex is AppUserFacingException u ? u.UserMessage : ex.Message)}");
            }
        }
        var texto = creadas == 0 ? "No se pudo cargar ninguna oportunidad." : $"Listo: se cargaron {creadas} oportunidad{(creadas == 1 ? "" : "es")} en el CRM.";
        if (fallidas.Count > 0) texto += " No se pudieron grabar: " + string.Join(" ", fallidas.Take(10)) + (fallidas.Count > 10 ? $" (y {fallidas.Count - 10} más)." : "");
        if (creadas == 0) throw new InvalidOperationException(texto);
        return texto;
    }
}
