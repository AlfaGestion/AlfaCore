using System.ComponentModel;
using AlfaCore.Dir.Infra;
using AlfaCore.Dir.Security;
using Microsoft.Data.SqlClient;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>Consulta libre (acotada) y descripcion del esquema, para preguntas que las herramientas de negocio no cubren.</summary>
[McpServerToolType]
public sealed class SqlTools(ToolRunner runner, SqlExecutor ejecutor)
{
    [McpServerTool(Name = "describir_esquema", Title = "Describir vistas", ReadOnly = true, Idempotent = true)]
    [Description("Lista las vistas analíticas del esquema dir con sus columnas y tipos. Llamarla ANTES de consultar_sql para conocer los nombres exactos.")]
    public Task<ToolResponse> DescribirEsquema(CancellationToken ct = default)
        => runner.RunAsync("describir_esquema", null, async cfg =>
        {
            var res = await ejecutor.QueryAsync(cfg, """
                SELECT TABLE_NAME AS Vista, COLUMN_NAME AS Columna, DATA_TYPE AS Tipo
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = N'dir' AND TABLE_NAME <> N'vw_Config'
                ORDER BY TABLE_NAME, ORDINAL_POSITION
                """, null, ct, maxFilas: 2000);
            var r = new ToolResponse
            {
                Criterio = "Una fila por vista. dir.vw_Ventas = una fila por línea vendida, con signo aplicado (NC negativas), neto sin IVA, costo y margen; los comprobantes cargados sin artículos van en una sola fila con SinDetalle = 1 (ArticuloCodigo vacío, sin costo). " +
                           "dir.vw_CuentaCorriente = saldos abiertos por comprobante. dir.vw_Stock = existencia por artículo y depósito. " +
                           "dir.vw_Compras = una fila por comprobante del libro de IVA compras (+ proformas), con signo. dir.vw_ComprasDetalle = líneas de artículos de esas compras. " +
                           "dir.vw_CuentaCorrienteProveedores = saldos abiertos con proveedores (Saldo < 0 = crédito a favor). " +
                           "dir.vw_UnidadesNegocio = nombre de cada unidad de negocio (unir UnidadNegocio = UnidadCodigo); usar siempre el nombre, no solo el código. " +
                           "Contabilidad: dir.vw_PlanCuentas = plan de cuentas; dir.vw_MayorContable = un renglón por línea de asiento (Debe/Haber e Importe con signo, Debe +); " +
                           "dir.vw_ExtractoBancario = movimientos de extractos importados en Conciliación bancaria (Importe > 0 crédito) y si están conciliados; preferir mayor_cuenta y extracto_bancario. " +
                           "Stock: dir.vw_StockMovimientos = un renglón por movimiento de stock no anulado (Cantidad con signo en unidad base; ArticuloClave = código tal cual está grabado, para filtrar un artículo usando el índice); el stock = SUM(Cantidad) agrupado por ArticuloCodigo, más rápido que dir.vw_Stock; preferir stock_saldos, stock_valorizado, ficha_stock, stock_sin_movimiento y stock_cobertura. " +
                           "Cheques: dir.vw_ChequesTerceros = cheques recibidos de clientes (Estado EnCartera/Depositado/Entregado); dir.vw_ChequesPropios = cheques diferidos emitidos (Estado Pendiente/Presentado/Debitado); preferir cheques_terceros y cheques_propios. " +
                           "Remitos: dir.vw_RemitosPendientes = un renglón por remito de venta con Importe, ImporteFacturado, Pendiente y Estado (SinFacturar/FacturadoParcial/Facturado); preferir remitos_pendientes_facturar. " +
                           "Cobranzas y pagos: dir.vw_CobranzasPagos = un renglón por medio de cada cobro o pago (filtrar siempre por Tipo y Fecha); preferir cobranzas y pagos. " +
                           "Soporte: dir.vw_Tickets, dir.vw_TicketsHistorial, dir.vw_Conversaciones, dir.vw_ConversacionesMensajes (InicioConsulta / MinutosHastaRespuesta), " +
                           "dir.vw_Encuestas (Calificacion 3 = Muy bien, 1 = Mal) y dir.vw_PartesHoras; preferir las herramientas soporte_*, tickets_*, conversacion* y encuestas_satisfaccion."
            };
            foreach (var g in res.Filas.GroupBy(f => (string)f["Vista"]!))
                r.Filas.Add(new Dictionary<string, object?>
                {
                    ["Vista"] = "dir." + g.Key,
                    ["Columnas"] = string.Join(", ", g.Select(c => $"{c["Columna"]} ({c["Tipo"]})"))
                });
            return r;
        }, ct);

