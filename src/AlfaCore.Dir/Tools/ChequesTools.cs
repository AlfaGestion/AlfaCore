using System.ComponentModel;
using AlfaCore.Dir.Infra;
using ModelContextProtocol.Server;

namespace AlfaCore.Dir.Tools;

/// <summary>
/// Cheques de terceros (cartera, depositados, entregados) y cheques propios (pendientes de debitar, debitados), con la misma
/// logica que Alfa Gestion (Agenda > Cheques, Caja y Bancos > Reporte Cheques). Requieren la actualizacion 2026-12-10-002
/// (dir.vw_ChequesTerceros, dir.vw_ChequesPropios). SQL parametrizado; lo interpolado sale de listas cerradas.
/// </summary>
[McpServerToolType]
public sealed class ChequesTools(ToolRunner runner, SqlExecutor sql)
{
    private static string[] EstadosTerceros => ["en_cartera", "depositados", "entregados", "todos"];
    private static string[] EstadosPropios => ["pendientes", "debitados", "todos"];
    private static string[] Agrupaciones => ["ninguno", "semana", "dia", "mes", "banco", "cuenta"];

    // Semana de lunes a domingo: 1900-01-01 fue lunes (no depende de @@DATEFIRST ni del idioma del login).
    private const string InicioSemana = "DATEADD(day, DATEDIFF(day, '19000101', Vencimiento) / 7 * 7, '19000101')";

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "cheques_terceros", Title = "Cheques de terceros", ReadOnly = true, Idempotent = true)]
    [Description("Cheques de terceros recibidos de clientes (incluye eCheqs): los que están en cartera para depositar, los depositados y los " +
                 "entregados a proveedores, con banco, número, importe, vencimiento, cliente que lo dio y destino. Usarla para 'cheques para depositar', " +
                 "'cheques en cartera agrupados por semana', '¿qué cheques vencen esta semana?', '¿a quién le entregué el cheque X?'. " +
                 "Con agrupar_por devuelve subtotales (semana = de lunes a domingo según el vencimiento); sin agrupar, el listado ordenado por vencimiento.")]
    public Task<ToolResponse> ChequesTerceros(
        [Description("en_cartera (para depositar, por defecto), depositados, entregados (a proveedores u otras cuentas) o todos.")] string? estado = null,
        [Description("Opcional: vencimiento desde, AAAA-MM-DD.")] string? vencimiento_desde = null,
        [Description("Opcional: vencimiento hasta, AAAA-MM-DD.")] string? vencimiento_hasta = null,
        [Description("Opcional: parte del nombre o código del cliente que entregó el cheque.")] string? cliente = null,
        [Description("ninguno (listado, por defecto), semana, dia, mes, banco o cuenta (cliente que lo entregó).")] string? agrupar_por = null,
        CancellationToken ct = default)
        => runner.RunAsync("cheques_terceros", new { estado, vencimiento_desde, vencimiento_hasta, cliente, agrupar_por }, async cfg =>
        {
            var est = Parametros.Opcion(estado, "estado", EstadosTerceros, "en_cartera");
            var p = new Dictionary<string, object?>();
            var cond = new List<string>();
            cond.Add(est switch
            {
                "en_cartera" => "Estado = N'EnCartera'",
                "depositados" => "Estado = N'Depositado'",
                "entregados" => "Estado = N'Entregado'",
                _ => "1 = 1"
            });
            FiltroVencimiento(vencimiento_desde, vencimiento_hasta, p, cond);
            if (!string.IsNullOrWhiteSpace(cliente))
            {
                var palabras = Parametros.Palabras(cliente, "cliente");
                for (var i = 0; i < palabras.Length; i++)
                {
                    p[$"C{i}"] = Parametros.Contiene(palabras[i]);
                    cond.Add($"(ClienteNombre LIKE @C{i} OR ClienteCodigo LIKE @C{i})");
                }
            }
            var criterio = "Cheques de terceros con la lógica de Alfa Gestión: un cheque sale de cartera cuando se registra su salida (mismo número, banco e importe). " +
                           "Depositado = salió a una cuenta bancaria; Entregado = salió a un proveedor u otra cuenta. Importes en pesos. " +
                           "Clearing = días de acreditación después del vencimiento.";
            var r = await Consultar(cfg, "dir.vw_ChequesTerceros", cond, p, agrupar_por, "ClienteCodigo + N' - ' + ClienteNombre", criterio,
                "Vencimiento, Importe, Numero, BancoNombre, ClienteNombre, Estado, FechaIngreso, Clearing, CarteraNombre, DestinoNombre, FechaSalida, Detalle, ComprobanteIngreso",
                est == "en_cartera" ? "No hay cheques de terceros en cartera con esos filtros." : "No hay cheques con esos filtros.", ct);
            if (est == "en_cartera")
            {
                // Un cheque se puede presentar hasta 30 dias despues del vencimiento: los mas viejos casi seguro salieron sin registrarse.
                var pv = new Dictionary<string, object?>(p) { ["Limite"] = DateTime.Today.AddDays(-30) };
                var viejos = await sql.QueryAsync(cfg, $"""
                    SELECT COUNT(*) AS Cheques, ISNULL(SUM(Importe), 0) AS Importe FROM dir.vw_ChequesTerceros
                    WHERE {string.Join(" AND ", cond)} AND Vencimiento < @Limite
                    """, pv, ct, maxFilas: 1);
                var n = Convert.ToInt32(viejos.Filas.FirstOrDefault()?["Cheques"] ?? 0);
                if (n > 0)
                    r.Advertencias.Add($"{n} cheque(s) en cartera por {Convert.ToDecimal(viejos.Filas[0]["Importe"]):N2} vencieron hace más de 30 días " +
                                       "(plazo para presentarlos): probablemente ya se depositaron, entregaron o rechazaron sin registrar la salida. " +
                                       "Mostrarlos aparte y avisar al usuario que los revise en Alfa Gestión; no sumarlos como cheques para depositar.");
            }
            return r;
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    [McpServerTool(Name = "cheques_propios", Title = "Cheques propios emitidos", ReadOnly = true, Idempotent = true)]
    [Description("Cheques propios emitidos (cheques de pago diferido de la empresa): los pendientes de debitar y los ya debitados, con banco, número, " +
                 "importe, fecha de emisión, vencimiento y beneficiario. Usarla para '¿qué cheques míos vencen esta semana / este mes?', " +
                 "'cuánto tengo que cubrir en el banco por cheques diferidos', 'cheques emitidos a X'. " +
                 "Con agrupar_por devuelve subtotales (semana = de lunes a domingo según el vencimiento); sin agrupar, el listado ordenado por vencimiento.")]
    public Task<ToolResponse> ChequesPropios(
        [Description("pendientes (por defecto: sin debitar), debitados o todos.")] string? estado = null,
        [Description("Opcional: vencimiento desde, AAAA-MM-DD.")] string? vencimiento_desde = null,
        [Description("Opcional: vencimiento hasta, AAAA-MM-DD.")] string? vencimiento_hasta = null,
        [Description("Opcional: parte del nombre o código del beneficiario (proveedor).")] string? beneficiario = null,
        [Description("ninguno (listado, por defecto), semana, dia, mes, banco o cuenta (beneficiario).")] string? agrupar_por = null,
        CancellationToken ct = default)
        => runner.RunAsync("cheques_propios", new { estado, vencimiento_desde, vencimiento_hasta, beneficiario, agrupar_por }, async cfg =>
        {
            var est = Parametros.Opcion(estado, "estado", EstadosPropios, "pendientes");
            var p = new Dictionary<string, object?>();
            var cond = new List<string>
            {
                est switch { "pendientes" => "Estado = N'Pendiente'", "debitados" => "Estado = N'Debitado'", _ => "1 = 1" }
            };
            FiltroVencimiento(vencimiento_desde, vencimiento_hasta, p, cond);
            if (!string.IsNullOrWhiteSpace(beneficiario))
            {
                var palabras = Parametros.Palabras(beneficiario, "beneficiario");
                for (var i = 0; i < palabras.Length; i++)
                {
                    p[$"B{i}"] = Parametros.Contiene(palabras[i]);
                    cond.Add($"(BeneficiarioNombre LIKE @B{i} OR BeneficiarioCodigo LIKE @B{i})");
                }
            }
            var criterio = "Cheques propios de las cuentas de cheques diferidos, con la lógica de la Agenda de Alfa Gestión: Pendiente = sin conciliar " +
                           "(no debitado) y sin fecha de presentación; Debitado = ya conciliado con el banco. Rechazado = marcado como rechazado. Importes en pesos.";
            return await Consultar(cfg, "dir.vw_ChequesPropios", cond, p, agrupar_por, "BeneficiarioCodigo + N' - ' + BeneficiarioNombre", criterio,
                "Vencimiento, Importe, Numero, BancoNombre, BeneficiarioNombre, Estado, FechaEmision, FechaDebito, Rechazado, CuentaNombre, Detalle, Comprobante",
                est == "pendientes" ? "No hay cheques propios pendientes de debitar con esos filtros." : "No hay cheques con esos filtros.", ct);
        }, ct);

    // ------------------------------------------------------------------------------------------------------------------
    private static void FiltroVencimiento(string? desde, string? hasta, Dictionary<string, object?> p, List<string> cond)
    {
        if (!string.IsNullOrWhiteSpace(desde)) { p["VtoDesde"] = Parametros.Fecha(desde, "vencimiento_desde"); cond.Add("Vencimiento >= @VtoDesde"); }
        if (!string.IsNullOrWhiteSpace(hasta)) { p["VtoHasta"] = Parametros.Fecha(hasta, "vencimiento_hasta").AddDays(1); cond.Add("Vencimiento < @VtoHasta"); }
        if (p.TryGetValue("VtoDesde", out var d) && p.TryGetValue("VtoHasta", out var h) && (DateTime)h! <= (DateTime)d!)
            throw new ToolUserException("'vencimiento_hasta' es anterior a 'vencimiento_desde'.");
    }

    private async Task<ToolResponse> Consultar(McpRuntimeSettings cfg, string vista, List<string> cond, Dictionary<string, object?> p, string? agruparPor,
        string exprCuenta, string criterio, string columnas, string sinDatos, CancellationToken ct)
    {
        var grupo = Parametros.Opcion(agruparPor, "agrupar_por", Agrupaciones, "ninguno");
        var where = string.Join(" AND ", cond);
        var tot = await sql.QueryAsync(cfg, $"""
            SELECT COUNT(*) AS Cheques, ISNULL(SUM(Importe), 0) AS Importe, MIN(Vencimiento) AS PrimerVencimiento, MAX(Vencimiento) AS UltimoVencimiento
            FROM {vista} WHERE {where}
            """, p, ct, maxFilas: 1);
        var r = new ToolResponse { Criterio = criterio, Totales = tot.Filas.FirstOrDefault() };
        if (grupo == "ninguno")
        {
            var res = await sql.QueryAsync(cfg, $"SELECT {columnas} FROM {vista} WHERE {where} ORDER BY Vencimiento, Numero", p, ct);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            if (res.Truncado) r.Advertencias.Add($"Se muestran los primeros {res.Filas.Count} cheques; los totales son de todos. Acotar por vencimiento o agrupar.");
        }
        else
        {
            var (clave, desde, hasta) = grupo switch
            {
                "semana" => (InicioSemana, InicioSemana, $"DATEADD(day, 6, {InicioSemana})"),
                "dia" => ("DATEADD(day, DATEDIFF(day, 0, Vencimiento), 0)", "MIN(Vencimiento)", "MAX(Vencimiento)"),
                "mes" => ("CONVERT(char(7), Vencimiento, 120)", "MIN(Vencimiento)", "MAX(Vencimiento)"),
                "banco" => ("BancoCodigo + N' - ' + BancoNombre", "MIN(Vencimiento)", "MAX(Vencimiento)"),
                _ => (exprCuenta, "MIN(Vencimiento)", "MAX(Vencimiento)")
            };
            // En semana, Desde/Hasta son los limites de la semana; en el resto, el primer y el ultimo vencimiento del grupo.
            var orden = grupo is "semana" or "dia" or "mes" ? "Grupo" : "Importe DESC";
            var res = await sql.QueryAsync(cfg, $"""
                SELECT {clave} AS Grupo, {desde} AS Desde, {hasta} AS Hasta,
                       COUNT(*) AS Cheques, SUM(Importe) AS Importe
                FROM {vista} WHERE {where}
                GROUP BY {clave}
                ORDER BY {orden}
                """, p, ct);
            r.Filas = res.Filas;
            r.Truncado = res.Truncado;
            r.Criterio += grupo == "semana" ? " Agrupado por semana de vencimiento (lunes a domingo): Desde/Hasta son los días de la semana." : $" Agrupado por {grupo}.";
        }
        if (Convert.ToInt32(r.Totales?["Cheques"] ?? 0) == 0) r.Advertencias.Add(sinDatos);
        return r;
    }
}
