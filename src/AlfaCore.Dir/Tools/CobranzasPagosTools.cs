using System.ComponentModel;
using AlfaCore.Dir.Infra;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>
/// Qué se cobró y qué se pagó, según la contabilidad, con aviso de lo que se movió en el banco y todavía no tiene registración.
/// Requiere la actualizacion 2026-12-16-040 (dir.vw_CobranzasPagos); el aviso de banco usa dir.vw_ExtractoBancario si existe.
/// SQL parametrizado; lo interpolado sale de listas cerradas.
/// </summary>
[McpServerToolType]
public sealed class CobranzasPagosTools(ToolRunner runner, SqlExecutor sql)
{
    private static string[] Agrupaciones => ["ninguno", "contraparte", "medio", "dia"];
    private static string[] Medios => ["todos", "efectivo", "banco", "cheques", "tarjetas", "retenciones", "otros"];

    private const string NombreMedio =
        "CASE WHEN Medio = N'EF' THEN N'Efectivo' WHEN Medio = N'DB' THEN N'Banco o billetera' WHEN Medio = N'CH' THEN N'Cheques' " +
        "WHEN Medio = N'TJ' THEN N'Tarjetas' WHEN Medio IN (N'RI', N'RB', N'RG', N'RO') THEN N'Retenciones' ELSE N'Otros y ajustes' END";

