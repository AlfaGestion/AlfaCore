using System.ComponentModel;
using AlfaCore.Dir.Infra;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>
/// Remitos de venta pendientes de facturar, con la misma logica que el Reporte de Auditoria de AlfaCore (remito contra lo aplicado
/// por facturas, proformas y tickets en MV_APLICACION). Requiere la actualizacion 2026-12-15-040 (dir.vw_RemitosPendientes).
/// SQL parametrizado; lo interpolado sale de listas cerradas.
/// </summary>
[McpServerToolType]
public sealed class RemitosTools(ToolRunner runner, SqlExecutor sql)
{
    private static string[] Estados => ["pendientes", "sin_facturar", "parciales", "todos"];
    private static string[] Agrupaciones => ["ninguno", "cliente", "unidad", "mes"];

    [McpServerTool(Name = "remitos_pendientes_facturar", Title = "Remitos pendientes de facturar", ReadOnly = true, Idempotent = true)]
    [Description("Remitos de venta que todavía no se facturaron (o se facturaron en parte): cuántos son, cuánto importan y cuánto falta facturar. " +
                 "Usarla para '¿cuánto tengo en remitos pendientes de facturar?', '¿qué clientes tienen remitos sin facturar?', 'remitos sin facturar de más de 30 días'. " +
                 "Con agrupar_por devuelve subtotales por cliente, unidad de negocio o mes del remito; sin agrupar, el listado de remitos.")]
    public Task<ToolResponse> RemitosPendientesFacturar(
        [Description("pendientes (por defecto: sin facturar o facturados en parte), sin_facturar, parciales o todos.")] string? estado = null,
        [Description("Opcional: parte del nombre o código del cliente.")] string? cliente = null,
        [Description("Opcional: fecha del remito desde, AAAA-MM-DD.")] string? fecha_desde = null,
        [Description("Opcional: fecha del remito hasta, AAAA-MM-DD.")] string? fecha_hasta = null,
        [Description("Opcional: solo remitos con al menos esta cantidad de días de antigüedad (ej. 30).")] int? dias_minimos = null,
        [Description("ninguno (listado, por defecto), cliente, unidad o mes.")] string? agrupar_por = null,
        [Description("Cuántas filas devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("remitos_pendientes_facturar", new { estado, cliente, fecha_desde, fecha_hasta, dias_minimos, agrupar_por, top }, async cfg =>
        {
            var est = Parametros.Opcion(estado, "estado", Estados, "pendientes");
            var grupo = Parametros.Opcion(agrupar_por, "agrupar_por", Agrupaciones, "ninguno");
            var r = new ToolResponse();
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1 };
            var cond = new List<string>
            {
                est switch
                {
                    "sin_facturar" => "Estado = N'SinFacturar'",
                    "parciales" => "Estado = N'FacturadoParcial'",
                    "todos" => "1 = 1",
                    _ => "Estado IN (N'SinFacturar', N'FacturadoParcial')"
                }
            };
            if (!string.IsNullOrWhiteSpace(fecha_desde)) { p["Desde"] = Parametros.Fecha(fecha_desde, "fecha_desde"); cond.Add("Fecha >= @Desde"); }
            if (!string.IsNullOrWhiteSpace(fecha_hasta)) { p["Hasta"] = Parametros.Fecha(fecha_hasta, "fecha_hasta").AddDays(1); cond.Add("Fecha < @Hasta"); }
            if (p.TryGetValue("Desde", out var d) && p.TryGetValue("Hasta", out var h) && (DateTime)h! <= (DateTime)d!)
                throw new ToolUserException("'fecha_hasta' es anterior a 'fecha_desde'.");
            if (dias_minimos is > 0) { p["Dias"] = dias_minimos.Value; cond.Add("DiasAntiguedad >= @Dias"); }
            if (!string.IsNullOrWhiteSpace(cliente))
            {
                var palabras = Parametros.Palabras(cliente, "cliente");
                for (var i = 0; i < palabras.Length; i++)
                {
                    p[$"C{i}"] = Parametros.Contiene(palabras[i]);
                    cond.Add($"(ClienteNombre LIKE @C{i} OR ClienteCodigo LIKE @C{i})");
                }
            }
            var where = string.Join(" AND ", cond);
            r.Criterio = "Remitos de venta no anulados (tipos de IA_MCP_TC_REMITO) contra lo aplicado por facturas, proformas y tickets (IA_MCP_TC_FACTURA_REMITO), " +
                         "como el Reporte de Auditoría de AlfaCore. Pendiente = importe del remito - importe ya facturado. Importes en la moneda de cada remito (normalmente pesos); " +
                         "un remito sin precio carga importe 0 y no suma.";

            var tot = await sql.QueryAsync(cfg, $"""
                SELECT COUNT(*) AS Remitos, ISNULL(SUM(Importe), 0) AS Importe, ISNULL(SUM(ImporteFacturado), 0) AS ImporteFacturado,
                       ISNULL(SUM(Pendiente), 0) AS Pendiente, MIN(Fecha) AS RemitoMasViejo
                FROM dir.vw_RemitosPendientes WHERE {where}
                """, p, ct, maxFilas: 1);
            r.Totales = tot.Filas.FirstOrDefault();

            if (grupo == "ninguno")
            {
                var res = await sql.QueryAsync(cfg, $"""
                    SELECT TOP (@Max) Comprobante, Fecha, DiasAntiguedad, ClienteNombre, Estado, Importe, ImporteFacturado, Pendiente, UnidadNegocio, Moneda
                    FROM dir.vw_RemitosPendientes WHERE {where}
                    ORDER BY Pendiente DESC, Fecha
                    """, p, ct);
                r.Filas = res.Filas;
                r.Truncado = res.Filas.Count > t;
                if (r.Truncado) { r.Filas = r.Filas.Take(t).ToList(); r.Advertencias.Add($"Se muestran los {t} remitos de mayor pendiente; los totales son de todos."); }
            }
            else
            {
                var clave = grupo switch
                {
                    "cliente" => "ClienteCodigo + N' - ' + ClienteNombre",
                    "unidad" => "UnidadNegocio",
                    _ => "CONVERT(char(7), Fecha, 120)"
                };
                var orden = grupo == "mes" ? "Grupo" : "Pendiente DESC";
                var res = await sql.QueryAsync(cfg, $"""
                    SELECT TOP (@Max) {clave} AS Grupo, COUNT(*) AS Remitos, SUM(Importe) AS Importe, SUM(Pendiente) AS Pendiente, MIN(Fecha) AS RemitoMasViejo
                    FROM dir.vw_RemitosPendientes WHERE {where}
                    GROUP BY {clave}
                    ORDER BY {orden}
                    """, p, ct);
                r.Filas = res.Filas;
                r.Truncado = res.Filas.Count > t;
                if (r.Truncado) { r.Filas = r.Filas.Take(t).ToList(); r.Advertencias.Add($"Se muestran los primeros {t} grupos; los totales son de todos."); }
                r.Criterio += $" Agrupado por {grupo}.";
            }
            if (Convert.ToInt32(r.Totales?["Remitos"] ?? 0) == 0) r.Advertencias.Add("No hay remitos con esos filtros.");
            return r;
        }, ct);
}
