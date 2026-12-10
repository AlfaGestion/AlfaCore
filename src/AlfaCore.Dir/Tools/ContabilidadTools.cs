using System.ComponentModel;
using AlfaCore.Dir.Infra;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>
/// Contabilidad de solo lectura: plan de cuentas, mayor de una cuenta y extractos bancarios importados, para conciliar un
/// extracto contra el mayor. Requieren la actualizacion 2026-12-10-001 (dir.vw_PlanCuentas, vw_MayorContable, vw_ExtractoBancario).
/// SQL parametrizado; lo unico interpolado sale de listas cerradas.
/// </summary>
[McpServerToolType]
public sealed class ContabilidadTools(ToolRunner runner, SqlExecutor sql)
{
    private static string[] Estados => ["todos", "pendientes", "conciliados"];

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "buscar_cuentas", Title = "Buscar cuentas contables", ReadOnly = true, Idempotent = true)]
    [Description("Busca cuentas del plan de cuentas por parte del nombre o del código (todas las palabras deben aparecer). Usarla SIEMPRE antes de " +
                 "mayor_cuenta o extracto_bancario para obtener el código exacto. Con solo_bancos=true devuelve solo las cuentas bancarias " +
                 "(ej. 'nacion' para la cuenta del Banco Nación). Si hay varias parecidas, preguntar al usuario cuál es.")]
    public Task<ToolResponse> BuscarCuentas(
        [Description("Texto a buscar, ej. 'banco nacion' o un código.")] string texto,
        [Description("true = solo cuentas bancarias. Por defecto false.")] bool? solo_bancos = null,
        [Description("Cuántos resultados devolver (por defecto 10).")] int? top = null,
        CancellationToken ct = default)
        => runner.RunAsync("buscar_cuentas", new { texto, solo_bancos, top }, async cfg =>
        {
            var palabras = Parametros.Palabras(texto, "texto");
            var r = new ToolResponse { Criterio = "Plan de cuentas. Imputable = 0 es una cuenta título (agrupa, no lleva asientos). Primero el código exacto, luego las activas." };
            var t = Parametros.Top(top, cfg, r);
            var p = new Dictionary<string, object?> { ["Max"] = t + 1, ["Texto"] = texto.Trim(), ["SoloBancos"] = solo_bancos == true ? 1 : 0 };
            var cond = new List<string> { "(@SoloBancos = 0 OR EsCuentaBancaria = 1)" };
            for (var i = 0; i < palabras.Length; i++)
            {
                p[$"P{i}"] = Parametros.Contiene(palabras[i]);
                cond.Add($"(CuentaNombre LIKE @P{i} OR CuentaCodigo LIKE @P{i})");
            }
            var res = await sql.QueryAsync(cfg, $"""
                SELECT TOP (@Max) CuentaCodigo, CuentaNombre, Imputable, EsCuentaBancaria, Moneda, DadaDeBaja, Bloqueada
                FROM dir.vw_PlanCuentas
                WHERE {string.Join(" AND ", cond)}
                ORDER BY CASE WHEN CuentaCodigo = @Texto THEN 0 ELSE 1 END, DadaDeBaja, EsCuentaBancaria DESC, CuentaNombre
                """, p, ct, maxFilas: t);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            if (res.Truncado) r.Advertencias.Add($"Hay más de {t} coincidencias: mostrar estas y pedir al usuario un dato más preciso.");
            if (res.Filas.Count == 0) r.Advertencias.Add("Ninguna cuenta coincide. Probar con menos palabras o solo una parte del nombre.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "mayor_cuenta", Title = "Mayor de una cuenta", ReadOnly = true, Idempotent = true)]
    [Description("Mayor contable de UNA cuenta en un período: saldo anterior, cada renglón de asiento (fecha, comprobante, detalle, debe, haber, " +
                 "saldo acumulado, si está conciliado) y totales. Usarla para conciliar un extracto bancario contra la contabilidad, para " +
                 "'¿qué saldo tiene el banco X al 30/11?' o '¿qué se registró en la cuenta Y en octubre?'. Pedir antes el código con buscar_cuentas. " +
                 "Para un banco, el Debe son los ingresos (depósitos, cobranzas) y el Haber los egresos (pagos, gastos).")]
    public Task<ToolResponse> MayorCuenta(
        [Description("Código exacto de la cuenta (obtenerlo con buscar_cuentas).")] string cuenta,
        [Description("Fecha inicial inclusive, AAAA-MM-DD.")] string desde,
        [Description("Fecha final inclusive, AAAA-MM-DD.")] string hasta,
        CancellationToken ct = default)
        => runner.RunAsync("mayor_cuenta", new { cuenta, desde, hasta }, async cfg =>
        {
            var codigo = Parametros.Codigo(cuenta, "cuenta");
            var (d, h) = Parametros.Rango(desde, hasta);
            if ((h - d).TotalDays > 367) throw new ToolUserException("El período del mayor puede ser de hasta un año. Pedirlo por partes.");
            var p = new Dictionary<string, object?> { ["Cuenta"] = codigo, ["Desde"] = d, ["Hasta"] = h };

            var cab = await sql.QueryAsync(cfg, """
                SELECT TOP 1 CuentaCodigo, CuentaNombre, Imputable, EsCuentaBancaria FROM dir.vw_PlanCuentas WHERE CuentaCodigo = @Cuenta
                """, p, ct, maxFilas: 1);
            if (cab.Filas.Count == 0) throw new ToolUserException($"No existe la cuenta '{codigo}'. Buscarla con buscar_cuentas.");

            var tot = await sql.QueryAsync(cfg, """
                SELECT
                    ISNULL(SUM(CASE WHEN Fecha < @Desde THEN Importe ELSE 0 END), 0) AS SaldoAnterior,
                    ISNULL(SUM(CASE WHEN Fecha >= @Desde THEN Debe ELSE 0 END), 0) AS Debe,
                    ISNULL(SUM(CASE WHEN Fecha >= @Desde THEN Haber ELSE 0 END), 0) AS Haber,
                    SUM(CASE WHEN Fecha >= @Desde THEN 1 ELSE 0 END) AS Renglones,
                    SUM(CASE WHEN Fecha >= @Desde AND ConciliadoAlfaGestion = 0 AND ConciliadoAlfaCore = 0 THEN 1 ELSE 0 END) AS SinConciliar,
                    MAX(Fecha) AS UltimoMovimiento,
                    COUNT(DISTINCT Moneda) AS Monedas
                FROM dir.vw_MayorContable
                WHERE CuentaCodigo = @Cuenta AND Fecha < @Hasta
                """, p, ct, maxFilas: 1);
            var f = tot.Filas[0];
            var anterior = Convert.ToDecimal(f["SaldoAnterior"] ?? 0m);
            var debe = Convert.ToDecimal(f["Debe"] ?? 0m);
            var haber = Convert.ToDecimal(f["Haber"] ?? 0m);
            var renglones = Convert.ToInt32(f["Renglones"] ?? 0);

            var res = await sql.QueryAsync(cfg, """
                SELECT Fecha, Comprobante, Detalle, ReferenciaBancaria, ContraparteNombre, Debe, Haber,
                       CAST(CASE WHEN ConciliadoAlfaGestion = 1 OR ConciliadoAlfaCore = 1 THEN 1 ELSE 0 END AS bit) AS Conciliado,
                       Ejercicio, MesOperativo, Asiento, Secuencia, UnidadNegocio, Moneda, EsApertura, EsCierre
                FROM dir.vw_MayorContable
                WHERE CuentaCodigo = @Cuenta AND Fecha >= @Desde AND Fecha < @Hasta
                ORDER BY Fecha, Ejercicio, MesOperativo, Asiento, TipoRegistro, Secuencia
                """, p, ct);
            // Saldo acumulado: se calcula aca (sin funciones de ventana, por compatibilidad con bases viejas).
            var saldo = anterior;
            foreach (var fila in res.Filas)
            {
                saldo += Convert.ToDecimal(fila["Debe"] ?? 0m) - Convert.ToDecimal(fila["Haber"] ?? 0m);
                fila["Saldo"] = saldo;
            }

            var r = new ToolResponse
            {
                Criterio = $"Mayor de {cab.Filas[0]["CuentaCodigo"]} {cab.Filas[0]["CuentaNombre"]}. Asientos de la contabilidad (sin renglones resumen). " +
                           "Saldo = saldo anterior + Debe - Haber, acumulado renglón por renglón. Conciliado = marcado en la conciliación bancaria de Alfa Gestión o de AlfaCore.",
                Filas = res.Filas,
                Truncado = res.Truncado,
                Totales = new Dictionary<string, object?>
                {
                    ["Cuenta"] = cab.Filas[0]["CuentaCodigo"], ["CuentaNombre"] = cab.Filas[0]["CuentaNombre"],
                    ["SaldoAnterior"] = anterior, ["Debe"] = debe, ["Haber"] = haber, ["SaldoFinal"] = anterior + debe - haber,
                    ["Renglones"] = renglones, ["SinConciliar"] = f["SinConciliar"], ["UltimoMovimiento"] = f["UltimoMovimiento"]
                }
            };
            if (res.Truncado)
                r.Advertencias.Add($"El período tiene {renglones} renglones y se muestran los primeros {res.Filas.Count}; los totales y el saldo final son del período completo. Pedir un período más corto para ver el resto.");
            if (renglones == 0)
                r.Advertencias.Add(f["UltimoMovimiento"] is { } ultimo
                    ? $"La cuenta no tiene asientos en el período. Su último movimiento es del {ultimo}: puede que los movimientos de ese banco se registren en otra cuenta o no se estén cargando. Avisarlo al usuario."
                    : "La cuenta no tiene ningún asiento registrado. Verificar con el usuario si es la cuenta correcta.");
            if (Convert.ToInt32(f["Monedas"] ?? 0) > 1)
                r.Advertencias.Add("La cuenta tiene renglones en más de una moneda (columna Moneda): no sumar importes de monedas distintas.");
            if (cab.Filas[0]["Imputable"] is false)
                r.Advertencias.Add("Es una cuenta título: agrupa otras cuentas y normalmente no tiene asientos propios. Buscar la cuenta imputable.");
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "extracto_bancario", Title = "Extracto bancario importado", ReadOnly = true, Idempotent = true)]
    [Description("Movimientos de los extractos bancarios importados en Conciliación bancaria de AlfaCore para UNA cuenta bancaria y un período: " +
                 "fecha, descripción, referencia, importe (positivo = crédito, negativo = débito), clasificación y si ya están conciliados con la contabilidad. " +
                 "Usarla junto con mayor_cuenta para ver qué falta registrar o conciliar. Si el banco no tiene extractos importados, el usuario " +
                 "tiene que importarlo en Caja y Bancos > Conciliación bancaria (o pasar el extracto en la conversación).")]
    public Task<ToolResponse> ExtractoBancario(
        [Description("Código exacto de la cuenta bancaria (obtenerlo con buscar_cuentas, solo_bancos=true).")] string cuenta,
        [Description("Fecha inicial inclusive, AAAA-MM-DD.")] string desde,
        [Description("Fecha final inclusive, AAAA-MM-DD.")] string hasta,
        [Description("todos, pendientes (sin conciliar) o conciliados. Por defecto: todos.")] string? estado = null,
        CancellationToken ct = default)
        => runner.RunAsync("extracto_bancario", new { cuenta, desde, hasta, estado }, async cfg =>
        {
            var codigo = Parametros.Codigo(cuenta, "cuenta");
            var (d, h) = Parametros.Rango(desde, hasta);
            if ((h - d).TotalDays > 367) throw new ToolUserException("El período puede ser de hasta un año. Pedirlo por partes.");
            var est = Parametros.Opcion(estado, "estado", Estados, "todos");
            var filtroEstado = est switch { "pendientes" => " AND Conciliado = 0", "conciliados" => " AND Conciliado = 1", _ => "" };
            var p = new Dictionary<string, object?> { ["Cuenta"] = codigo, ["Desde"] = d, ["Hasta"] = h };
            var tot = await sql.QueryAsync(cfg, """
                SELECT COUNT(*) AS Movimientos,
                       ISNULL(SUM(CASE WHEN Importe > 0 THEN Importe ELSE 0 END), 0) AS Creditos,
                       ISNULL(SUM(CASE WHEN Importe < 0 THEN -Importe ELSE 0 END), 0) AS Debitos,
                       ISNULL(SUM(Importe), 0) AS Neto,
                       SUM(CASE WHEN Conciliado = 0 THEN 1 ELSE 0 END) AS SinConciliar,
                       ISNULL(SUM(CASE WHEN Conciliado = 0 THEN Importe ELSE 0 END), 0) AS ImporteSinConciliar,
                       COUNT(DISTINCT ImportacionId) AS Extractos
                FROM dir.vw_ExtractoBancario
                WHERE CuentaCodigo = @Cuenta AND Fecha >= @Desde AND Fecha < @Hasta
                """, p, ct, maxFilas: 1);
            var res = await sql.QueryAsync(cfg, $"""
                SELECT Fecha, Descripcion, Referencia, Importe, Saldo, Clasificacion, EstadoRevision, Conciliado,
                       ContraparteNombre, ContraparteCuit, Banco, Archivo, MovimientoId
                FROM dir.vw_ExtractoBancario
                WHERE CuentaCodigo = @Cuenta AND Fecha >= @Desde AND Fecha < @Hasta{filtroEstado}
                ORDER BY Fecha, MovimientoId
                """, p, ct);
            var r = new ToolResponse
            {
                Criterio = "Movimientos de los extractos importados en Conciliación bancaria de AlfaCore (todas las importaciones de la cuenta). " +
                           "Importe > 0 = crédito (ingreso), < 0 = débito (egreso). Totales del período completo, sin el filtro de estado.",
                Filas = res.Filas,
                Truncado = res.Truncado,
                Totales = tot.Filas.FirstOrDefault()
            };
            if (res.Truncado) r.Advertencias.Add($"Se muestran los primeros {res.Filas.Count} movimientos. Pedir un período más corto o estado=pendientes para ver el resto.");
            if (Convert.ToInt32(tot.Filas.FirstOrDefault()?["Movimientos"] ?? 0) == 0)
                r.Advertencias.Add("No hay extractos importados de esta cuenta en el período. Para conciliar, el usuario puede importarlo en Caja y Bancos > Conciliación bancaria o pasar el extracto en la conversación.");
            return r;
        }, ct);
}