    [McpServerTool(Name = "cobranzas", Title = "Cobranzas", ReadOnly = true, Idempotent = true)]
    [Description("Qué se cobró a clientes en un período: total, separado por medio (efectivo, banco, cheques, tarjetas, retenciones) y detalle. " +
                 "Usarla para '¿qué cobré hoy?', '¿cuánto se cobró esta semana?', '¿cuánto entró en efectivo en octubre?' o '¿me pagó tal cliente?'. " +
                 "Informa aparte los ingresos del banco que todavía no tienen recibo. Sin fechas, es el día de hoy.")]
    public Task<ToolResponse> Cobranzas(
        [Description("Opcional: fecha inicial, AAAA-MM-DD. Por defecto, hoy.")] string? desde = null,
        [Description("Opcional: fecha final, AAAA-MM-DD. Por defecto, igual a desde (o hoy).")] string? hasta = null,
        [Description("Opcional: parte del nombre o código del cliente.")] string? cliente = null,
        [Description("todos (por defecto), efectivo, banco, cheques, tarjetas, retenciones u otros.")] string? medio = null,
        [Description("ninguno (detalle, por defecto), contraparte, medio o dia.")] string? agrupar_por = null,
        [Description("Cuántas filas devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => Consultar("cobranzas", true, desde, hasta, cliente, medio, agrupar_por, top, ct);

    [McpServerTool(Name = "pagos", Title = "Pagos", ReadOnly = true, Idempotent = true)]
    [Description("Qué se pagó en un período: pagos a proveedores registrados (total, por medio y detalle) y, aparte, las salidas del banco " +
                 "sin registración (gastos, impuestos, transferencias), porque no siempre se carga la orden de pago. " +
                 "Usarla para '¿qué pagué hoy?', '¿cuánto pagué esta semana?' o '¿le pagué a tal proveedor?'. Sin fechas, es el día de hoy.")]
    public Task<ToolResponse> Pagos(
        [Description("Opcional: fecha inicial, AAAA-MM-DD. Por defecto, hoy.")] string? desde = null,
        [Description("Opcional: fecha final, AAAA-MM-DD. Por defecto, igual a desde (o hoy).")] string? hasta = null,
        [Description("Opcional: parte del nombre o código del proveedor.")] string? proveedor = null,
        [Description("todos (por defecto), efectivo, banco, cheques, tarjetas, retenciones u otros.")] string? medio = null,
        [Description("ninguno (detalle, por defecto), contraparte, medio o dia.")] string? agrupar_por = null,
        [Description("Cuántas filas devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => Consultar("pagos", false, desde, hasta, proveedor, medio, agrupar_por, top, ct);

    private Task<ToolResponse> Consultar(string herramienta, bool cobros, string? desde, string? hasta, string? contraparte,
        string? medio, string? agrupar_por, int? top, CancellationToken ct)
        => runner.RunAsync(herramienta, new { desde, hasta, contraparte, medio, agrupar_por, top }, async cfg =>
        {
            var hoy = DateTime.Today.ToString("yyyy-MM-dd");
            var inicio = string.IsNullOrWhiteSpace(desde) ? (string.IsNullOrWhiteSpace(hasta) ? hoy : hasta) : desde;
            var fin = string.IsNullOrWhiteSpace(hasta) ? (string.IsNullOrWhiteSpace(desde) ? hoy : desde) : hasta;
            var (d, h) = Parametros.Rango(inicio, fin);
            if ((h - d).TotalDays > 367) throw new ToolUserException("El período puede ser de hasta un año. Pedirlo por partes.");
            var grupo = Parametros.Opcion(agrupar_por, "agrupar_por", Agrupaciones, "ninguno");
            var filtroMedio = Parametros.Opcion(medio, "medio", Medios, "todos");
            var r = new ToolResponse();
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1, ["Desde"] = d, ["Hasta"] = h, ["Tipo"] = cobros ? "Cobranza" : "Pago" };

            var cond = new List<string> { "Tipo = @Tipo", "Fecha >= @Desde", "Fecha < @Hasta" };
            cond.Add(filtroMedio switch
            {
                "efectivo" => "Medio = N'EF'",
                "banco" => "Medio = N'DB'",
                "cheques" => "Medio = N'CH'",
                "tarjetas" => "Medio = N'TJ'",
                "retenciones" => "Medio IN (N'RI', N'RB', N'RG', N'RO')",
                "otros" => "Medio NOT IN (N'EF', N'DB', N'CH', N'TJ', N'RI', N'RB', N'RG', N'RO')",
                _ => "1 = 1"
            });
            var palabras = string.IsNullOrWhiteSpace(contraparte) ? [] : Parametros.Palabras(contraparte, cobros ? "cliente" : "proveedor");
            for (var i = 0; i < palabras.Length; i++)
            {
                p[$"C{i}"] = Parametros.Contiene(palabras[i]);
                cond.Add($"(ContraparteNombre LIKE @C{i} OR ContraparteCodigo LIKE @C{i})");
            }
            var where = string.Join(" AND ", cond);

            var tot = await sql.QueryAsync(cfg, $"""
                SELECT ISNULL(SUM(Importe), 0) AS Total,
                       ISNULL(SUM(CASE WHEN Medio IN (N'EF', N'DB', N'CH', N'TJ') THEN Importe ELSE 0 END), 0) AS DineroYValores,
                       ISNULL(SUM(CASE WHEN Medio IN (N'RI', N'RB', N'RG', N'RO') THEN Importe ELSE 0 END), 0) AS Retenciones,
                       COUNT(DISTINCT Tc + N' ' + Comprobante + N' ' + ContraparteCodigo) AS Comprobantes,
                       COUNT(DISTINCT Moneda) AS Monedas
                FROM dir.vw_CobranzasPagos WHERE {where}
                """, p, ct, maxFilas: 1);
            var porMedio = await sql.QueryAsync(cfg, $"""
                SELECT {NombreMedio} AS Medio, CuentaNombre AS Cuenta, SUM(Importe) AS Importe
                FROM dir.vw_CobranzasPagos WHERE {where}
                GROUP BY {NombreMedio}, CuentaNombre
                ORDER BY Importe DESC
                """, p, ct);
            var totales = tot.Filas.FirstOrDefault() ?? [];
            totales["PorMedio"] = porMedio.Filas;
            r.Totales = totales;
            r.Criterio = (cobros
                    ? "Cobranzas = dinero y valores que entraron en asientos que acreditan a un cliente (recibos y ventas de contado), sin anulados. "
                    : "Pagos = dinero y valores que salieron en asientos que debitan a un proveedor (órdenes de pago y compras de contado). ") +
                $"Del {d:dd/MM/yyyy} al {h.AddDays(-1):dd/MM/yyyy}, por la fecha del comprobante. Total incluye retenciones y ajustes; " +
                "DineroYValores es solo efectivo, banco, cheques y tarjetas. No cuentan transferencias entre cuentas propias ni devoluciones.";

            var consulta = grupo == "ninguno"
                ? $"""
                    SELECT TOP (@Max) Fecha, Tc, Comprobante, ContraparteNombre, {NombreMedio} AS Medio, CuentaNombre AS Cuenta, Importe, UnidadNegocio
                    FROM dir.vw_CobranzasPagos WHERE {where}
                    ORDER BY Fecha DESC, Importe DESC
                    """
                : $"""
                    SELECT TOP (@Max) {Clave(grupo)} AS Grupo, SUM(Importe) AS Importe,
                           COUNT(DISTINCT Tc + N' ' + Comprobante + N' ' + ContraparteCodigo) AS Comprobantes
                    FROM dir.vw_CobranzasPagos WHERE {where}
                    GROUP BY {Clave(grupo)}
                    ORDER BY {(grupo == "dia" ? "Grupo" : "Importe DESC")}
                    """;
            var res = await sql.QueryAsync(cfg, consulta, p, ct);
            r.Filas = res.Filas;
            r.Truncado = res.Filas.Count > t;
            if (r.Truncado) { r.Filas = r.Filas.Take(t).ToList(); r.Advertencias.Add($"Se muestran {t} filas; los totales son de todo el período."); }
            if (Convert.ToInt32(totales["Monedas"] ?? 0) > 1) r.Advertencias.Add("Hay más de una moneda: no dar el total como si fuera todo en pesos.");

            await AgregarBancoSinRegistrar(cfg, r, totales, cobros, p, palabras.Length, filtroMedio, ct);
            if (r.Filas.Count == 0) r.Advertencias.Add(cobros
                ? "No hay cobranzas registradas con esos filtros."
                : "No hay pagos a proveedores registrados con esos filtros. Revisar BancoSinRegistrar antes de decir que no se pagó nada.");
            return r;
        }, ct);

    private static string Clave(string grupo) => grupo switch
    {
        "contraparte" => "ContraparteCodigo + N' - ' + ContraparteNombre",
        "medio" => NombreMedio,
        _ => "CONVERT(char(10), Fecha, 120)"
    };

    /// <summary>Movimientos del extracto en el mismo período que todavía no tienen recibo, pago ni asiento. No se suman al total.</summary>
    private async Task AgregarBancoSinRegistrar(McpRuntimeSettings cfg, ToolResponse r, Dictionary<string, object?> totales, bool cobros,
        Dictionary<string, object?> p, int palabras, string medio, CancellationToken ct)
    {
        if (medio is not ("todos" or "banco")) return;
        var existe = await sql.QueryAsync(cfg,
            "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.VIEWS WHERE TABLE_SCHEMA = N'dir' AND TABLE_NAME = N'vw_ExtractoBancario'", p, ct, maxFilas: 1);
        if (existe.Filas.Count == 0) return;
        var cond = new List<string>
        {
            "Fecha >= @Desde", "Fecha < @Hasta", cobros ? "Importe > 0" : "Importe < 0",
            "Conciliado = 0", "EstadoRevision NOT IN (N'Cobrado', N'Pagado', N'Registrado')"
        };
        for (var i = 0; i < palabras; i++) cond.Add($"(ContraparteNombre LIKE @C{i} OR Descripcion LIKE @C{i})");
        var where = string.Join(" AND ", cond);
        var resumen = await sql.QueryAsync(cfg, $"""
            SELECT Clasificacion, COUNT(*) AS Movimientos, SUM(ABS(Importe)) AS Importe
            FROM dir.vw_ExtractoBancario WHERE {where}
            GROUP BY Clasificacion ORDER BY Importe DESC
            """, p, ct);
        if (resumen.Filas.Count == 0) return;
        var detalle = await sql.QueryAsync(cfg, $"""
            SELECT TOP (@Max) Fecha, CuentaNombre, Clasificacion, ContraparteNombre, Descripcion, ABS(Importe) AS Importe
            FROM dir.vw_ExtractoBancario WHERE {where}
            ORDER BY ABS(Importe) DESC
            """, p, ct);
        totales["BancoSinRegistrar"] = resumen.Filas;
        totales["BancoSinRegistrarDetalle"] = detalle.Filas.Take((int)p["Max"]! - 1).ToList();
        r.Advertencias.Add((cobros ? "Hay ingresos" : "Hay salidas") + " en el banco sin registración en el período (BancoSinRegistrar). " +
            "Mencionarlos aparte y no sumarlos al total: pueden estar cargados en el sistema sin vincular, o ser movimientos entre cuentas propias. " +
            "Los extractos pueden no llegar hasta el día de hoy.");
    }
}
