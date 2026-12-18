using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Presupuestos desde el Asistente IA (2026-12-05): "hacele un presupuesto a Fernando López por un sistema de gestión a
/// 100000". La IA solo aporta el cliente, los renglones y si el precio es neto o final; el cliente, los artículos y los
/// precios de lista salen de las mismas búsquedas de Carga directa. No se graba nada: el borrador se abre en Carga directa
/// (presupuesto PR) y el usuario lo revisa y lo graba ahí, con todas sus validaciones.
/// Si el usuario dio un precio y no dijo si es neto o final, no se arma: la IA tiene que preguntarlo (cada empresa trabaja
/// distinto: precios finales, más IVA, monotributo...).
/// </summary>
public interface IConsultasIaPresupuestoService
{
    /// <summary>El usuario puede entrar a Carga directa (permiso + módulo, según el menú).</summary>
    Task<bool> DisponibleAsync(CancellationToken ct = default);
    Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string argumentosJson, CancellationToken ct = default);
}

public sealed class ConsultasIaPresupuestoService(IMenuService menu, ICargaComprobantesService cargas) : IConsultasIaPresupuestoService
{
    public const string Herramienta = "preparar_presupuesto";
    internal const string RutaCargaDirecta = "/ventas/carga-comprobantes/nuevo";
    private const string RutaCargaComprobantes = "/ventas/carga-comprobantes";
    private const int MaxRenglones = 50;
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    public async Task<bool> DisponibleAsync(CancellationToken ct = default)
        => await menu.GetNodeByRouteAsync(RutaCargaDirecta, ct) is not null || await menu.GetNodeByRouteAsync(RutaCargaComprobantes, ct) is not null;

