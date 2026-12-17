using System.ComponentModel;
using AlfaCore.Dir.Infra;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>
/// Stock de solo lectura, como Stock &gt; Reportes de Stock de Alfa Gestion: saldos (actuales o a una fecha, por deposito/rubro),
/// stock valorizado, ficha de stock de un articulo, mercaderia sin salidas y dias de cobertura. Requiere la actualizacion
/// 2026-12-10-003 (dir.vw_StockMovimientos). El stock sale de sumar los movimientos (mas rapido que dir.vw_Stock) y los datos
/// del articulo de dir.vw_Articulos. SQL parametrizado; lo interpolado sale de listas cerradas.
/// </summary>
[McpServerToolType]
public sealed class StockTools(ToolRunner runner, SqlExecutor sql)
{
    private static string[] Mostrar => ["distinto_cero", "positivos", "negativos", "todos"];
    private static string[] AgruparSaldos => ["articulo", "articulo_deposito", "deposito", "rubro"];
    private static string[] AgruparValorizado => ["rubro", "deposito", "articulo"];
    private static string[] Valores => ["costo", "precio1", "precio2", "precio3"];

    // Salida = egreso por venta o consumo: no cuentan las transferencias entre depositos ni los ajustes de inventario.
    private const string EsSalida = "m.Cantidad < 0 AND m.Tc <> N'TR' AND m.Tc <> N'SI' AND m.Tc NOT LIKE N'AJ%'";
    private const string CriterioSalida = "Salidas = egresos de stock por ventas, remitos y consumos (no cuentan transferencias entre depósitos ni ajustes de inventario).";
    private const string CriterioUnidad = "Cantidades en la unidad base de cada artículo (sumar unidades de artículos distintos solo es orientativo).";

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "stock_saldos", Title = "Saldos de stock", ReadOnly = true, Idempotent = true)]
    [Description("Stock de los artículos, actual o a una fecha, total o por depósito. Usarla para '¿cuánto stock tengo de X?', 'stock por depósito', " +
                 "'¿qué artículos tienen stock negativo?', 'stock del rubro golosinas', 'stock al 31/10'. Filtra por texto del artículo, rubro y depósito. " +
                 "agrupar_por: articulo (por defecto), articulo_deposito, deposito o rubro (cantidad de artículos y unidades por grupo).")]
    public Task<ToolResponse> StockSaldos(
        [Description("Opcional: palabras del nombre o código del artículo (todas deben aparecer).")] string? buscar = null,
        [Description("Opcional: parte del nombre o código del rubro.")] string? rubro = null,
        [Description("Opcional: código o parte del nombre del depósito.")] string? deposito = null,
        [Description("Opcional: stock a esta fecha inclusive, AAAA-MM-DD. Sin fecha = stock actual.")] string? fecha = null,
        [Description("distinto_cero (por defecto), positivos, negativos o todos.")] string? mostrar = null,
        [Description("articulo (por defecto), articulo_deposito, deposito o rubro.")] string? agrupar_por = null,
        [Description("true = incluir artículos suspendidos. Por defecto false.")] bool? incluir_suspendidos = null,
        [Description("Cuántas filas devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("stock_saldos", new { buscar, rubro, deposito, fecha, mostrar, agrupar_por, incluir_suspendidos, top }, async cfg =>
        {
            var ver = Parametros.Opcion(mostrar, "mostrar", Mostrar, "distinto_cero");
            var grupo = Parametros.Opcion(agrupar_por, "agrupar_por", AgruparSaldos, "articulo");
            var r = new ToolResponse();
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1 };
            var porDeposito = grupo is "articulo_deposito" or "deposito";
            var mov = FiltroMovimientos(p, deposito, fecha);
            var art = FiltroArticulos(p, buscar, rubro, incluir_suspendidos == true);
            var cond = ver switch { "positivos" => "s.Stock > 0", "negativos" => "s.Stock < 0", "todos" => "1 = 1", _ => "s.Stock <> 0" };
            var desde = $"FROM ({Agregado(porDeposito, mov)}) s JOIN dir.vw_Articulos a ON a.ArticuloCodigo = s.ArticuloCodigo WHERE {art} AND {cond}";
            r.Criterio = (p.TryGetValue("Hasta", out var h) && h is DateTime hasta ? $"Stock al {hasta.AddDays(-1):dd/MM/yyyy}" : "Stock actual") +
                         " = suma de los movimientos de stock no anulados. " + CriterioUnidad;

            string consulta = grupo switch
            {
                "deposito" or "rubro" => $"""
                    SELECT TOP (@Max) {(grupo == "deposito" ? "s.DepositoCodigo AS DepositoCodigo, MAX(s.DepositoNombre) AS Deposito" : "a.RubroCodigo AS RubroCodigo, MAX(a.RubroNombre) AS Rubro")},
                           COUNT(*) AS Articulos, SUM(CASE WHEN s.Stock > 0 THEN 1 ELSE 0 END) AS ArticulosConStock,
                           SUM(CASE WHEN s.Stock < 0 THEN 1 ELSE 0 END) AS ArticulosNegativos,
                           CAST(SUM(CASE WHEN s.Stock > 0 THEN s.Stock ELSE 0 END) AS decimal(18,2)) AS UnidadesPositivas
                    {desde}
                    GROUP BY {(grupo == "deposito" ? "s.DepositoCodigo" : "a.RubroCodigo")}
                    ORDER BY UnidadesPositivas DESC
                    """,
                _ => $"""
                    SELECT TOP (@Max) a.ArticuloCodigo, a.Descripcion, a.RubroNombre AS Rubro, a.Unidad,
                           {(porDeposito ? "s.DepositoCodigo, s.DepositoNombre AS Deposito," : "")}
                           CAST(s.Stock AS decimal(18,2)) AS Stock, a.PuntoPedido
                    {desde}
                    ORDER BY {(ver == "negativos" ? "s.Stock" : "s.Stock DESC")}, a.Descripcion
                    """
            };
            var res = await sql.QueryAsync(cfg, consulta, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            var tot = (await sql.QueryAsync(cfg, $"""
                SELECT COUNT(*) AS Filas, SUM(CASE WHEN s.Stock > 0 THEN 1 ELSE 0 END) AS ConStock, SUM(CASE WHEN s.Stock < 0 THEN 1 ELSE 0 END) AS Negativos,
                       CAST(ISNULL(SUM(CASE WHEN s.Stock > 0 THEN s.Stock ELSE 0 END), 0) AS decimal(18,2)) AS UnidadesPositivas,
                       CAST(ISNULL(SUM(CASE WHEN s.Stock < 0 THEN s.Stock ELSE 0 END), 0) AS decimal(18,2)) AS UnidadesNegativas
                {desde}
                """, p, ct, maxFilas: 1)).Filas.Single();
            r.Totales = tot;
            if (res.Truncado) r.Advertencias.Add($"Se muestran {t} filas de {tot["Filas"]}; los totales son de todas. Acotar con buscar/rubro/deposito o agrupar.");
            if (Convert.ToInt32(tot["Negativos"] ?? 0) > 0 && ver != "negativos" && ver != "positivos")
                r.Advertencias.Add($"{tot["Negativos"]} artículo(s) tienen stock negativo: se vendió o consumió más de lo que se registró como ingreso (faltan compras, ingresos o ajustes cargados).");
            if (Convert.ToInt32(tot["Filas"] ?? 0) == 0) r.Advertencias.Add("No hay artículos con stock para esos filtros.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "stock_valorizado", Title = "Stock valorizado", ReadOnly = true, Idempotent = true)]
    [Description("Valor de la mercadería en stock (stock positivo × costo actual o precio de lista 1, 2 o 3), por rubro, depósito o artículo, con el total. " +
                 "Usarla para '¿cuánta plata tengo en mercadería?', 'stock valorizado por rubro', 'valor del depósito X'. Puede ser actual o a una fecha " +
                 "(la cantidad a esa fecha, valorizada al costo/precio actual).")]
    public Task<ToolResponse> StockValorizado(
        [Description("costo (por defecto, costo actual del artículo), precio1, precio2 o precio3.")] string? valorizar_con = null,
        [Description("rubro (por defecto), deposito o articulo.")] string? agrupar_por = null,
        [Description("Opcional: parte del nombre o código del rubro.")] string? rubro = null,
        [Description("Opcional: código o parte del nombre del depósito.")] string? deposito = null,
        [Description("Opcional: cantidades a esta fecha inclusive, AAAA-MM-DD. Sin fecha = stock actual.")] string? fecha = null,
        [Description("Cuántas filas devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("stock_valorizado", new { valorizar_con, agrupar_por, rubro, deposito, fecha, top }, async cfg =>
        {
            var valor = Parametros.Opcion(valorizar_con, "valorizar_con", Valores, "costo");
            var grupo = Parametros.Opcion(agrupar_por, "agrupar_por", AgruparValorizado, "rubro");
            var v = valor switch { "precio1" => "a.Precio1", "precio2" => "a.Precio2", "precio3" => "a.Precio3", _ => "a.CostoActual" };
            var r = new ToolResponse();
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1 };
            var porDeposito = grupo == "deposito";
            var mov = FiltroMovimientos(p, deposito, fecha);
            var art = FiltroArticulos(p, null, rubro, incluirSuspendidos: true);
            var desde = $"FROM ({Agregado(porDeposito, mov)}) s JOIN dir.vw_Articulos a ON a.ArticuloCodigo = s.ArticuloCodigo WHERE {art}";
            r.Criterio = $"Valor = stock positivo × {(valor == "costo" ? "costo actual" : "precio de lista " + valor[^1])} del artículo (no el costo histórico). " +
                         "El stock negativo no se valoriza. " + CriterioUnidad;
            var consulta = grupo == "articulo"
                ? $"""
                    SELECT TOP (@Max) a.ArticuloCodigo, a.Descripcion, a.RubroNombre AS Rubro, CAST(s.Stock AS decimal(18,2)) AS Stock,
                           CAST(ISNULL({v}, 0) AS decimal(18,2)) AS ValorUnitario, CAST(s.Stock * ISNULL({v}, 0) AS decimal(18,2)) AS Valor
                    {desde} AND s.Stock > 0
                    ORDER BY s.Stock * ISNULL({v}, 0) DESC
                    """
                : $"""
                    SELECT TOP (@Max) {(porDeposito ? "s.DepositoCodigo AS DepositoCodigo, MAX(s.DepositoNombre) AS Deposito" : "a.RubroCodigo AS RubroCodigo, MAX(a.RubroNombre) AS Rubro")},
                           COUNT(*) AS Articulos, CAST(SUM(s.Stock) AS decimal(18,2)) AS Unidades,
                           CAST(SUM(s.Stock * ISNULL({v}, 0)) AS decimal(18,2)) AS Valor
                    {desde} AND s.Stock > 0
                    GROUP BY {(porDeposito ? "s.DepositoCodigo" : "a.RubroCodigo")}
                    ORDER BY Valor DESC
                    """;
            var res = await sql.QueryAsync(cfg, consulta, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            var tot = (await sql.QueryAsync(cfg, $"""
                SELECT SUM(CASE WHEN s.Stock > 0 THEN 1 ELSE 0 END) AS ArticulosConStock,
                       CAST(ISNULL(SUM(CASE WHEN s.Stock > 0 THEN s.Stock * ISNULL({v}, 0) ELSE 0 END), 0) AS decimal(18,2)) AS ValorTotal,
                       SUM(CASE WHEN s.Stock > 0 AND ISNULL({v}, 0) = 0 THEN 1 ELSE 0 END) AS ArticulosSinValor,
                       SUM(CASE WHEN s.Stock > 0 AND ISNULL(a.Moneda, N'') NOT IN (N'', N'1') THEN 1 ELSE 0 END) AS ArticulosOtraMoneda,
                       SUM(CASE WHEN s.Stock < 0 THEN 1 ELSE 0 END) AS ArticulosNegativos
                {desde}
                """, p, ct, maxFilas: 1)).Filas.Single();
            r.Totales = tot;
            if (res.Truncado) r.Advertencias.Add($"Se muestran las {t} filas de mayor valor; el total es de todo el stock.");
            if (Convert.ToInt32(tot["ArticulosSinValor"] ?? 0) > 0)
                r.Advertencias.Add($"{tot["ArticulosSinValor"]} artículo(s) con stock no tienen {(valor == "costo" ? "costo" : valor)} cargado: suman 0 al valor.");
            if (Convert.ToInt32(tot["ArticulosOtraMoneda"] ?? 0) > 0)
                r.Advertencias.Add($"{tot["ArticulosOtraMoneda"]} artículo(s) tienen el costo/precio en otra moneda: se sumaron sin convertir.");
            if (Convert.ToInt32(tot["ArticulosNegativos"] ?? 0) > 0)
                r.Advertencias.Add($"{tot["ArticulosNegativos"]} artículo(s) con stock negativo no se valorizaron (falta registrar ingresos o ajustes).");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "ficha_stock", Title = "Ficha de stock de un artículo", ReadOnly = true, Idempotent = true)]
    [Description("Ficha de stock de UN artículo en un período: saldo anterior, cada movimiento (fecha, comprobante, depósito, cliente/proveedor, cantidad " +
                 "y saldo acumulado), total de ingresos y egresos y saldo final. Usarla para '¿por qué tengo este stock de X?', '¿cuándo entró/salió X?', " +
                 "'¿por qué me da negativo?'. Pedir antes el código exacto con buscar_articulos.")]
    public Task<ToolResponse> FichaStock(
        [Description("Código exacto del artículo (obtenerlo con buscar_articulos).")] string articulo,
        [Description("Fecha inicial inclusive, AAAA-MM-DD.")] string desde,
        [Description("Fecha final inclusive, AAAA-MM-DD.")] string hasta,
        [Description("Opcional: código o parte del nombre del depósito.")] string? deposito = null,
        CancellationToken ct = default)
        => runner.RunAsync("ficha_stock", new { articulo, desde, hasta, deposito }, async cfg =>
        {
            var codigo = Parametros.Codigo(articulo, "articulo");
            var (d, h) = Parametros.Rango(desde, hasta);
            if ((h - d).TotalDays > 367) throw new ToolUserException("La ficha de stock puede ser de hasta un año. Pedirla por partes.");
            var p = new Dictionary<string, object?> { ["Cod"] = codigo, ["Desde"] = d, ["Hasta"] = h };
            var cab = await sql.QueryAsync(cfg, "SELECT TOP 1 ArticuloCodigo, Descripcion, RubroNombre AS Rubro, Unidad FROM dir.vw_Articulos WHERE ArticuloCodigo = @Cod", p, ct, maxFilas: 1);
            if (cab.Filas.Count == 0) throw new ToolUserException($"No existe el artículo '{codigo}'. Buscarlo con buscar_articulos.");

            // Muchas bases graban el codigo con espacios a la izquierda: se busca por la clave tal cual para usar el indice.
            var claves = new List<string>();
            foreach (var largo in new[] { 0, 10, 15, 20, 25, 30 })
            {
                if (largo != 0 && largo < codigo.Length) continue;
                var k = $"K{claves.Count}";
                p[k] = largo == 0 ? codigo : codigo.PadLeft(largo);
                claves.Add("@" + k);
            }
            var filtro = $"m.ArticuloClave IN ({string.Join(", ", claves)})";
            if (!string.IsNullOrWhiteSpace(deposito)) { p["Dep"] = deposito.Trim(); p["DepLike"] = Parametros.Contiene(deposito.Trim()); filtro += " AND (m.DepositoCodigo = @Dep OR m.DepositoNombre LIKE @DepLike)"; }

            var ant = (await sql.QueryAsync(cfg, $"SELECT CAST(ISNULL(SUM(m.Cantidad), 0) AS decimal(18,4)) AS SaldoAnterior FROM dir.vw_StockMovimientos m WHERE {filtro} AND m.Fecha < @Desde", p, ct, maxFilas: 1)).Filas.Single();
            var saldoAnterior = Convert.ToDecimal(ant["SaldoAnterior"] ?? 0m);
            var tot = (await sql.QueryAsync(cfg, $"""
                SELECT COUNT(*) AS Movimientos,
                       CAST(ISNULL(SUM(CASE WHEN m.Cantidad > 0 THEN m.Cantidad ELSE 0 END), 0) AS decimal(18,4)) AS Ingresos,
                       CAST(ISNULL(SUM(CASE WHEN m.Cantidad < 0 THEN -m.Cantidad ELSE 0 END), 0) AS decimal(18,4)) AS Egresos,
                       CAST(ISNULL(SUM(m.Cantidad), 0) AS decimal(18,4)) AS Neto
                FROM dir.vw_StockMovimientos m WHERE {filtro} AND m.Fecha >= @Desde AND m.Fecha < @Hasta
                """, p, ct, maxFilas: 1)).Filas.Single();
            var res = await sql.QueryAsync(cfg, $"""
                SELECT m.Fecha, m.Tc, m.Comprobante, m.DepositoNombre AS Deposito, m.CuentaNombre AS Cuenta, m.MotivoCodigo AS Motivo, m.Cantidad
                FROM dir.vw_StockMovimientos m WHERE {filtro} AND m.Fecha >= @Desde AND m.Fecha < @Hasta
                ORDER BY m.Fecha, m.Id
                """, p, ct);
            var saldo = saldoAnterior;
            foreach (var f in res.Filas)
            {
                saldo += Convert.ToDecimal(f["Cantidad"] ?? 0m);
                f["Saldo"] = saldo;
            }
            var r = new ToolResponse
            {
                Criterio = $"Ficha de stock de {cab.Filas[0]["ArticuloCodigo"]} - {cab.Filas[0]["Descripcion"]} ({cab.Filas[0]["Unidad"]}), " +
                           $"{d:dd/MM/yyyy} al {h.AddDays(-1):dd/MM/yyyy}{(p.ContainsKey("Dep") ? ", depósito " + deposito!.Trim() : ", todos los depósitos")}. " +
                           "Cantidad positiva = ingreso, negativa = egreso; Saldo = acumulado desde el saldo anterior.",
                Filas = res.Filas,
                Truncado = res.Truncado,
                Totales = new Dictionary<string, object?>
                {
                    ["SaldoAnterior"] = saldoAnterior, ["Movimientos"] = tot["Movimientos"], ["Ingresos"] = tot["Ingresos"], ["Egresos"] = tot["Egresos"],
                    ["SaldoFinal"] = saldoAnterior + Convert.ToDecimal(tot["Neto"] ?? 0m)
                }
            };
            if (res.Truncado) r.Advertencias.Add($"El período tiene {tot["Movimientos"]} movimientos y se muestran los primeros {res.Filas.Count}; los totales y el saldo final son de todo el período. Para ver el resto, pedir un período más corto.");
            if (Convert.ToInt32(tot["Movimientos"] ?? 0) == 0) r.Advertencias.Add("El artículo no tuvo movimientos de stock en el período.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "stock_sin_movimiento", Title = "Mercadería sin salidas", ReadOnly = true, Idempotent = true)]
    [Description("Artículos con stock que no tuvieron salidas (ventas, remitos o consumos) en los últimos N días, ordenados por el valor inmovilizado " +
                 "(stock × costo actual), con la fecha de la última salida. Usarla para 'mercadería que no se mueve', 'stock muerto', '¿qué no se vende hace 6 meses?'.")]
    public Task<ToolResponse> StockSinMovimiento(
        [Description("Días sin salidas (por defecto 90).")] int? dias = null,
        [Description("Opcional: parte del nombre o código del rubro.")] string? rubro = null,
        [Description("Opcional: código o parte del nombre del depósito.")] string? deposito = null,
        [Description("Cuántos artículos devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("stock_sin_movimiento", new { dias, rubro, deposito, top }, async cfg =>
        {
            var n = dias ?? 90;
            if (n < 7 || n > 3650) throw new ToolUserException("'dias' tiene que estar entre 7 y 3650.");
            var r = new ToolResponse();
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1, ["Limite"] = DateTime.Today.AddDays(-n) };
            var mov = FiltroMovimientos(p, deposito, null);
            var art = FiltroArticulos(p, null, rubro, incluirSuspendidos: true);
            var desde = $"""
                FROM (SELECT m.ArticuloCodigo, SUM(m.Cantidad) AS Stock, MAX(CASE WHEN {EsSalida} THEN m.Fecha END) AS UltimaSalida
                      FROM dir.vw_StockMovimientos m WHERE {mov} GROUP BY m.ArticuloCodigo) s
                JOIN dir.vw_Articulos a ON a.ArticuloCodigo = s.ArticuloCodigo
                WHERE {art} AND s.Stock > 0 AND (s.UltimaSalida IS NULL OR s.UltimaSalida < @Limite)
                """;
            r.Criterio = $"Artículos con stock positivo sin salidas desde el {DateTime.Today.AddDays(-n):dd/MM/yyyy} ({n} días). {CriterioSalida} " +
                         "UltimaSalida vacía = nunca tuvo salidas registradas. Valor = stock × costo actual.";
            var res = await sql.QueryAsync(cfg, $"""
                SELECT TOP (@Max) a.ArticuloCodigo, a.Descripcion, a.RubroNombre AS Rubro, CAST(s.Stock AS decimal(18,2)) AS Stock,
                       CAST(ISNULL(a.CostoActual, 0) AS decimal(18,2)) AS CostoActual, CAST(s.Stock * ISNULL(a.CostoActual, 0) AS decimal(18,2)) AS Valor, s.UltimaSalida
                {desde}
                ORDER BY s.Stock * ISNULL(a.CostoActual, 0) DESC
                """, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            r.Totales = (await sql.QueryAsync(cfg, $"SELECT COUNT(*) AS Articulos, CAST(ISNULL(SUM(s.Stock * ISNULL(a.CostoActual, 0)), 0) AS decimal(18,2)) AS ValorInmovilizado {desde}", p, ct, maxFilas: 1)).Filas.Single();
            if (res.Truncado) r.Advertencias.Add($"Se muestran los {t} de mayor valor; los totales son de todos.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "stock_cobertura", Title = "Días de cobertura del stock", ReadOnly = true, Idempotent = true)]
    [Description("Para cuántos días alcanza el stock actual de cada artículo según sus salidas promedio de los últimos N días, de menor a mayor cobertura. " +
                 "Usarla para '¿qué se me va a terminar pronto?', '¿qué tengo que comprar?', 'artículos que se agotan esta semana'. " +
                 "Más completa que stock_critico (que solo mira el punto de pedido). También informa cuántos artículos con salidas ya están agotados.")]
    public Task<ToolResponse> StockCobertura(
        [Description("Días de historia para el promedio de salidas (por defecto 90).")] int? dias_venta = null,
        [Description("Opcional: mostrar solo los que cubren esta cantidad de días o menos.")] int? maximo_dias = null,
        [Description("Opcional: parte del nombre o código del rubro.")] string? rubro = null,
        [Description("Opcional: código o parte del nombre del depósito.")] string? deposito = null,
        [Description("Cuántos artículos devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("stock_cobertura", new { dias_venta, maximo_dias, rubro, deposito, top }, async cfg =>
        {
            var n = dias_venta ?? 90;
            if (n < 7 || n > 730) throw new ToolUserException("'dias_venta' tiene que estar entre 7 y 730.");
            if (maximo_dias is < 0) throw new ToolUserException("'maximo_dias' no puede ser negativo.");
            var r = new ToolResponse();
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1, ["DesdeVenta"] = DateTime.Today.AddDays(-n), ["Dias"] = (decimal)n };
            var mov = FiltroMovimientos(p, deposito, null);
            var art = FiltroArticulos(p, null, rubro, incluirSuspendidos: false);
            // NULLIF: el WHERE s.Salidas > 0 no garantiza que SQL Server filtre antes de calcular el
            // SELECT/ORDER BY; sin esto da "Divide by zero" en bases con artículos sin salidas.
            var cob = "s.Stock / NULLIF(s.Salidas / @Dias, 0)";
            if (maximo_dias is { } md) p["MaxDias"] = (decimal)md;
            var agregado = $"""
                FROM (SELECT m.ArticuloCodigo, SUM(m.Cantidad) AS Stock,
                             SUM(CASE WHEN m.Fecha >= @DesdeVenta AND {EsSalida} THEN -m.Cantidad ELSE 0 END) AS Salidas
                      FROM dir.vw_StockMovimientos m WHERE {mov} GROUP BY m.ArticuloCodigo) s
                JOIN dir.vw_Articulos a ON a.ArticuloCodigo = s.ArticuloCodigo
                WHERE {art} AND s.Salidas > 0
                """;
            r.Criterio = $"Cobertura = stock actual / salidas promedio por día de los últimos {n} días (desde el {DateTime.Today.AddDays(-n):dd/MM/yyyy}). {CriterioSalida} " +
                         "Solo artículos activos con salidas en el período y stock positivo.";
            var res = await sql.QueryAsync(cfg, $"""
                SELECT TOP (@Max) a.ArticuloCodigo, a.Descripcion, a.RubroNombre AS Rubro, a.Unidad, CAST(s.Stock AS decimal(18,2)) AS Stock,
                       CAST(s.Salidas AS decimal(18,2)) AS SalidasPeriodo, CAST(s.Salidas / @Dias AS decimal(18,2)) AS PromedioDiario,
                       CAST({cob} AS decimal(18,1)) AS DiasCobertura, a.PuntoPedido
                {agregado} AND s.Stock > 0 {(maximo_dias is null ? "" : $"AND {cob} <= @MaxDias")}
                ORDER BY {cob}, s.Salidas DESC
                """, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            var tot = (await sql.QueryAsync(cfg, $"""
                SELECT COUNT(*) AS ArticulosConSalidas, SUM(CASE WHEN s.Stock <= 0 THEN 1 ELSE 0 END) AS AgotadosConSalidas,
                       SUM(CASE WHEN s.Stock > 0 AND {cob} <= 7 THEN 1 ELSE 0 END) AS CubrenHasta7Dias,
                       SUM(CASE WHEN s.Stock > 0 AND {cob} <= 30 THEN 1 ELSE 0 END) AS CubrenHasta30Dias
                {agregado}
                """, p, ct, maxFilas: 1)).Filas.Single();
            r.Totales = tot;
            if (Convert.ToInt32(tot["AgotadosConSalidas"] ?? 0) > 0)
                r.Advertencias.Add($"{tot["AgotadosConSalidas"]} artículo(s) tuvieron salidas en el período y hoy tienen stock 0 o negativo (agotados, o sin ingresos registrados): no aparecen en la lista.");
            if (res.Truncado) r.Advertencias.Add($"Se muestran los {t} de menor cobertura.");
            return r;
        }, ct);

    // ---- helpers --------------------------------------------------------------------------------------------------------

    private static string Agregado(bool porDeposito, string whereMov) => $"""
        SELECT m.ArticuloCodigo{(porDeposito ? ", m.DepositoCodigo, MAX(m.DepositoNombre) AS DepositoNombre" : "")}, SUM(m.Cantidad) AS Stock
        FROM dir.vw_StockMovimientos m WHERE {whereMov}
        GROUP BY m.ArticuloCodigo{(porDeposito ? ", m.DepositoCodigo" : "")}
        """;

    private static string FiltroMovimientos(Dictionary<string, object?> p, string? deposito, string? fecha)
    {
        var c = new List<string> { "1 = 1" };
        if (!string.IsNullOrWhiteSpace(fecha)) { p["Hasta"] = Parametros.Fecha(fecha, "fecha").AddDays(1); c.Add("m.Fecha < @Hasta"); }
        if (!string.IsNullOrWhiteSpace(deposito))
        {
            var dep = deposito.Trim();
            if (dep.Length > 50) throw new ToolUserException("'deposito' es demasiado largo.");
            p["Dep"] = dep; p["DepLike"] = Parametros.Contiene(dep);
            c.Add("(m.DepositoCodigo = @Dep OR m.DepositoNombre LIKE @DepLike)");
        }
        return string.Join(" AND ", c);
    }

    private static string FiltroArticulos(Dictionary<string, object?> p, string? buscar, string? rubro, bool incluirSuspendidos)
    {
        var c = new List<string> { incluirSuspendidos ? "1 = 1" : "ISNULL(a.Suspendido, 0) = 0" };
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var w = Parametros.Palabras(buscar, "buscar");
            for (var i = 0; i < w.Length; i++) { p[$"A{i}"] = Parametros.Contiene(w[i]); c.Add($"(a.Descripcion LIKE @A{i} OR a.ArticuloCodigo LIKE @A{i})"); }
        }
        if (!string.IsNullOrWhiteSpace(rubro))
        {
            var w = Parametros.Palabras(rubro, "rubro");
            for (var i = 0; i < w.Length; i++) { p[$"R{i}"] = Parametros.Contiene(w[i]); c.Add($"(a.RubroNombre LIKE @R{i} OR a.RubroCodigo LIKE @R{i})"); }
        }
        return string.Join(" AND ", c);
    }
}