    [McpServerTool(Name = "consultar_sql", Title = "Consulta SQL de solo lectura", ReadOnly = true, Idempotent = true)]
    [Description("Ejecuta una consulta SELECT de T-SQL propia SOLO sobre las vistas del esquema dir (dir.vw_Ventas, dir.vw_Articulos, dir.vw_Clientes, dir.vw_CuentaCorriente, dir.vw_Stock, dir.vw_StockMovimientos, dir.vw_Proveedores, dir.vw_Compras, dir.vw_ComprasDetalle, dir.vw_CuentaCorrienteProveedores, dir.vw_UnidadesNegocio, dir.vw_PlanCuentas, dir.vw_MayorContable, dir.vw_ExtractoBancario, dir.vw_CobranzasPagos, dir.vw_ChequesTerceros, dir.vw_ChequesPropios, dir.vw_Tickets, dir.vw_TicketsHistorial, dir.vw_Conversaciones, dir.vw_ConversacionesMensajes, dir.vw_Encuestas, dir.vw_PartesHoras). " +
                 "En dir.vw_MayorContable filtrar siempre por CuentaCodigo y Fecha (tiene millones de renglones). " +
                 "Usarla únicamente cuando ninguna otra herramienta responda la pregunta. Una sola sentencia, sin variables, sin funciones de tabla; CTEs permitidas. " +
                 "Compatible con SQL Server 2008: sin LAG/LEAD, IIF, CONCAT, FORMAT ni OFFSET/FETCH. Los literales de fecha se interpretan como AAAA-MM-DD. " +
                 "Las ventas ya vienen con signo y neto sin IVA en dir.vw_Ventas (columnas NetoSinIva, CostoTotal, Margen): sumarlas sin volver a aplicar signo; para contar comprobantes usar COUNT(DISTINCT Tc + Comprobante), no COUNT(*). " +
                 "El resultado se recorta al máximo configurado. Llamar antes a describir_esquema para ver las columnas.")]
    public Task<ToolResponse> ConsultarSql(
        [Description("Sentencia SELECT en T-SQL, ej: SELECT TOP 10 RubroNombre, SUM(NetoSinIva) AS Ventas FROM dir.vw_Ventas WHERE Fecha >= '2026-10-01' GROUP BY RubroNombre ORDER BY 2 DESC")] string sql,
        [Description("Máximo de filas a devolver (no puede superar el máximo configurado).")] int? max_filas = null,
        CancellationToken ct = default)
        => runner.RunAsync("consultar_sql", new { sql, max_filas }, async cfg =>
        {
            if (!cfg.ConsultarSqlHabilitado)
                throw new ToolUserException("consultar_sql está deshabilitada (clave IA_MCP_CONSULTAR_SQL_HABILITADO).");
            var v = SqlSelectValidator.Validar(sql);
            if (!v.Valido) throw new ToolUserException(v.Error!);
            if (max_filas is < 1) throw new ToolUserException("'max_filas' debe ser 1 o más.");

            var r = new ToolResponse { Criterio = "Resultado de la consulta tal como la escribió el solicitante; sin signo ni filtros adicionales." };
            try
            {
                var res = await ejecutor.QueryAsync(cfg, sql, null, ct, max_filas);
                r.Filas = res.Filas;
                r.Truncado = res.Truncado;
                if (res.Truncado) r.Advertencias.Add($"Resultado recortado a {res.Filas.Count} filas. Agregar filtros, agrupar o usar TOP.");
            }
            catch (SqlException ex) when (ex.Number != -2)
            {
                // Los errores de SQL (columna inexistente, tipo, sintaxis de version) ayudan al modelo a corregirse.
                throw new ToolUserException("Error de SQL: " + ex.Message);
            }
            return r;
        }, ct);
}