    // ---- definición para OpenAI ---------------------------------------------------------------------------------
    internal static JsonObject Definicion() => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = Herramienta,
            ["description"] = "Deja preparado un presupuesto de venta para que el usuario lo revise y lo grabe en la pantalla de carga. NO lo graba. " +
                              "Usar cuando el usuario pide hacer, armar o preparar un presupuesto (o cotización) para un cliente. " +
                              "Si el usuario dio precios y no aclaró si son netos (más IVA) o finales (con IVA incluido), NO la llames: preguntáselo primero.",
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["cliente"] = new JsonObject { ["type"] = "string", ["description"] = "Nombre, razón social, código o CUIT/DNI del cliente, tal como lo dijo el usuario." },
                    ["precio_tipo"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("neto", "final", "lista"),
                        ["description"] = "'neto' = los precios que dijo el usuario son sin IVA (más IVA); 'final' = con IVA incluido; " +
                                          "'lista' = el usuario no dio precios y se usan los de la lista del cliente. Nunca supongas neto o final: si no lo dijo, preguntá."
                    },
                    ["renglones"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject
                            {
                                ["descripcion"] = new JsonObject { ["type"] = "string", ["description"] = "Artículo o servicio como lo dijo el usuario (o su código)." },
                                ["cantidad"] = new JsonObject { ["type"] = "number", ["description"] = "Cantidad; 1 si no la dijo." },
                                ["precio"] = new JsonObject { ["type"] = new JsonArray("number", "null"), ["description"] = "Precio unitario que dijo el usuario, o null para el de lista." }
                            },
                            ["required"] = new JsonArray("descripcion", "cantidad", "precio"),
                            ["additionalProperties"] = false
                        }
                    },
                    ["observaciones"] = new JsonObject { ["type"] = "string", ["description"] = "Observaciones para el presupuesto (validez, forma de pago...) si el usuario las dio; si no, vacío." }
                },
                ["required"] = new JsonArray("cliente", "precio_tipo", "renglones", "observaciones"),
                ["additionalProperties"] = false
            }
        }
    };

    internal const string ReglasPrompt =
        "- Si el usuario pide hacer, armar o preparar un presupuesto, usá preparar_presupuesto. Vos NO lo grabás: queda listo para que el usuario " +
        "lo abra con el botón 'Abrir en Carga directa', lo revise y lo grabe. Si dio precios y no dijo si son más IVA o finales, preguntáselo antes " +
        "(no lo supongas). Si la herramienta te pide que elijas entre varios clientes o artículos, mostrale las opciones al usuario y preguntale cuál. " +
        "Al terminar, resumí el presupuesto (cliente, renglones, total) y recordale que tiene que revisarlo y grabarlo.";

    // ---- preparar -----------------------------------------------------------------------------------------------
    private sealed record Renglon(string Descripcion, decimal Cantidad, decimal? Precio);

    public async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararAsync(string argumentosJson, CancellationToken ct = default)
    {
        var llamada = new ConsultasIaLlamadaDto { Herramienta = Herramienta, Titulo = "Presupuesto preparado", ArgumentosJson = argumentosJson };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var (paraModelo, presupuesto, avisos, tasas) = await ArmarAsync(argumentosJson, ct);
            if (presupuesto is null)
            {
                llamada.Error = paraModelo;
                return (Json(new { resultado = "falta_dato", indicacion = paraModelo }), llamada);
            }
            Tabla(llamada, presupuesto, tasas);
            llamada.Advertencias.AddRange(avisos);
            llamada.Presupuesto = presupuesto;
            var total = presupuesto.Lineas.Sum(l => Neto(l) * (1 + l.TasaIva / 100m));
            return (Json(new
            {
                resultado = "preparado",
                grabado = false,
                cliente = $"{presupuesto.ClienteNombre} ({presupuesto.Cliente})",
                renglones = presupuesto.Lineas.Select(l => new
                {
                    articulo = l.Articulo.Length == 0 ? "(concepto libre)" : l.Articulo,
                    descripcion = l.Descripcion,
                    cantidad = l.Cantidad,
                    precio_unitario_neto = Math.Round(Neto(l), 2),
                    iva = l.TasaIva,
                    precio = l.PrecioNeto is null ? "de lista" : "indicado por el usuario"
                }),
                total_neto = Math.Round(presupuesto.Lineas.Sum(Neto), 2),
                total_con_iva = Math.Round(total, 2),
                avisos,
                indicacion = "No está grabado. El usuario tiene que abrirlo con 'Abrir en Carga directa', revisarlo y grabarlo. " +
                             "El total con IVA es estimado: la pantalla lo calcula según la condición de IVA del cliente."
            }), llamada);
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException or CargaComprobantesReglaException)
        {
            llamada.Error = ex.Message;
            return (Json(new { resultado = "error", indicacion = ex.Message }), llamada);
        }
        finally { llamada.DuracionMs = (int)sw.ElapsedMilliseconds; }
    }

    private async Task<(string Mensaje, ConsultasIaPresupuestoDto? Presupuesto, List<string> Avisos, bool HayIva)> ArmarAsync(string argumentosJson, CancellationToken ct)
    {
        string cliente, precioTipo, observaciones;
        List<Renglon> renglones;
        try
        {
            var raiz = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentosJson) ? "{}" : argumentosJson).RootElement;
            cliente = Texto(raiz, "cliente");
            precioTipo = Texto(raiz, "precio_tipo").ToLowerInvariant();
            observaciones = Texto(raiz, "observaciones");
            renglones = raiz.TryGetProperty("renglones", out var r) && r.ValueKind == JsonValueKind.Array
                ? r.EnumerateArray().Select(x => new Renglon(Texto(x, "descripcion"),
                    x.TryGetProperty("cantidad", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetDecimal() : 1m,
                    x.TryGetProperty("precio", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null)).ToList()
                : [];
        }
        catch (JsonException) { return ("Los datos del presupuesto llegaron mal armados. Volvé a intentarlo.", null, [], false); }

        if (cliente.Length == 0) return ("Falta el cliente: preguntale al usuario para quién es el presupuesto.", null, [], false);
        renglones = renglones.Where(x => x.Descripcion.Length > 0).ToList();
        if (renglones.Count == 0) return ("Faltan los renglones: preguntale al usuario qué artículos o servicios lleva el presupuesto.", null, [], false);
        if (renglones.Count > MaxRenglones) return ($"Un presupuesto desde el chat admite hasta {MaxRenglones} renglones.", null, [], false);
        if (renglones.Any(x => x.Cantidad <= 0)) return ("Hay renglones con cantidad cero o negativa: preguntale al usuario la cantidad.", null, [], false);
        if (renglones.Any(x => x.Precio is not null) && precioTipo is not ("neto" or "final"))
            return ("El usuario dio precios pero no dijo si son netos (más IVA) o finales (con IVA incluido). Preguntáselo y volvé a llamar.", null, [], false);
        if (renglones.Any(x => x.Precio is < 0)) return ("Hay precios negativos: preguntale al usuario el precio correcto.", null, [], false);

        var contexto = await cargas.GetContextoAsync(ct);
        if (!contexto.TalonariosDirecta.Any(t => t.Tc == "PR"))
            return ("Esta empresa no tiene talonario de presupuestos (PR) para la carga directa. Decile al usuario que lo pida a quien administra el sistema; no se puede armar.", null, [], false);

        // ---- cliente
        var (clienteElegido, mensajeCliente) = await ResolverClienteAsync(cliente, ct);
        if (clienteElegido is null) return (mensajeCliente, null, [], false);

        var avisos = new List<string>();
        var presupuesto = new ConsultasIaPresupuestoDto { Cliente = clienteElegido.Codigo, ClienteNombre = clienteElegido.Descripcion.Trim(), Observaciones = observaciones };
        var directa = new CargaComprobantesDirecta { Tc = "PR", Cliente = clienteElegido.Codigo, UnidadNegocio = contexto.UnidadNegocio };

        // ---- renglones
        foreach (var r in renglones)
        {
            var (articulo, mensaje) = await ResolverArticuloAsync(directa, r, ct);
            if (mensaje is not null) return (mensaje, null, [], false);
            if (articulo is not null)
            {
                decimal? neto = null;
                if (r.Precio is decimal pedido)
                {
                    if (!contexto.PuedeEditarPrecio)
                        avisos.Add($"Tu usuario no puede cambiar precios: «{articulo.Descripcion}» va con el precio de lista.");
                    else
                        neto = precioTipo == "final" && articulo.TasaIva > 0 ? Math.Round(pedido / (1 + articulo.TasaIva / 100m), 2) : pedido;
                }
                presupuesto.Lineas.Add(new()
                {
                    Articulo = articulo.IdArticulo, Descripcion = articulo.Descripcion.Trim(), Cantidad = r.Cantidad,
                    PrecioNeto = neto, PrecioListaNeto = articulo.PrecioUnitarioNeto, TasaIva = articulo.TasaIva
                });
            }
            else
            {
                // Sin artículo: va como "otro concepto" con el texto y el precio que dijo el usuario (alícuota general).
                var tasa = contexto.AlicuotaGeneral;
                var precio = r.Precio!.Value;
                presupuesto.Lineas.Add(new()
                {
                    Descripcion = Capitalizar(r.Descripcion), Cantidad = r.Cantidad, TasaIva = tasa,
                    PrecioNeto = precioTipo == "final" && tasa > 0 ? Math.Round(precio / (1 + tasa / 100m), 2) : precio
                });
                avisos.Add($"«{Capitalizar(r.Descripcion)}» no es un artículo del sistema: va como concepto libre.");
            }
        }
        if (precioTipo == "final") avisos.Add("Los precios que diste son finales: se pasaron a neto (sin IVA) para cargarlos.");
        return ("", presupuesto, avisos, presupuesto.Lineas.Any(l => l.TasaIva > 0));
    }

    private async Task<(CargaComprobantesOpcionFiltro? Cliente, string Mensaje)> ResolverClienteAsync(string texto, CancellationToken ct)
    {
        var palabras = Palabras(texto);
        // La búsqueda trae también las cuentas bloqueadas (marcadas, como Alfa): para un presupuesto no sirven.
        static bool Usable(CargaComprobantesOpcionFiltro c) => c.Grupo != CargaComprobantesService.ClienteBloqueadoMarca;
        var encontrados = (await cargas.BuscarClientesDirectaAsync(texto, ct)).Where(Usable).ToList();
        if (encontrados.Count == 0 && palabras.Count > 1)
            // "Fernando López" contra "LOPEZ FERNANDO": se busca por la palabra más larga y se exige que estén todas.
            encontrados = (await cargas.BuscarClientesDirectaAsync(palabras.OrderByDescending(p => p.Length).First(), ct))
                .Where(c => Usable(c) && TieneTodas(c.Codigo + " " + c.Descripcion, palabras)).ToList();
        if (encontrados.Count == 0)
            return (null, $"No encontré ningún cliente que coincida con «{texto}». Preguntale al usuario el nombre como está cargado, el código o el CUIT/DNI.");
        if (encontrados.Count == 1) return (encontrados[0], "");
        var exactos = encontrados.Where(c => string.Equals(c.Codigo.Trim(), texto.Trim(), StringComparison.OrdinalIgnoreCase)
                                             || MismasPalabras(c.Descripcion, palabras)).ToList();
        if (exactos.Count == 1) return (exactos[0], "");
        var opciones = string.Join("; ", encontrados.Take(10).Select(c => $"{c.Descripcion.Trim()} (código {c.Codigo.Trim()})"));
        return (null, $"Hay varios clientes que coinciden con «{texto}»: {opciones}{(encontrados.Count > 10 ? "; y más" : "")}. " +
                      "Mostráselos al usuario y preguntale cuál; después llamá de nuevo con el código.");
    }

    private async Task<(CrmCotizacionArticuloDto? Articulo, string? Mensaje)> ResolverArticuloAsync(CargaComprobantesDirecta directa, Renglon r, CancellationToken ct)
    {
        CrmCotizacionArticuloDto? porCodigo = null;
        if (!r.Descripcion.Contains(' '))
            try { porCodigo = await cargas.GetArticuloPorCodigoDirectaAsync(directa, r.Descripcion, ct); }
            catch (CargaComprobantesReglaException ex) { return (null, $"«{r.Descripcion}»: {ex.Message} Avisale al usuario."); }
        if (porCodigo is not null) return (porCodigo, null);

        var palabras = Palabras(r.Descripcion);
        var encontrados = (await cargas.BuscarArticulosDirectaAsync(directa, r.Descripcion, ct)).ToList();
        if (encontrados.Count == 0 && palabras.Count > 1)
            encontrados = (await cargas.BuscarArticulosDirectaAsync(directa, palabras.OrderByDescending(p => p.Length).First(), ct)).ToList();
        encontrados = encontrados.Where(a => TieneTodas(a.Codigo + " " + a.Descripcion, palabras)).ToList();

        if (encontrados.Count == 1) return (encontrados[0], null);
        var exactos = encontrados.Where(a => MismasPalabras(a.Descripcion, palabras)).ToList();
        if (exactos.Count == 1) return (exactos[0], null);
        if (encontrados.Count == 0)
            return r.Precio is null
                ? (null, $"«{r.Descripcion}» no es un artículo del sistema y no tiene precio. Preguntale al usuario el precio para cargarlo como concepto libre (o el código del artículo).")
                : (null, null);
        var opciones = string.Join("; ", encontrados.Take(8).Select(a => $"{a.Descripcion.Trim()} (código {a.Codigo.Trim()}, {a.PrecioUnitarioNeto.ToString("$ #,##0.00", Ar)} + IVA)"));
        return (null, $"«{r.Descripcion}» coincide con varios artículos: {opciones}{(encontrados.Count > 8 ? "; y más" : "")}. " +
                      "Preguntale al usuario cuál (o si va como concepto libre con su precio) y llamá de nuevo con el código.");
    }

    // ---- pantalla -----------------------------------------------------------------------------------------------
    private static void Tabla(ConsultasIaLlamadaDto llamada, ConsultasIaPresupuestoDto p, bool hayIva)
    {
        llamada.Columnas = hayIva
            ? ["Código", "Descripción", "Cantidad", "Precio unitario neto", "IVA %", "Subtotal neto", "Total con IVA"]
            : ["Código", "Descripción", "Cantidad", "Precio unitario", "Subtotal"];
        foreach (var l in p.Lineas)
        {
            var neto = Math.Round(Neto(l), 2);
            var sub = Math.Round(neto * l.Cantidad, 2);
            llamada.Filas.Add(hayIva
                ? [l.Articulo.Length == 0 ? "Concepto" : l.Articulo, l.Descripcion, l.Cantidad, neto, l.TasaIva, sub, Math.Round(sub * (1 + l.TasaIva / 100m), 2)]
                : [l.Articulo.Length == 0 ? "Concepto" : l.Articulo, l.Descripcion, l.Cantidad, neto, sub]);
        }
        var totalNeto = Math.Round(p.Lineas.Sum(l => Math.Round(Neto(l), 2) * l.Cantidad), 2);
        var totalIva = Math.Round(p.Lineas.Sum(l => Math.Round(Neto(l), 2) * l.Cantidad * l.TasaIva / 100m), 2);
        llamada.Totales = hayIva
            ? new() { ["Subtotal neto"] = totalNeto, ["Total con IVA"] = totalNeto + totalIva }
            : new() { ["Subtotal"] = totalNeto };
        llamada.Criterio = $"Presupuesto para {p.ClienteNombre} ({p.Cliente}). Todavía no está grabado: abrilo en Carga directa, revisalo y grabalo." +
                           (hayIva ? " El IVA es estimado; la pantalla lo calcula según la condición del cliente." : "");
    }

    private static decimal Neto(ConsultasIaPresupuestoLineaDto l) => l.PrecioNeto ?? l.PrecioListaNeto;

    // ---- texto --------------------------------------------------------------------------------------------------
    private static string Texto(JsonElement e, string nombre)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    private static string Normalizar(string s) => CompraArticuloTexto.SinAcentos(s).ToUpperInvariant();

    internal static List<string> Palabras(string s)
        => Normalizar(s).Split([' ', ',', '.', '-', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length >= 2).Distinct().ToList();

    internal static bool TieneTodas(string texto, IReadOnlyList<string> palabras)
    {
        var n = Normalizar(texto);
        return palabras.All(p => n.Contains(p, StringComparison.Ordinal));
    }

    internal static bool MismasPalabras(string texto, IReadOnlyList<string> palabras)
        => Palabras(texto).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(palabras.OrderBy(x => x, StringComparer.Ordinal));

    private static string Capitalizar(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Ar) + s[1..];

    private static readonly JsonSerializerOptions Opciones = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string Json(object o) => JsonSerializer.Serialize(o, Opciones);
}

/// <summary>
/// Pasa lo que preparó Asistente IA (un presupuesto, un archivo leído) a la pantalla que lo termina, sin tocar lo que esa
/// pantalla guarda en el navegador: un código válido 30 minutos y solo para el mismo usuario y base.
/// </summary>
public sealed class ConsultasIaTraspasos
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(30);
    private const int MaxPendientes = 200;
    private readonly ConcurrentDictionary<Guid, (int? Base, string Usuario, object Dato, DateTime Vence)> _pendientes = new();

    public Guid Guardar<T>(int? idBase, string usuario, T dato) where T : class
    {
        var ahora = DateTime.UtcNow;
        foreach (var (k, v) in _pendientes)
            if (v.Vence < ahora) _pendientes.TryRemove(k, out _);
        // Tope de memoria (los archivos pesan): se descartan los más viejos.
        foreach (var k in _pendientes.OrderBy(x => x.Value.Vence).Take(Math.Max(0, _pendientes.Count - MaxPendientes + 1)).Select(x => x.Key).ToList())
            _pendientes.TryRemove(k, out _);
        var id = Guid.NewGuid();
        _pendientes[id] = (idBase, usuario.Trim(), dato, ahora.Add(Vigencia));
        return id;
    }

    /// <summary>Lo toma y lo borra (un solo uso).</summary>
    public T? Tomar<T>(Guid id, int? idBase, string usuario) where T : class
        => _pendientes.TryRemove(id, out var p) && Valido(p, idBase, usuario) ? p.Dato as T : null;

    /// <summary>Lo lee sin borrarlo: para pantallas que pueden inicializarse dos veces (prerender) o recargarse.</summary>
    public T? Ver<T>(Guid id, int? idBase, string usuario) where T : class
        => _pendientes.TryGetValue(id, out var p) && Valido(p, idBase, usuario) ? p.Dato as T : null;

    private static bool Valido((int? Base, string Usuario, object Dato, DateTime Vence) p, int? idBase, string usuario)
        => p.Vence >= DateTime.UtcNow && p.Base == idBase && string.Equals(p.Usuario, usuario.Trim(), StringComparison.OrdinalIgnoreCase);
}
