using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Alta de clientes desde una planilla adjunta al Asistente IA (2026-12-15). Como el alta de artículos: la IA dice qué
/// columna es cada dato, acá se arma la vista previa con todas las filas y se graba recién cuando el usuario confirma, con
/// el mismo guardado (y las mismas validaciones) que la ficha de Clientes. Los clientes que ya existen (mismo CUIT/DNI o
/// misma razón social) no se tocan. Si a un cliente con CUIT le falta la dirección, se completa con el padrón de ARCA, como
/// el botón «Consultar ARCA» de la ficha (hasta <see cref="MaxConsultasArca"/> por planilla). Lo que no se puede grabar
/// (sin CUIT/DNI, CUIT inválido, sin calle o localidad) se lista aparte: nunca se inventa un dato obligatorio.
/// Lo mismo sirve para proveedores (la ficha es la misma, con su permiso: la pantalla de Proveedores) y para altas sueltas
/// pedidas por chat, sin planilla ("dá de alta al cliente Juan Pérez, CUIT …").
/// </summary>
public sealed class ConsultasIaClientesTareas(
    IMenuService menu,
    ICuentasComercialesService cuentas,
    ISessionService? sesion = null,
    IArcaPadronService? padron = null)
{
    public const string Herramienta = "preparar_alta_clientes_planilla";
    public const string HerramientaProveedores = "preparar_alta_proveedores_planilla";
    public const string HerramientaChat = "preparar_alta_cuentas";
    public const string RutaClientes = "/clientes";
    public const string RutaProveedores = "/proveedores";
    internal const int MaxPorChat = 20;
    internal const int MaxConsultasArca = 50;
    private const int MaxListados = 8;

    public async Task<bool> DisponibleAsync(CancellationToken ct = default) => await DisponibleAsync(CuentaComercialTipo.Cliente, ct);

    public async Task<bool> DisponibleAsync(CuentaComercialTipo tipo, CancellationToken ct = default) =>
        await menu.GetNodeByRouteAsync(Ruta(tipo), ct) is not null;

    /// <summary>Qué altas puede pedir este usuario (ve la pantalla de Clientes / de Proveedores).</summary>
    public sealed record Permitidos(bool Clientes, bool Proveedores)
    {
        public bool Alguno => Clientes || Proveedores;
    }

    public async Task<Permitidos> PermitidosAsync(CancellationToken ct = default) =>
        new(await DisponibleAsync(CuentaComercialTipo.Cliente, ct), await DisponibleAsync(CuentaComercialTipo.Proveedor, ct));

    public static string Ruta(CuentaComercialTipo tipo) => tipo == CuentaComercialTipo.Proveedor ? RutaProveedores : RutaClientes;
    private static string Nombre(CuentaComercialTipo tipo) => tipo == CuentaComercialTipo.Proveedor ? "proveedor" : "cliente";
    private static string Plural(CuentaComercialTipo tipo) => tipo == CuentaComercialTipo.Proveedor ? "proveedores" : "clientes";

    public static bool EsHerramienta(string? nombre) => nombre is Herramienta or HerramientaProveedores or HerramientaChat;

    /// <summary>Las herramientas de alta que corresponden: por planilla (si hay una adjunta) y por chat, solo de lo permitido.</summary>
    internal static IEnumerable<JsonObject> Definiciones(Permitidos permitidos, bool conPlanilla)
    {
        if (conPlanilla && permitidos.Clientes) yield return Definicion(CuentaComercialTipo.Cliente);
        if (conPlanilla && permitidos.Proveedores) yield return Definicion(CuentaComercialTipo.Proveedor);
        if (permitidos.Alguno) yield return DefinicionChat(permitidos);
    }

    internal static string Reglas(Permitidos permitidos)
    {
        if (!permitidos.Alguno)
            return "- Vos no podés dar de alta clientes ni proveedores para este usuario. Si lo pide, explicale que su usuario no tiene el permiso 'Hace tareas' del Asistente IA o no tiene acceso a Clientes / Proveedores.";
        var que = permitidos.Clientes && permitidos.Proveedores ? "clientes y proveedores" : permitidos.Clientes ? "clientes" : "proveedores";
        var no = permitidos.Clientes && permitidos.Proveedores ? "" : permitidos.Clientes
            ? " No podés dar de alta proveedores: su usuario no tiene acceso a Proveedores."
            : " No podés dar de alta clientes: su usuario no tiene acceso a Clientes.";
        return $"- Podés dar de alta {que}. Si adjuntó una planilla, usá preparar_alta_clientes_planilla o preparar_alta_proveedores_planilla indicando qué columna es cada dato. " +
               $"Si los dicta en el chat (uno o pocos), usá preparar_alta_cuentas. " +
               "Hacen falta razón social, CUIT o DNI, calle y localidad: si a uno con CUIT le falta la dirección se completa con ARCA; " +
               "los que no tengan los datos obligatorios no se cargan y se listan aparte (pedíselos al usuario). Los que ya existen no se tocan. " +
               "No inventes datos: si el usuario no dio el CUIT o el DNI, preguntáselo." + no;
    }

    private static JsonObject DefinicionChat(Permitidos permitidos)
    {
        static JsonObject T(string d) => new() { ["type"] = "string", ["description"] = d };
        var tipos = new JsonArray();
        if (permitidos.Clientes) tipos.Add("cliente");
        if (permitidos.Proveedores) tipos.Add("proveedor");
        var item = new JsonObject
        {
            ["razon_social"] = T("Razón social o nombre y apellido."),
            ["documento"] = T("CUIT, CUIL o DNI, como lo dio el usuario, o vacío."),
            ["calle"] = T("Calle (y altura si la dio junta), o vacío."),
            ["numero"] = T("Altura de la calle si la dio aparte, o vacío."),
            ["localidad"] = T("Localidad o ciudad, o vacío."),
            ["provincia"] = T("Provincia, o vacío."),
            ["codigo_postal"] = T("Código postal, o vacío."),
            ["condicion_iva"] = T("Condición de IVA (responsable inscripto, monotributo, consumidor final, exento), o vacío."),
            ["telefono"] = T("Teléfono o celular, o vacío."),
            ["email"] = T("Email, o vacío."),
            ["contacto"] = T("Persona de contacto, o vacío.")
        };
        var props = new JsonObject
        {
            ["tipo"] = new JsonObject { ["type"] = "string", ["enum"] = tipos, ["description"] = "Si son clientes o proveedores." },
            ["cuentas"] = new JsonObject
            {
                ["type"] = "array",
                ["description"] = $"Los que pidió dar de alta (hasta {MaxPorChat}), con lo que dijo el usuario. No inventes datos.",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = item,
                    ["required"] = new JsonArray(item.Select(p => (JsonNode)p.Key).ToArray()),
                    ["additionalProperties"] = false
                }
            }
        };
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = HerramientaChat,
                ["description"] = "Prepara el alta de uno o pocos clientes o proveedores que el usuario dicta en el chat (sin planilla). NO graba: arma la vista previa y el usuario confirma. " +
                                  "Si a uno con CUIT le falta la dirección, se completa con ARCA.",
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = props,
                    ["required"] = new JsonArray("tipo", "cuentas"),
                    ["additionalProperties"] = false
                }
            }
        };
    }

    internal static JsonObject Definicion(CuentaComercialTipo tipo = CuentaComercialTipo.Cliente)
    {
        var nombre = Nombre(tipo);
        static JsonObject T(string d) => new() { ["type"] = "string", ["description"] = d };
        var props = new JsonObject
        {
            ["columna_razon_social"] = T($"Columna con la razón social o el nombre y apellido del {nombre} (obligatoria)."),
            ["columna_documento"] = T("Columna con el CUIT, CUIL o DNI, o vacío."),
            ["columna_calle"] = T("Columna con la calle o la dirección completa, o vacío."),
            ["columna_numero"] = T("Columna con la altura (número de la calle) si viene separada de la calle, o vacío."),
            ["columna_localidad"] = T("Columna con la localidad o ciudad, o vacío."),
            ["columna_provincia"] = T("Columna con la provincia, o vacío."),
            ["columna_codigo_postal"] = T("Columna con el código postal, o vacío."),
            ["columna_condicion_iva"] = T("Columna con la condición de IVA (responsable inscripto, monotributo, consumidor final, exento), o vacío."),
            ["columna_telefono"] = T("Columna con el teléfono o celular, o vacío."),
            ["columna_email"] = T("Columna con el email, o vacío."),
            ["columna_contacto"] = T("Columna con la persona de contacto, o vacío."),
            ["localidad_para_todos"] = T("Localidad para todos si el usuario la dijo y la planilla no tiene esa columna; si no, vacío."),
            ["provincia_para_todos"] = T("Provincia para todos si el usuario la dijo o se deduce de la localidad que dijo y la planilla no tiene esa columna; si no, vacío.")
        };
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = tipo == CuentaComercialTipo.Proveedor ? HerramientaProveedores : Herramienta,
                ["description"] = $"Prepara el alta de {Plural(tipo)} con TODAS las filas de la planilla que adjuntó el usuario. NO graba: arma la vista previa y el usuario confirma. " +
                                  "Indicá el título exacto de la columna que tiene cada dato (como aparece en 'Columnas'), o vacío si la planilla no lo trae. " +
                                  $"Usar cuando el usuario adjuntó una planilla y pide cargar, importar o dar de alta los {Plural(tipo)} que tiene.",
                ["parameters"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = props,
                    ["required"] = new JsonArray(props.Select(p => (JsonNode)p.Key).ToArray()),
                    ["additionalProperties"] = false
                }
            }
        };
    }

    internal const string ReglasPrompt =
        "- Si el usuario adjuntó una planilla y pide cargar sus clientes, usá preparar_alta_clientes_planilla indicando qué columna es cada dato. " +
        "Para dar de alta un cliente hacen falta razón social, CUIT o DNI, calle y localidad: si a uno con CUIT le falta la dirección se completa con ARCA; " +
        "los que no tengan los datos obligatorios no se cargan y se listan aparte. Los clientes que ya existen no se tocan. Contale cuántos se cargan y por qué quedan afuera los demás.";

    /// <summary>Un cliente de la planilla, tal como viene, antes de validarlo.</summary>
    internal sealed record ItemCliente(int Fila, string RazonSocial, string Documento, string Calle, string Numero, string Localidad, string Provincia,
        string CodigoPostal, string CondicionIva, string Telefono, string Mail, string Contacto);

    internal static (List<ItemCliente> Items, string? Error) FilasDePlanilla(ConsultasIaPlanilla planilla, JsonElement args)
    {
        string A(string n) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";
        var razon = planilla.Indice(A("columna_razon_social"));
        if (razon < 0)
            return ([], $"La planilla no tiene la columna '{A("columna_razon_social")}'. Las columnas son: {string.Join(", ", planilla.Columnas)}. Elegí la que tiene el nombre o la razón social.");
        int doc = planilla.Indice(A("columna_documento")), calle = planilla.Indice(A("columna_calle")), numero = planilla.Indice(A("columna_numero")),
            loc = planilla.Indice(A("columna_localidad")), prov = planilla.Indice(A("columna_provincia")), cp = planilla.Indice(A("columna_codigo_postal")),
            iva = planilla.Indice(A("columna_condicion_iva")), tel = planilla.Indice(A("columna_telefono")), mail = planilla.Indice(A("columna_email")),
            contacto = planilla.Indice(A("columna_contacto"));
        var localidadTodos = A("localidad_para_todos");
        var provinciaTodos = A("provincia_para_todos");
        string V(IReadOnlyList<string> f, int i) => ConsultasIaPlanilla.Valor(f, i).Trim();
        var items = planilla.Filas.Select((f, i) => new ItemCliente(i + 1, V(f, razon), V(f, doc), V(f, calle), V(f, numero),
            loc >= 0 ? V(f, loc) : localidadTodos, prov >= 0 ? V(f, prov) : provinciaTodos, V(f, cp), V(f, iva), V(f, tel), V(f, mail), V(f, contacto))).ToList();
        return (items, null);
    }

    /// <summary>Los clientes de la base, leídos una vez: documento (solo dígitos) y razón social.</summary>
    internal sealed class Existentes
    {
        public Dictionary<string, string> PorDocumento { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> PorRazonSocial { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Agregar(string codigo, string razonSocial, string documento)
        {
            codigo = codigo.Trim();
            var d = SoloDigitos(documento);
            if (d.Length >= 7) PorDocumento.TryAdd(d, codigo);
            var r = Normalizar(razonSocial);
            if (r.Length > 0) PorRazonSocial.TryAdd(r, codigo);
        }
    }

    private async Task<Existentes> LeerExistentesAsync(CuentaComercialTipo tipo, CancellationToken ct)
    {
        var e = new Existentes();
        if (sesion?.GetConnectionString() is not { Length: > 0 } cs) return e;
        await using var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);
        var tabla = tipo == CuentaComercialTipo.Proveedor ? "VT_PROVEEDORES" : "VT_CLIENTES";
        var filas = await cn.QueryAsync<(string Codigo, string Razon, string Doc)>(new CommandDefinition($"""
            SELECT LTRIM(RTRIM(CODIGO)), ISNULL(LTRIM(RTRIM(RAZON_SOCIAL)), ''), ISNULL(LTRIM(RTRIM(NUMERO_DOCUMENTO)), '')
            FROM dbo.{tabla} WHERE CODIGO IS NOT NULL;
            """, cancellationToken: ct, commandTimeout: 60));
        foreach (var f in filas) e.Agregar(f.Codigo, f.Razon, f.Doc);
        return e;
    }

    public Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(ConsultasIaPlanilla planilla, string argumentosJson, CancellationToken ct = default)
        => PrepararAsync(CuentaComercialTipo.Cliente, planilla, argumentosJson, ct);

    /// <summary>Alta por planilla (clientes o proveedores según la herramienta) o por chat.</summary>
    public Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string herramienta, ConsultasIaPlanilla? planilla, string argumentosJson, CancellationToken ct = default)
    {
        if (herramienta == HerramientaChat) return PrepararChatAsync(argumentosJson, ct);
        var tipo = herramienta == HerramientaProveedores ? CuentaComercialTipo.Proveedor : CuentaComercialTipo.Cliente;
        return planilla is null
            ? Task.FromResult((JsonSerializer.Serialize(new { resultado = "error", indicacion = "No hay ninguna planilla adjunta en este mensaje: pedile que la adjunte de nuevo." }),
                new ConsultasIaLlamadaDto { Herramienta = herramienta, Error = "No hay planilla adjunta." }))
            : PrepararAsync(tipo, planilla, argumentosJson, ct);
    }

    public Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(CuentaComercialTipo tipo, ConsultasIaPlanilla planilla, string argumentosJson, CancellationToken ct = default)
        => PrepararCoreAsync(tipo, tipo == CuentaComercialTipo.Proveedor ? HerramientaProveedores : Herramienta, argumentosJson,
            $"Alta de {Plural(tipo)} desde {planilla.Nombre}", args =>
            {
                var (items, error) = FilasDePlanilla(planilla, args);
                if (error is not null) throw new InvalidOperationException(error);
                return items;
            }, planilla.Recortada ? $"La planilla tiene más de {ConsultasIaPlanilla.MaxFilas} filas: se tomaron las primeras {ConsultasIaPlanilla.MaxFilas}." : null, ct);

    private Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararChatAsync(string argumentosJson, CancellationToken ct)
    {
        var tipo = LeerTipo(argumentosJson) == "proveedor" ? CuentaComercialTipo.Proveedor : CuentaComercialTipo.Cliente;
        return PrepararCoreAsync(tipo, HerramientaChat, argumentosJson, $"Alta de {Plural(tipo)}", ItemsDelChat, null, ct);
    }

    private static string LeerTipo(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.TryGetProperty("tipo", out var t) && t.ValueKind == JsonValueKind.String ? (t.GetString() ?? "").Trim().ToLowerInvariant() : "";
        }
        catch (JsonException) { return ""; }
    }

    /// <summary>Lo que el usuario dictó en el chat, con la misma forma que una fila de planilla.</summary>
    internal static List<ItemCliente> ItemsDelChat(JsonElement args)
    {
        if (!(args.ValueKind == JsonValueKind.Object && args.TryGetProperty("cuentas", out var arr) && arr.ValueKind == JsonValueKind.Array)) return [];
        static string A(JsonElement o, string n) => o.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null
            ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()).Trim() : "";
        var items = arr.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object).Take(MaxPorChat + 1)
            .Select((o, i) => new ItemCliente(i + 1, A(o, "razon_social"), A(o, "documento"), A(o, "calle"), A(o, "numero"), A(o, "localidad"),
                A(o, "provincia"), A(o, "codigo_postal"), A(o, "condicion_iva"), A(o, "telefono"), A(o, "email"), A(o, "contacto"))).ToList();
        if (items.Count > MaxPorChat) throw new InvalidOperationException($"Por chat van hasta {MaxPorChat}: para más, que adjunte una planilla.");
        return items;
    }

    private async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararCoreAsync(CuentaComercialTipo tipo, string herramienta, string argumentosJson,
        string titulo, Func<JsonElement, List<ItemCliente>> leer, string? avisoInicial, CancellationToken ct)
    {
        var llamada = new ConsultasIaLlamadaDto { Herramienta = herramienta, ArgumentosJson = argumentosJson, Titulo = titulo };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (!await DisponibleAsync(tipo, ct))
                throw new InvalidOperationException($"Tu usuario no tiene acceso a {(tipo == CuentaComercialTipo.Proveedor ? "Proveedores" : "Clientes")}: no se pueden dar de alta {Plural(tipo)}.");
            JsonElement args;
            try { args = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentosJson) ? "{}" : argumentosJson).RootElement.Clone(); }
            catch (JsonException) { args = JsonDocument.Parse("{}").RootElement.Clone(); }
            var items = leer(args);
            if (items.Count == 0) throw new InvalidOperationException($"Falta decir qué {Plural(tipo)} dar de alta.");
            var lookups = await cuentas.GetLookupDataAsync(tipo, ct);
            var existentes = await LeerExistentesAsync(tipo, ct);
            var r = await ArmarAsync(items, lookups, existentes, ct, porChat: herramienta == HerramientaChat);
            if (avisoInicial is not null) r.Avisos.Insert(0, avisoInicial);
            llamada.Advertencias.AddRange(r.Avisos);
            if (r.Clientes.Count == 0)
                throw new InvalidOperationException($"No queda ningún {Nombre(tipo)} para dar de alta. " + string.Join(" ", r.Avisos));

            llamada.Columnas = ["Razón social", "CUIT / DNI", "Dirección", "Localidad", "Provincia", "Cond. IVA"];
            llamada.Filas = r.Clientes.Select(c => new List<object?>
            {
                c.RazonSocial, c.NumeroDocumento, (c.Calle + " " + c.Numero).Trim() + (c.DesdeArca ? " (ARCA)" : ""), c.Localidad, c.ProvinciaDescripcion, c.IvaDescripcion
            }).ToList();
            var resumen = $"Dar de alta {r.Clientes.Count} {(r.Clientes.Count == 1 ? Nombre(tipo) : Plural(tipo))} nuevo{(r.Clientes.Count == 1 ? "" : "s")}.";
            llamada.Criterio = resumen + $" El código se asigna al grabar, como en el alta de {(tipo == CuentaComercialTipo.Proveedor ? "Proveedores" : "Clientes")}.";
            llamada.Tarea = new ConsultasIaTareaDto
            {
                Tipo = tipo == CuentaComercialTipo.Proveedor ? ConsultasIaTareaDto.TipoAltaProveedores : ConsultasIaTareaDto.TipoAltaClientes,
                Resumen = resumen,
                Clientes = r.Clientes
            };
            return (JsonSerializer.Serialize(new
            {
                resultado = "preparado",
                hecho = false,
                resumen,
                cuentas = r.Clientes.Take(20).Select(c => new { razon_social = c.RazonSocial, documento = c.NumeroDocumento, c.Localidad, desde_arca = c.DesdeArca }),
                total = r.Clientes.Count,
                ya_existen = r.YaExisten,
                no_se_cargan = r.Rechazados,
                avisos = r.Avisos,
                indicacion = "No se grabó nada. El usuario tiene que revisar la lista y tocar 'Confirmar'."
            }), llamada);
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            llamada.Error = ex.Message;
            llamada.Tarea = null;
            return (JsonSerializer.Serialize(new { resultado = "error", indicacion = ex.Message }), llamada);
        }
        finally { llamada.DuracionMs = (int)sw.ElapsedMilliseconds; }
    }

    internal sealed record Armado(List<ConsultasIaAltaClienteDto> Clientes, List<string> Avisos, int YaExisten, int Rechazados);

    internal async Task<Armado> ArmarAsync(List<ItemCliente> items, CuentaComercialLookupDataDto lookups, Existentes existentes, CancellationToken ct,
        bool porChat = false)
    {
        var clientes = new List<ConsultasIaAltaClienteDto>();
        var yaExisten = new List<string>();
        var rechazos = new List<string>();
        var avisos = new List<string>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tipoCuit = BuscarOpcion(lookups.TiposDocumento, "CUIT");
        var tipoDni = BuscarOpcion(lookups.TiposDocumento, "DNI") ?? BuscarOpcion(lookups.TiposDocumento, "DOCUMENTO");
        var consultasArca = 0;
        var arcaFallo = false;
        var sinNombre = 0;

        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            var razon = Regex.Replace(it.RazonSocial, @"\s+", " ").Trim();
            var doc = SoloDigitos(it.Documento);
            if (razon.Length == 0 && doc.Length == 0) { sinNombre++; continue; }

            if (doc.Length > 0 && existentes.PorDocumento.TryGetValue(doc, out var porDoc)) { yaExisten.Add($"{porDoc} {razon}"); continue; }
            if (razon.Length > 0 && existentes.PorRazonSocial.TryGetValue(Normalizar(razon), out var porRazon)) { yaExisten.Add($"{porRazon} {razon}"); continue; }
            if (!vistos.Add(doc.Length > 0 ? doc : Normalizar(razon))) { avisos.Add($"{razon}: estaba repetido en la planilla; va una sola vez."); continue; }

            var c = new ConsultasIaAltaClienteDto
            {
                RazonSocial = razon, Calle = it.Calle, Numero = it.Numero, Localidad = it.Localidad, CodigoPostal = it.CodigoPostal,
                Telefono = it.Telefono, Mail = it.Mail, Contacto = it.Contacto, NumeroDocumento = doc
            };
            string? motivo = null;
            if (doc.Length == 11)
            {
                if (!CuentasComercialesValidator.IsValidCuit(doc)) motivo = $"el CUIT {it.Documento} no es válido";
                else if (tipoCuit is null) motivo = "la base no tiene el tipo de documento CUIT";
                else c.DocumentoTipoCodigo = tipoCuit.Codigo;
            }
            else if (doc.Length is 7 or 8)
            {
                if (tipoDni is null) motivo = "la base no tiene el tipo de documento DNI";
                else c.DocumentoTipoCodigo = tipoDni.Codigo;
            }
            else motivo = doc.Length == 0 ? "no tiene CUIT ni DNI" : $"el documento {it.Documento} no es un CUIT (11 números) ni un DNI (7 u 8)";

            // Dirección o nombre faltante con CUIT válido: el padrón de ARCA, como «Consultar ARCA» en la ficha.
            if (motivo is null && doc.Length == 11 && (c.Calle.Length == 0 || c.Localidad.Length == 0 || c.RazonSocial.Length == 0 || it.CondicionIva.Length == 0)
                && padron is not null && !arcaFallo && consultasArca < MaxConsultasArca)
            {
                consultasArca++;
                try
                {
                    var p = await padron.ConsultarPersonaAsync(doc, ct);
                    if (c.RazonSocial.Length == 0) c.RazonSocial = p.RazonSocial.Trim();
                    if (c.Calle.Length == 0 || c.Localidad.Length == 0)
                    {
                        if (p.Calle.Trim().Length > 0 && p.Localidad.Trim().Length > 0)
                        {
                            (c.Calle, c.Numero, c.Localidad, c.DesdeArca) = (p.Calle.Trim(), string.Empty, p.Localidad.Trim(), true);
                            if (c.CodigoPostal.Length == 0) c.CodigoPostal = p.CodigoPostal.Trim();
                        }
                    }
                    if (it.Provincia.Length == 0 && BuscarOpcion(lookups.Provincias, p.Provincia) is { } provArca) (c.ProvinciaCodigo, c.ProvinciaDescripcion) = (provArca.Codigo, provArca.Descripcion.Trim());
                    if (it.CondicionIva.Length == 0 && BuscarOpcion(lookups.CondicionesIva, p.CondicionIva) is { } ivaArca) { (c.IvaCodigo, c.IvaDescripcion) = (ivaArca.Codigo, ivaArca.Descripcion.Trim()); c.DesdeArca = true; }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Sin ARCA (sin certificado, sin servicio): no se insiste con el resto de la planilla.
                    arcaFallo = true;
                    avisos.Add("No se pudo consultar ARCA para completar direcciones: los clientes sin calle o localidad quedan afuera.");
                }
            }
            if (motivo is null && c.RazonSocial.Length == 0) motivo = "no tiene razón social";
            if (motivo is null && (c.Calle.Length == 0 || c.Localidad.Length == 0))
                motivo = c.Calle.Length == 0 && c.Localidad.Length == 0 ? "le falta la calle y la localidad" : c.Calle.Length == 0 ? "le falta la calle" : "le falta la localidad";
            if (motivo is not null) { rechazos.Add($"{(porChat ? "" : $"fila {it.Fila} ")}({(razon.Length > 0 ? razon : it.Documento)}): {motivo}".TrimStart()); continue; }

            if (c.ProvinciaCodigo.Length == 0)
            {
                var prov = it.Provincia.Length > 0 ? BuscarOpcion(lookups.Provincias, it.Provincia) : null;
                if (it.Provincia.Length > 0 && prov is null) avisos.Add($"{c.RazonSocial}: no encontré la provincia '{it.Provincia}'; queda la de siempre.");
                prov ??= lookups.Provincias.FirstOrDefault(o => o.Codigo.Trim() == "1") ?? lookups.Provincias.FirstOrDefault();
                (c.ProvinciaCodigo, c.ProvinciaDescripcion) = (prov?.Codigo ?? "1", prov?.Descripcion.Trim() ?? "");
            }
            if (c.IvaCodigo.Length == 0)
            {
                var iva = it.CondicionIva.Length > 0 ? BuscarIva(lookups.CondicionesIva, it.CondicionIva) : null;
                if (it.CondicionIva.Length > 0 && iva is null) avisos.Add($"{c.RazonSocial}: no encontré la condición de IVA '{it.CondicionIva}'.");
                // Sin dato: un DNI es consumidor final; con CUIT, la de siempre de la ficha.
                iva ??= doc.Length != 11 ? BuscarIva(lookups.CondicionesIva, "CONSUMIDOR FINAL") : null;
                iva ??= lookups.CondicionesIva.FirstOrDefault(o => o.Codigo.Trim() == "1") ?? lookups.CondicionesIva.FirstOrDefault();
                (c.IvaCodigo, c.IvaDescripcion) = (iva?.Codigo ?? "1", iva?.Descripcion.Trim() ?? "");
            }
            c.RazonSocial = Recortar(c.RazonSocial, 50, avisos, "la razón social");
            c.Calle = Recortar(c.Calle, 50, avisos, $"la calle de {c.RazonSocial}");
            c.Localidad = Recortar(c.Localidad, 50, avisos, $"la localidad de {c.RazonSocial}");
            c.Numero = c.Numero.Length > 6 ? string.Empty : c.Numero;
            c.CodigoPostal = c.CodigoPostal.Length > 10 ? c.CodigoPostal[..10] : c.CodigoPostal;
            c.Telefono = c.Telefono.Length > 50 ? c.Telefono[..50] : c.Telefono;
            c.Mail = c.Mail.Length > 250 ? c.Mail[..250] : c.Mail;
            c.Contacto = c.Contacto.Length > 70 ? c.Contacto[..70] : c.Contacto;
            clientes.Add(c);
        }

        if (sinNombre > 0) avisos.Add(sinNombre == 1 ? "Se salteó un renglón vacío." : $"Se saltearon {sinNombre} renglones vacíos.");
        if (rechazos.Count > 0)
            avisos.Insert(0, $"{rechazos.Count} no se cargan: {string.Join("; ", rechazos.Take(MaxListados))}{(rechazos.Count > MaxListados ? $" y {rechazos.Count - MaxListados} más" : "")}.");
        if (yaExisten.Count > 0)
            avisos.Insert(0, $"{yaExisten.Count} ya existen y no se tocan: {string.Join(", ", yaExisten.Take(MaxListados))}{(yaExisten.Count > MaxListados ? $" y {yaExisten.Count - MaxListados} más" : "")}.");
        var conArca = clientes.Count(c => c.DesdeArca);
        if (conArca > 0) avisos.Add($"{conArca} se completaron con los datos de ARCA.");
        if (consultasArca >= MaxConsultasArca && !arcaFallo) avisos.Add($"Se consultó ARCA para los primeros {MaxConsultasArca}; al resto sin dirección hay que completarlo.");
        return new Armado(clientes, avisos, yaExisten.Count, rechazos.Count);
    }

    /// <summary>Graba los clientes confirmados con el alta de la ficha de Clientes (código siguiente, validaciones, auditoría).</summary>
    public Task<string> EjecutarAsync(List<ConsultasIaAltaClienteDto> clientes, CancellationToken ct = default)
        => EjecutarAsync(CuentaComercialTipo.Cliente, clientes, ct);

    public async Task<string> EjecutarAsync(CuentaComercialTipo tipo, List<ConsultasIaAltaClienteDto> clientes, CancellationToken ct = default)
    {
        if (!await DisponibleAsync(tipo, ct))
            throw new InvalidOperationException($"Tu usuario no tiene acceso a {(tipo == CuentaComercialTipo.Proveedor ? "Proveedores" : "Clientes")}: no se puede hacer la tarea.");
        if (clientes.Count == 0) throw new InvalidOperationException($"La tarea no tiene {Plural(tipo)}.");
        var creados = new List<string>();
        var fallidos = new List<string>();
        foreach (var c in clientes)
        {
            try
            {
                var codigo = await cuentas.GetSuggestedCodigoAsync(tipo, ct);
                await cuentas.SaveAsync(tipo, new CuentaComercialSaveRequest
                {
                    Codigo = codigo,
                    RazonSocial = c.RazonSocial,
                    Calle = c.Calle,
                    Numero = c.Numero,
                    Localidad = c.Localidad,
                    CodigoPostal = c.CodigoPostal,
                    ProvinciaCodigo = c.ProvinciaCodigo,
                    PaisCodigo = "1",
                    DocumentoTipoCodigo = c.DocumentoTipoCodigo,
                    NumeroDocumento = c.NumeroDocumento,
                    IvaCodigo = c.IvaCodigo,
                    CondicionComercialCodigo = "1",
                    Clase = 1,
                    Telefono = c.Telefono,
                    Mail = c.Mail,
                    Contacto = c.Contacto
                }, ct);
                creados.Add(codigo);
            }
            catch (AppValidationException ex)
            {
                fallidos.Add($"{c.RazonSocial}: {string.Join(" ", ex.Validation.Issues.Select(i => i.Message))}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
            {
                fallidos.Add($"{c.RazonSocial}: {(ex is AppUserFacingException u ? u.UserMessage : ex.Message)}");
            }
        }
        var texto = creados.Count == 0 ? $"No se pudo dar de alta ningún {Nombre(tipo)}." : $"Listo: se dieron de alta {creados.Count} {(creados.Count == 1 ? Nombre(tipo) : Plural(tipo))} ({Rango(creados)}).";
        if (fallidos.Count > 0) texto += " No se pudieron grabar: " + string.Join(" ", fallidos.Take(10)) + (fallidos.Count > 10 ? $" (y {fallidos.Count - 10} más)." : "");
        if (creados.Count == 0) throw new InvalidOperationException(texto);
        return texto;
    }

    private static string Rango(IReadOnlyList<string> codigos) => codigos.Count <= 3 ? string.Join(", ", codigos) : $"{codigos[0]} a {codigos[^1]}";

    private static string Recortar(string s, int max, List<string> avisos, string que)
    {
        if (s.Length <= max) return s;
        avisos.Add($"Se acortó {que} a {max} letras.");
        return s[..max].TrimEnd();
    }

    internal static string SoloDigitos(string? s) => new((s ?? string.Empty).Where(char.IsDigit).ToArray());

    internal static string Normalizar(string? s)
    {
        var d = (s ?? string.Empty).Normalize(System.Text.NormalizationForm.FormD);
        var sinTildes = new string(d.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(sinTildes, @"[^A-Za-z0-9]+", " ").Trim().ToUpperInvariant();
    }

    private static string Compacto(string? s) => Normalizar(s).Replace(" ", "", StringComparison.Ordinal);

    /// <summary>La opción cuyo texto coincide (o contiene / está contenido), sin tildes ni mayúsculas.</summary>
    internal static CuentaComercialLookupOptionDto? BuscarOpcion(IEnumerable<CuentaComercialLookupOptionDto> opciones, string? texto)
    {
        // Sin puntos ni espacios: "C.U.I.T." es CUIT, "D.N.I." es DNI (como el alta rápida de proveedores).
        var t = Compacto(texto);
        if (t.Length == 0) return null;
        var lista = opciones.ToList();
        return lista.FirstOrDefault(o => Compacto(o.Descripcion) == t || o.Codigo.Trim().Equals(texto?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? lista.FirstOrDefault(o => Compacto(o.Descripcion) is { Length: > 2 } d && (d.Contains(t, StringComparison.Ordinal) || (t.Length > 3 && t.Contains(d, StringComparison.Ordinal))));
    }

    /// <summary>Condición de IVA con las abreviaturas habituales (RI, MT, CF, EX).</summary>
    internal static CuentaComercialLookupOptionDto? BuscarIva(IEnumerable<CuentaComercialLookupOptionDto> opciones, string? texto)
    {
        var t = Normalizar(texto);
        var clave = t switch
        {
            "RI" or "R I" or "RESP INSC" or "INSCRIPTO" or "RESPONSABLE INSCRIPTO" => "INSCRIPTO",
            "MT" or "MONO" or "MONOTRIBUTO" or "MONOTRIBUTISTA" or "RESPONSABLE MONOTRIBUTO" => "MONOTRIB",
            "CF" or "C F" or "CONS FINAL" or "CONSUMIDOR FINAL" or "FINAL" => "CONSUMIDOR",
            "EX" or "EXENTO" or "IVA EXENTO" => "EXENTO",
            _ => t
        };
        var lista = opciones.ToList();
        // "Inscripto" no tiene que caer en "No inscripto".
        return lista.FirstOrDefault(o => Normalizar(o.Descripcion) == t)
            ?? lista.FirstOrDefault(o => Normalizar(o.Descripcion) is var d && d.Contains(clave, StringComparison.Ordinal) && !(clave == "INSCRIPTO" && d.Contains("NO INSC", StringComparison.Ordinal)))
            ?? BuscarOpcion(lista, texto);
    }
}
