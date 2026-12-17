using System.Text.Json.Nodes;
using AlfaCore.Common;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Precios y costos puntuales (2026-12-15): "la coca ahora sale 2500" o una lista de precios en una planilla. A diferencia del
/// cambio por porcentaje, cada artículo trae su valor. Se busca cada artículo (código, código de barras o descripción exacta;
/// por chat también por palabras si hay uno solo), se arma la vista previa con lo que cambia y se graba al confirmar con la
/// acción por lote "valores" de Artículos (borrador de precios, política de precios y cascada de fórmulas incluidos).
/// </summary>
public sealed partial class ConsultasIaTareasService
{
    public const string PreciosArticulos = "preparar_precios_articulos";
    public const string PreciosPlanilla = "preparar_precios_planilla";
    internal const int MaxPreciosChat = 100;
    /// <summary>Un precio que se multiplica (o divide) por más que esto suele ser una columna equivocada: se avisa.</summary>
    internal const decimal SaltoSospechoso = 2m;

    private static JsonObject DefinicionPreciosArticulos() => Funcion(PreciosArticulos,
        $"Prepara el cambio del precio de venta y/o del costo de artículos puntuales con el valor nuevo de cada uno (hasta {MaxPreciosChat}). " +
        "NO graba: arma la vista previa y el usuario confirma. Usar cuando el usuario dice cuánto pasa a valer un artículo " +
        "('la coca de 2,25 ahora sale 2500', 'poné el costo del aceite en 1800'). Para subir o bajar un porcentaje usá preparar_cambio_precios.",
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
                        ["articulo"] = Texto("Código, código de barras o descripción del artículo, como lo dijo el usuario."),
                        ["precio"] = Numero("Precio de venta nuevo, o 0 si no cambia."),
                        ["costo"] = Numero("Costo nuevo, o 0 si no cambia.")
                    },
                    ["required"] = new JsonArray("articulo", "precio", "costo"),
                    ["additionalProperties"] = false
                }
            }
        }, "articulos");

    private static JsonObject DefinicionPreciosPlanilla() => Funcion(PreciosPlanilla,
        "Prepara la actualización de precios y/o costos de los artículos que YA EXISTEN, con TODAS las filas de la planilla que adjuntó el usuario " +
        "(una lista de precios). NO graba: arma la vista previa y el usuario confirma. Indicá el título exacto de cada columna, o vacío si no la trae. " +
        "Usar cuando el usuario adjunta una planilla y pide actualizar, cambiar o cargar los precios o costos. Para dar de alta artículos nuevos es preparar_alta_articulos_planilla.",
        new JsonObject
        {
            ["columna_codigo"] = Texto("Columna con el código del artículo, o vacío."),
            ["columna_codigo_barra"] = Texto("Columna con el código de barras (EAN), o vacío."),
            ["columna_descripcion"] = Texto("Columna con la descripción, o vacío. Se usa para encontrar el artículo si no hay código."),
            ["columna_precio"] = Texto("Columna con el precio de venta nuevo, o vacío."),
            ["columna_costo"] = Texto("Columna con el costo nuevo, o vacío.")
        }, "columna_codigo", "columna_codigo_barra", "columna_descripcion", "columna_precio", "columna_costo");

    internal const string ReglasPromptValores =
        "- Si el usuario dice cuánto pasa a valer uno o varios artículos, usá preparar_precios_articulos con el valor nuevo de cada uno. " +
        "Si adjuntó una lista de precios y pide actualizarlos, usá preparar_precios_planilla (solo cambia artículos que ya existen; los que no están se listan aparte). " +
        "Si no queda claro si el valor es el precio de venta o el costo, preguntá. Si la herramienta encuentra varios artículos parecidos, mostrale las opciones y preguntá cuál.";

    /// <summary>Un renglón pedido: cómo se identifica el artículo y los valores nuevos (0 = no cambia).</summary>
    internal sealed record ValorPedido(int Fila, string Codigo, string Barra, string Descripcion, decimal Precio, decimal Costo);

    /// <summary>Artículo de la base con lo necesario para encontrarlo y mostrar sus valores actuales.</summary>
    internal sealed record ArticuloValor(string Codigo, string Descripcion, string Barra, decimal Costo, decimal Precio);

    /// <summary>Índice de los artículos de la base (se lee una vez por planilla).</summary>
    internal sealed class IndiceValores
    {
        private readonly Dictionary<string, ArticuloValor> _codigo = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ArticuloValor> _barra = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<ArticuloValor>> _descripcion = new(StringComparer.Ordinal);
        public IReadOnlyCollection<ArticuloValor> Todos => _codigo.Values;

        public void Agregar(ArticuloValor a)
        {
            if (a.Codigo.Length == 0 || !_codigo.TryAdd(a.Codigo, a)) return;
            if (a.Barra.Length > 0) _barra.TryAdd(a.Barra, a);
            var d = Normalizar(a.Descripcion);
            if (d.Length == 0) return;
            if (!_descripcion.TryGetValue(d, out var l)) _descripcion[d] = l = [];
            l.Add(a);
        }

        /// <summary>Código, código de barras o descripción exacta. Si la descripción la comparten varios, no elige.</summary>
        public (ArticuloValor? Articulo, int Iguales) Buscar(string codigo, string barra, string descripcion)
        {
            codigo = codigo.Trim(); barra = barra.Trim();
            if (codigo.Length > 0 && _codigo.TryGetValue(codigo, out var porCodigo)) return (porCodigo, 1);
            if (codigo.Length > 0 && _barra.TryGetValue(codigo, out var codigoEsBarra)) return (codigoEsBarra, 1);
            if (barra.Length > 0 && _barra.TryGetValue(barra, out var porBarra)) return (porBarra, 1);
            if (barra.Length > 0 && _codigo.TryGetValue(barra, out var barraEsCodigo)) return (barraEsCodigo, 1);
            if (Normalizar(descripcion) is { Length: > 0 } d && _descripcion.TryGetValue(d, out var l))
                return l.Count == 1 ? (l[0], 1) : (null, l.Count);
            return (null, 0);
        }
    }

    internal sealed record ValoresArmados(List<ArticuloLoteValor> Valores, List<List<object?>> Filas, bool ConCosto, List<string> Avisos);

    /// <summary>Arma la vista previa: qué artículos cambian, de cuánto a cuánto, y qué no se encontró. Sin base de datos (testeable).</summary>
    internal static ValoresArmados ArmarValores(IReadOnlyList<ValorPedido> pedidos, IndiceValores indice, bool veCostos, bool retail,
        Func<ValorPedido, (ArticuloValor? Articulo, string? Problema)>? buscarMas = null)
    {
        var valores = new List<ArticuloLoteValor>();
        var filas = new List<List<object?>>();
        var avisos = new List<string>();
        var noEncontrados = new List<string>();
        var varios = new List<string>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int iguales = 0, sinValor = 0, costosIgnorados = 0, preciosIgnorados = 0, bajan = 0, debajoCosto = 0, repetidos = 0;
        var saltos = new List<string>();

        foreach (var p in pedidos)
        {
            var precio = p.Precio > 0 && !retail ? Math.Round(p.Precio, 2, MidpointRounding.AwayFromZero) : (decimal?)null;
            var costo = p.Costo > 0 && veCostos ? Math.Round(p.Costo, 4, MidpointRounding.AwayFromZero) : (decimal?)null;
            if (p.Precio > 0 && retail) preciosIgnorados++;
            if (p.Costo > 0 && !veCostos) costosIgnorados++;
            var nombre = FirstNonEmpty(p.Descripcion, p.Codigo, p.Barra);
            if (nombre.Length == 0 && precio is null && costo is null) continue;
            if (precio is null && costo is null) { sinValor++; continue; }

            var (art, cuantos) = indice.Buscar(p.Codigo, p.Barra, p.Descripcion);
            string? problema = null;
            if (art is null && buscarMas is not null) (art, problema) = buscarMas(p);
            if (art is null)
            {
                if (problema is not null) varios.Add(problema);
                else if (cuantos > 1) varios.Add($"«{nombre}» ({cuantos} artículos con esa descripción)");
                else noEncontrados.Add(p.Fila > 0 ? $"fila {p.Fila} ({nombre})" : $"«{nombre}»");
                continue;
            }
            if (!vistos.Add(art.Codigo)) { repetidos++; continue; }

            var cambiaPrecio = precio is { } pr && pr != Math.Round(art.Precio, 2);
            var cambiaCosto = costo is { } co && co != Math.Round(art.Costo, 4);
            if (!cambiaPrecio && !cambiaCosto) { iguales++; continue; }

            var precioNuevo = cambiaPrecio ? precio!.Value : art.Precio;
            var costoNuevo = cambiaCosto ? costo!.Value : art.Costo;
            if (cambiaPrecio && art.Precio > 0)
            {
                if (precioNuevo < art.Precio) bajan++;
                if (precioNuevo >= art.Precio * SaltoSospechoso || precioNuevo * SaltoSospechoso <= art.Precio)
                    saltos.Add($"{art.Codigo} {art.Descripcion} ({Num(art.Precio)} → {Num(precioNuevo)})");
            }
            if (veCostos && costoNuevo > 0 && precioNuevo > 0 && precioNuevo < costoNuevo) debajoCosto++;

            valores.Add(new ArticuloLoteValor { Codigo = art.Codigo, Precio = cambiaPrecio ? precio : null, Costo = cambiaCosto ? costo : null });
            filas.Add([art.Codigo, art.Descripcion, art.Costo, costoNuevo, art.Precio, precioNuevo]);
        }

        var conCosto = veCostos && valores.Any(v => v.Costo is not null);
        if (!conCosto) filas = filas.Select(f => new List<object?> { f[0], f[1], f[4], f[5] }).ToList();

        if (noEncontrados.Count > 0)
            avisos.Add($"{noEncontrados.Count} no se encontraron en Artículos y no se tocan: {Lista(noEncontrados)}. Si son nuevos, se dan de alta aparte.");
        if (varios.Count > 0) avisos.Add($"{varios.Count} con más de un artículo posible, no se tocan: {Lista(varios)}.");
        if (saltos.Count > 0) avisos.Add($"Revisá: {saltos.Count} precio(s) cambian a más del doble o a menos de la mitad (¿la columna es la correcta?): {Lista(saltos)}.");
        if (bajan > 0) avisos.Add($"{bajan} artículo(s) bajan de precio.");
        if (debajoCosto > 0) avisos.Add($"{debajoCosto} artículo(s) quedan con precio de venta menor que el costo.");
        if (iguales > 0) avisos.Add($"{iguales} ya tienen ese valor: no cambian.");
        if (repetidos > 0) avisos.Add($"{repetidos} renglón(es) repetían un artículo: va el primero.");
        if (sinValor > 0) avisos.Add($"{sinValor} renglón(es) sin precio ni costo: se saltean.");
        if (costosIgnorados > 0) avisos.Add("Tu usuario no tiene permiso para ver costos: solo se cambian los precios de venta.");
        if (preciosIgnorados > 0) avisos.Add("Esta base trabaja en modo Retail: los precios de venta se cambian en Listas de precios; acá solo va el costo.");
        return new ValoresArmados(valores, filas, conCosto, avisos);
    }

    private static string FirstNonEmpty(params string[] v) => v.Select(x => (x ?? string.Empty).Trim()).FirstOrDefault(x => x.Length > 0) ?? string.Empty;

    private static string Lista(List<string> items) =>
        string.Join("; ", items.Take(8)) + (items.Count > 8 ? $" y {items.Count - 8} más" : "");

    public async Task<(string ParaModelo, ConsultasIaLlamadaDto Llamada)> PrepararPreciosDesdePlanillaAsync(ConsultasIaPlanilla planilla, string argumentosJson,
        bool veCostos, CancellationToken ct = default)
    {
        var llamada = new ConsultasIaLlamadaDto { Herramienta = PreciosPlanilla, ArgumentosJson = argumentosJson, Titulo = $"Precios desde {planilla.Nombre}" };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var a = Args.Leer(argumentosJson);
            var (pedidos, error) = PedidosDePlanilla(planilla, a.Texto("columna_codigo"), a.Texto("columna_codigo_barra"), a.Texto("columna_descripcion"),
                a.Texto("columna_precio"), a.Texto("columna_costo"));
            if (error is not null) throw new InvalidOperationException(error);
            var r = await PrepararValoresAsync(llamada, pedidos, veCostos, porChat: false, ct);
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

    internal static (List<ValorPedido> Pedidos, string? Error) PedidosDePlanilla(ConsultasIaPlanilla planilla, string columnaCodigo, string columnaBarra,
        string columnaDescripcion, string columnaPrecio, string columnaCosto)
    {
        int cod = planilla.Indice(columnaCodigo), barra = planilla.Indice(columnaBarra), desc = planilla.Indice(columnaDescripcion),
            precio = planilla.Indice(columnaPrecio), costo = planilla.Indice(columnaCosto);
        var columnas = string.Join(", ", planilla.Columnas);
        if (cod < 0 && barra < 0 && desc < 0)
            return ([], $"Para encontrar cada artículo hace falta la columna del código, del código de barras o de la descripción. Las columnas son: {columnas}.");
        if (precio < 0 && costo < 0)
            return ([], $"Falta la columna del precio o del costo. Las columnas son: {columnas}. Preguntale al usuario cuál es.");
        return (planilla.Filas.Select((f, i) => new ValorPedido(i + 1,
            ConsultasIaPlanilla.Valor(f, cod).Trim(), ConsultasIaPlanilla.Valor(f, barra).Trim(), ConsultasIaPlanilla.Valor(f, desc).Trim(),
            ConsultasIaPlanilla.Numero(ConsultasIaPlanilla.Valor(f, precio)), ConsultasIaPlanilla.Numero(ConsultasIaPlanilla.Valor(f, costo)))).ToList(), null);
    }

    private async Task<(string, ConsultasIaLlamadaDto)> PrepararPreciosArticulosAsync(ConsultasIaLlamadaDto llamada, Args args, bool veCostos, CancellationToken ct)
    {
        llamada.Titulo = "Precios preparados";
        var pedidos = args.Objetos("articulos").Take(MaxPreciosChat + 1)
            .Select(o => new ValorPedido(0, o.Texto("articulo"), string.Empty, o.Texto("articulo"), o.Numero("precio"), o.Numero("costo"))).ToList();
        if (pedidos.Count == 0) throw new InvalidOperationException("Falta decir qué artículos y cuánto pasan a valer.");
        if (pedidos.Count > MaxPreciosChat) throw new InvalidOperationException($"Por chat van hasta {MaxPreciosChat} artículos: para más, que adjunte una planilla.");
        return await PrepararValoresAsync(llamada, pedidos, veCostos, porChat: true, ct);
    }

    private async Task<(string, ConsultasIaLlamadaDto)> PrepararValoresAsync(ConsultasIaLlamadaDto llamada, List<ValorPedido> pedidos, bool veCostos,
        bool porChat, CancellationToken ct)
    {
        var lookups = await articulos.GetLookupDataAsync(ct);
        var indice = await LeerIndiceValoresAsync(lookups.ClasePrecioVenta, ct);
        // Por chat el artículo viene con palabras ("la coca de 2,25"): si no está exacto, se busca como en Artículos y vale si hay uno solo.
        var busquedas = new Dictionary<ValorPedido, (ArticuloValor?, string?)>();
        if (porChat)
            foreach (var p in pedidos.Where(p => indice.Buscar(p.Codigo, p.Barra, p.Descripcion).Articulo is null))
                busquedas[p] = await BuscarPorPalabrasAsync(p.Descripcion, indice, ct);
        var r = ArmarValores(pedidos, indice, veCostos, lookups.ModoRetail, porChat ? p => busquedas.TryGetValue(p, out var b) ? b : (null, null) : null);
        llamada.Advertencias.AddRange(r.Avisos);
        if (r.Valores.Count == 0)
            throw new InvalidOperationException("No queda ningún artículo para cambiar. " + string.Join(" ", r.Avisos));

        llamada.Columnas = r.ConCosto
            ? ["Código", "Descripción", "Costo actual", "Costo nuevo", "Precio actual", "Precio nuevo"]
            : ["Código", "Descripción", "Precio actual", "Precio nuevo"];
        llamada.Filas = r.Filas;
        var cambianPrecio = r.Valores.Count(v => v.Precio is not null);
        var cambianCosto = r.Valores.Count(v => v.Costo is not null);
        var que = (cambianPrecio > 0, cambianCosto > 0) switch
        {
            (true, true) => "el precio o el costo",
            (false, true) => "el costo",
            _ => "el precio"
        };
        var resumen = $"Cambiar {que} de {r.Valores.Count} artículo(s).";
        llamada.Criterio = resumen + (cambianPrecio > 0 ? " El precio va a la lista de venta; si la base usa el borrador de precios, queda ahí hasta que lo apliquen." : "");
        llamada.Tarea = new ConsultasIaTareaDto
        {
            Tipo = ConsultasIaTareaDto.TipoPrecios,
            Resumen = resumen,
            Precios = new ArticuloLoteRequest
            {
                Accion = ArticuloLoteAcciones.Valores,
                Codigos = r.Valores.Select(v => v.Codigo).ToList(),
                Valores = r.Valores
            }
        };
        return (Json(new
        {
            resultado = "preparado",
            hecho = false,
            resumen,
            articulos = r.Valores.Count,
            ejemplos = r.Filas.Take(15),
            advertencias = llamada.Advertencias,
            indicacion = "No se cambió nada. El usuario tiene que revisar la vista previa y tocar 'Confirmar'."
        }), llamada);
    }

    /// <summary>Búsqueda por palabras (la de la pantalla de Artículos, solo activos). Vale si queda uno solo.</summary>
    private async Task<(ArticuloValor?, string?)> BuscarPorPalabrasAsync(string texto, IndiceValores indice, CancellationToken ct)
    {
        if (texto.Trim().Length < 2) return (null, null);
        var encontrados = await BuscarTodosAsync(new ArticuloFilters { Texto = texto.Trim() }, 11, ct);
        if (encontrados.Count == 1)
        {
            var a = encontrados[0];
            return (indice.Buscar(a.Codigo, string.Empty, string.Empty).Articulo, null);
        }
        return encontrados.Count == 0 ? (null, null)
            : (null, $"«{texto}»: {string.Join(", ", encontrados.Take(6).Select(a => $"{a.Codigo.Trim()} {a.Descripcion.Trim()}"))}{(encontrados.Count > 6 ? "…" : "")}");
    }

    private async Task<IndiceValores> LeerIndiceValoresAsync(int claseVenta, CancellationToken ct)
    {
        var indice = new IndiceValores();
        if (sesion?.GetConnectionString() is not { Length: > 0 } cs) return indice;
        var clase = claseVenta is >= 1 and <= 8 ? claseVenta : 1;
        await using var cn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await cn.OpenAsync(ct);
        var filas = await Dapper.SqlMapper.QueryAsync<(string Codigo, string Descripcion, string Barra, decimal Costo, decimal Precio)>(cn, new Dapper.CommandDefinition($"""
            SELECT LTRIM(RTRIM(IDARTICULO)), ISNULL(LTRIM(RTRIM(DESCRIPCION)), ''), ISNULL(LTRIM(RTRIM(CODIGOBARRA)), ''),
                CAST(ISNULL(COSTO, 0) AS decimal(18, 4)), CAST(ISNULL(PRECIO{clase}, 0) AS decimal(18, 4))
            FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IS NOT NULL;
            """, cancellationToken: ct, commandTimeout: 60));
        foreach (var f in filas) indice.Agregar(new ArticuloValor(f.Codigo, f.Descripcion, f.Barra, f.Costo, f.Precio));
        return indice;
    }
}
