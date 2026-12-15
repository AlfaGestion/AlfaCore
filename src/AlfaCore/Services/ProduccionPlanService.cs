using System.Globalization;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IProduccionPlanService
{
    /// <summary>Valores por defecto del plan leídos de TA_CONFIGURACION (semanas de venta esperada, días de anticipo...).</summary>
    Task<ProduccionPlanFiltro> GetDefaultsAsync(CancellationToken ct = default);
    Task<ProduccionPlan> GetPlanAsync(ProduccionPlanFiltro filtro, CancellationToken ct = default);
    /// <summary>Materias primas necesarias para fabricar las cantidades indicadas (un nivel de fórmula) contra su stock.</summary>
    Task<IReadOnlyList<ProduccionPlanInsumo>> CalcularInsumosAsync(IReadOnlyList<ProduccionPlanLinea> lineas, CancellationToken ct = default);
    /// <summary>Guarda la tanda y el sector de cada artículo (PROD_ARTICULO).</summary>
    Task<int> GuardarArticulosAsync(IReadOnlyList<ProduccionArticuloConfig> items, CancellationToken ct = default);
}

/// <summary>
/// Plan de producción: cuántas unidades fabricar de cada artículo con marca PRODUCCION para una fecha. Solo lectura sobre
/// los comprobantes; lo único que escribe es PROD_ARTICULO (tanda y sector). Reglas en <see cref="ProduccionPlanCalculo"/>.
/// </summary>
public sealed class ProduccionPlanService(
    ISessionService sessionService, IAppUserSessionService appUserSession,
    IPermissionService permissions, IAppEventService events) : IProduccionPlanService
{
    public const string MenuKey = "D80-PRODPLAN";
    public const string ClaveSemanas = "PROD_SEMANAS_VENTA_ESPERADA";
    public const string ClaveUsaVentaEsperada = "PROD_USA_VENTA_ESPERADA";
    public const string ClaveDiasAnticipo = "PROD_DIAS_ANTICIPO_PLAN";
    public const string ClaveDiasAtrasados = "PROD_DIAS_ATRASADOS_PLAN";
    private const string Modulo = "ProduccionPlan";

    public Task<ProduccionPlanFiltro> GetDefaultsAsync(CancellationToken ct = default)
        => EjecutarAsync("Defaults", async (cn, token) =>
        {
            var semanas = EntOrDefault(await ConfigAsync(cn, ClaveSemanas, token), 4, 1, 52);
            var anticipo = EntOrDefault(await ConfigAsync(cn, ClaveDiasAnticipo, token), 0, 0, 30);
            var usa = !string.Equals((await ConfigAsync(cn, ClaveUsaVentaEsperada, token)).Trim(), "NO", StringComparison.OrdinalIgnoreCase);
            return new ProduccionPlanFiltro { Fecha = DateTime.Today.AddDays(1), SemanasVentaEsperada = semanas, DiasAnticipo = anticipo, UsaVentaEsperada = usa };
        }, ct);

    public Task<ProduccionPlan> GetPlanAsync(ProduccionPlanFiltro filtro, CancellationToken ct = default)
        => EjecutarAsync("Plan", async (cn, token) =>
        {
            var fecha = filtro.Fecha.Date;
            var semanas = Math.Clamp(filtro.SemanasVentaEsperada, 1, 52);
            var anticipo = Math.Clamp(filtro.DiasAnticipo, 0, 30);
            var atrasados = EntOrDefault(await ConfigAsync(cn, ClaveDiasAtrasados, token), 7, 0, 90);
            var plan = new ProduccionPlan { Fecha = fecha };

            var tieneConfig = await ExisteAsync(cn, "dbo.PROD_ARTICULO", token);
            var tieneEstado = await ExisteAsync(cn, "dbo.PROD_PEDIDO_ESTADO", token);
            var tieneRubros = await ExisteAsync(cn, "dbo.PROD_RUBRO_SECTOR", token);
            var articulos = (await cn.QueryAsync<ProduccionPlanLinea>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(a.IDARTICULO)) AS Articulo, LTRIM(RTRIM(ISNULL(a.DESCRIPCION, ''))) AS Descripcion,
                       LTRIM(RTRIM(ISNULL(a.IDUNIDAD, ''))) AS Unidad,
                       CONVERT(decimal(18,4), ISNULL(a.PUNTOPEDIDO, 0)) AS Minimo,
                       {(tieneConfig ? "CONVERT(decimal(18,4), ISNULL(p.Tanda, 0)) AS Tanda, LTRIM(RTRIM(ISNULL(p.Sector, N''))) AS SectorPropio" : "CONVERT(decimal(18,4), 0) AS Tanda, N'' AS SectorPropio")},
                       {(tieneRubros ? "LTRIM(RTRIM(ISNULL(rs.Sector, N'')))" : "N''")} AS SectorRubro
                FROM dbo.V_MA_ARTICULOS a
                {(tieneConfig ? "LEFT JOIN dbo.PROD_ARTICULO p ON LTRIM(RTRIM(p.Articulo)) = LTRIM(RTRIM(a.IDARTICULO))" : "")}
                {(tieneRubros ? "LEFT JOIN dbo.PROD_RUBRO_SECTOR rs ON LTRIM(RTRIM(rs.Rubro)) = LTRIM(RTRIM(a.IDRUBRO))" : "")}
                WHERE UPPER(LTRIM(RTRIM(ISNULL(a.PROCEDENCIA, '')))) = 'PRODUCCION' AND ISNULL(a.SUSPENDIDO, 0) = 0
                ORDER BY a.DESCRIPCION;
                """, commandTimeout: 60, cancellationToken: token))).AsList();
            if (articulos.Count == 0)
            {
                plan.Avisos.Add("No hay artículos con la marca de producción. Marcá en la Fórmula del artículo «Artículo de producción» para que entren al plan.");
                return plan;
            }
            foreach (var a in articulos) a.Sector = ProduccionSectorCalculo.Efectivo(a.SectorPropio, a.SectorRubro);
            // El sector se filtra al final: la demanda baja de una receta a otra aunque estén en sectores distintos.
            var ids = articulos.Select(x => x.Articulo).ToArray();

            var pedidos = (await cn.QueryAsync<(string Articulo, decimal Cantidad)>(new CommandDefinition($"""
                    SELECT LTRIM(RTRIM(i.IDARTICULO)) AS Articulo, SUM(ISNULL(i.CANTIDAD, 0)) AS Cantidad
                    FROM dbo.V_MV_CPTE c
                    JOIN dbo.V_MV_CPTEINSUMOS i ON LTRIM(RTRIM(i.TC)) = 'NP' AND LTRIM(RTRIM(i.IDCOMPROBANTE)) = LTRIM(RTRIM(c.IDCOMPROBANTE)) AND ISNULL(i.IDCOMPLEMENTO, 0) = 0
                    WHERE LTRIM(RTRIM(c.TC)) = 'NP' AND ISNULL(c.IDCOMPLEMENTO, 0) = 0 AND ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.BLOQUEADA, 0) = 0
                      AND ISNULL(c.FINALIZADA, 0) = 0 AND ISNULL(c.CERRADA, 0) = 0
                      AND c.FECHAENTREGA >= DATEADD(day, -@Atrasados, @Fecha) AND c.FECHAENTREGA < DATEADD(day, @Anticipo + 1, @Fecha)
                      {(tieneEstado ? """
                      AND NOT EXISTS (SELECT 1 FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = c.ID AND e.Estado = 3
                                      AND e.IdEstado = (SELECT MAX(e2.IdEstado) FROM dbo.PROD_PEDIDO_ESTADO e2 WHERE e2.IdCpte = c.ID))
                      """ : "")}
                    GROUP BY LTRIM(RTRIM(i.IDARTICULO));
                """, new { Fecha = fecha, Anticipo = anticipo, Atrasados = atrasados }, commandTimeout: 90, cancellationToken: token)))
                .GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad), StringComparer.OrdinalIgnoreCase);

            var venta = new Dictionary<string, decimal>();
            if (filtro.UsaVentaEsperada)
            {
                venta = (await cn.QueryAsync<(string Articulo, decimal Cantidad)>(new CommandDefinition($"""
                    WITH t AS (
                        SELECT LTRIM(RTRIM(CODIGO)) AS TC FROM dbo.V_TA_CPTE WHERE UPPER(LTRIM(RTRIM(ISNULL(SISTEMA, '')))) = 'VENTAS'
                        UNION SELECT '{StockComprobanteReglas.TcInsumos}'
                    )
                    SELECT LTRIM(RTRIM(m.IDArticulo)), SUM(-ISNULL(m.CantidadUD, 0))
                    FROM dbo.V_MV_STOCK m JOIN t ON t.TC = LTRIM(RTRIM(m.TC))
                    WHERE ISNULL(m.Anulado, 0) = 0 AND LTRIM(RTRIM(m.IDArticulo)) IN @Ids
                      AND m.FECHA >= DATEADD(day, -7 * @Semanas, @Fecha) AND m.FECHA < @Fecha
                      AND DATEDIFF(day, CONVERT(date, m.FECHA), @Fecha) % 7 = 0
                    GROUP BY LTRIM(RTRIM(m.IDArticulo));
                    """, new { Ids = ids, Fecha = fecha, Semanas = semanas }, commandTimeout: 120, cancellationToken: token)))
                    .ToDictionary(x => x.Articulo, x => ProduccionPlanCalculo.VentaEsperada(x.Cantidad, semanas));
            }

            var stock = (await cn.QueryAsync<(string Articulo, decimal Saldo)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDArticulo)), SUM(ISNULL(CantidadUD, 0)) FROM dbo.V_MV_STOCK
                WHERE ISNULL(Anulado, 0) = 0 AND LTRIM(RTRIM(IDArticulo)) IN @Ids GROUP BY LTRIM(RTRIM(IDArticulo));
                """, new { Ids = ids }, commandTimeout: 90, cancellationToken: token))).ToDictionary(x => x.Articulo, x => x.Saldo);

            // OP pendientes: órdenes propias (PROD_OP) planificadas o en producción; cuentan por su cantidad planificada.
            var op = !await ExisteAsync(cn, "dbo.PROD_OP", token) || !await ExisteAsync(cn, "dbo.PROD_OP_LINEA", token)
                ? new Dictionary<string, decimal>()
                : (await cn.QueryAsync<(string Articulo, decimal Cantidad)>(new CommandDefinition("""
                    SELECT LTRIM(RTRIM(l.Articulo)), SUM(ISNULL(l.CantidadPlan, 0))
                    FROM dbo.PROD_OP o JOIN dbo.PROD_OP_LINEA l ON l.IdOp = o.IdOp
                    WHERE o.Estado IN (0, 1) AND LTRIM(RTRIM(l.Articulo)) IN @Ids
                    GROUP BY LTRIM(RTRIM(l.Articulo));
                    """, new { Ids = ids }, commandTimeout: 60, cancellationToken: token))).ToDictionary(x => x.Articulo, x => x.Cantidad);

            foreach (var a in articulos)
            {
                a.VentaEsperada = venta.GetValueOrDefault(a.Articulo);
                a.Stock = stock.GetValueOrDefault(a.Articulo);
                a.OpPendientes = op.GetValueOrDefault(a.Articulo);
            }
            // Packs (fórmula sin marca de producción) y recetas: la demanda baja de pack a receta y de receta a receta.
            var formulas = await LeerFormulasAsync(cn, ids, token);
            var pendientes = pedidos.Keys.Where(x => !ids.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
            var leidos = new HashSet<string>(ids.Concat(pendientes), StringComparer.OrdinalIgnoreCase);
            for (var nivel = 0; pendientes.Length > 0 && nivel < ProduccionPlanCalculo.MaxNivelesDemanda; nivel++)
            {
                var filas = await LeerFormulasAsync(cn, pendientes, token);
                formulas.AddRange(filas);
                pendientes = filas.Select(x => x.Insumo).Where(leidos.Add).ToArray();
            }
            plan.Avisos.AddRange(ProduccionPlanCalculo.ExplotarDemanda(articulos, pedidos, formulas, await LeerEquivalenciasAsync(cn, ids, token)));

            var sectorFiltro = filtro.Sector.Trim();
            plan.Lineas = articulos
                .Where(x => sectorFiltro.Length == 0 || string.Equals(x.Sector, sectorFiltro, StringComparison.OrdinalIgnoreCase))
                .Where(x => x.Pedidos > 0 || x.ParaOtros > 0 || x.VentaEsperada > 0 || x.Minimo > 0 || x.OpPendientes > 0)
                .OrderByDescending(x => x.AProducir).ThenBy(x => x.Descripcion).ToList();
            var negativos = plan.Lineas.Count(x => x.StockNegativo);
            if (negativos > 0)
                plan.Avisos.Add($"{negativos} artículos tienen stock negativo: se tomó como 0. Hasta ordenar el stock (inventario inicial o una OP confirmada) la propuesta puede quedar por encima de lo necesario.");
            if (plan.Lineas.Count > 0 && plan.Lineas.All(x => x.Minimo == 0))
                plan.Avisos.Add("Ningún artículo tiene stock mínimo cargado: la propuesta sale solo de pedidos y venta esperada.");
            plan.Insumos = (await CalcularInsumosCoreAsync(cn, plan.Lineas, token)).ToList();
            return plan;
        }, ct);

    public Task<IReadOnlyList<ProduccionPlanInsumo>> CalcularInsumosAsync(IReadOnlyList<ProduccionPlanLinea> lineas, CancellationToken ct = default)
        => EjecutarAsync("Insumos", async (cn, token) => await CalcularInsumosCoreAsync(cn, lineas, token), ct);

    private const int MaxNiveles = 10;

    private static async Task<IReadOnlyList<ProduccionPlanInsumo>> CalcularInsumosCoreAsync(SqlConnection cn, IEnumerable<ProduccionPlanLinea> lineas, CancellationToken ct)
    {
        var cantidades = lineas.Where(x => x.AProducir > 0).GroupBy(x => x.Articulo).ToDictionary(g => g.Key, g => g.Sum(x => x.AProducir));
        if (cantidades.Count == 0) return [];
        // Se leen las fórmulas nivel por nivel hasta que no aparezcan artículos nuevos.
        var renglones = new List<FormulaRenglon>();
        var leidos = new HashSet<string>(cantidades.Keys, StringComparer.OrdinalIgnoreCase);
        var pendientes = leidos.ToArray();
        for (var nivel = 0; pendientes.Length > 0 && nivel < MaxNiveles; nivel++)
        {
            var filas = await LeerFormulasAsync(cn, pendientes, ct);
            renglones.AddRange(filas);
            pendientes = filas.Select(x => x.Insumo).Where(leidos.Add).ToArray();
        }
        if (renglones.Count == 0) return [];

        var ids = renglones.Select(x => x.Insumo).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var porPorcentaje = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.V_MA_ARTICULOS', N'InsumosPorPorcentaje') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) == 1;
        var datos = new Dictionary<string, InsumoDatos>(StringComparer.OrdinalIgnoreCase);
        var equivalencias = await LeerEquivalenciasAsync(cn, ids, ct);
        foreach (var lote in ids.Chunk(1000))
        {
            var articulos = await cn.QueryAsync<(string Articulo, string Descripcion, string Unidad, decimal Stock, int PorPorcentaje)>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(a.IDARTICULO)), LTRIM(RTRIM(ISNULL(a.DESCRIPCION, ''))), LTRIM(RTRIM(ISNULL(a.IDUNIDAD, ''))),
                       CONVERT(decimal(18,4), ISNULL((SELECT SUM(ISNULL(s.CantidadUD, 0)) FROM dbo.V_MV_STOCK s
                                                      WHERE ISNULL(s.Anulado, 0) = 0 AND LTRIM(RTRIM(s.IDArticulo)) = LTRIM(RTRIM(a.IDARTICULO))), 0)),
                       {(porPorcentaje ? "CONVERT(int, ISNULL(a.InsumosPorPorcentaje, 0))" : "0")}
                FROM dbo.V_MA_ARTICULOS a
                WHERE LTRIM(RTRIM(a.IDARTICULO)) IN @Ids;
                """, new { Ids = lote }, commandTimeout: 120, cancellationToken: ct));
            foreach (var a in articulos) datos[a.Articulo] = new InsumoDatos(a.Descripcion, a.Unidad, a.Stock, a.PorPorcentaje != 0);
        }
        return ProduccionPlanCalculo.AbrirFormulas(cantidades, renglones, datos, equivalencias);
    }

    /// <summary>Renglones de fórmula de los artículos indicados (V_MA_INSUMOS), de a lotes para no pasar el tope de parámetros.</summary>
    private static async Task<List<FormulaRenglon>> LeerFormulasAsync(SqlConnection cn, IEnumerable<string> ids, CancellationToken ct)
    {
        var filas = new List<FormulaRenglon>();
        foreach (var lote in ids.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(500))
            filas.AddRange(await cn.QueryAsync<FormulaRenglon>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IdArticulo)) AS Padre, LTRIM(RTRIM(IdArticuloInsumo)) AS Insumo,
                       CONVERT(decimal(18,6), ISNULL(Cantidad, 0)) AS Cantidad, LTRIM(RTRIM(ISNULL(IdUnidadInsumo, ''))) AS Unidad
                FROM dbo.V_MA_INSUMOS
                WHERE LTRIM(RTRIM(IdArticulo)) IN @Ids AND ISNULL(Cantidad, 0) <> 0 AND LEFT(LTRIM(IdArticuloInsumo), 1) <> '*';
                """, new { Ids = lote }, commandTimeout: 120, cancellationToken: ct)));
        return filas;
    }

    /// <summary>Equivalencias de unidad (S_TA_EQUIV) de los artículos indicados; vacío si la base no tiene la tabla.</summary>
    private static async Task<List<UnidadEquivalencia>> LeerEquivalenciasAsync(SqlConnection cn, IEnumerable<string> ids, CancellationToken ct)
    {
        var filas = new List<UnidadEquivalencia>();
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.S_TA_EQUIV') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) != 1) return filas;
        foreach (var lote in ids.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(1000))
            filas.AddRange(await cn.QueryAsync<UnidadEquivalencia>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDARTICULO)) AS Articulo, LTRIM(RTRIM(IDUNIDAD)) AS Unidad,
                       LTRIM(RTRIM(IDUNIDAD_EQUIV)) AS UnidadEquiv, CONVERT(decimal(18,6), COEFICIENTE) AS Coeficiente
                FROM dbo.S_TA_EQUIV WHERE LTRIM(RTRIM(IDARTICULO)) IN @Ids AND COEFICIENTE > 0;
                """, new { Ids = lote }, cancellationToken: ct)));
        return filas;
    }

    public Task<int> GuardarArticulosAsync(IReadOnlyList<ProduccionArticuloConfig> items, CancellationToken ct = default)
        => EjecutarAsync("GuardarArticulos", async (cn, token) =>
        {
            if (items is null || items.Count == 0) return 0;
            if (items.Count > 500) throw new CargaComprobantesReglaException("Se pueden guardar hasta 500 artículos por vez.");
            if (!await ExisteAsync(cn, "dbo.PROD_ARTICULO", token))
                throw new CargaComprobantesReglaException("La base activa no tiene la configuración de producción. Aplicá el update 2026-12-11-005.");
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            var n = 0;
            foreach (var x in items)
            {
                var tanda = Math.Max(x.Tanda, 0m);
                n += await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.PROD_ARTICULO SET Tanda = @Tanda, Sector = @Sector, FechaHora = GETDATE() WHERE LTRIM(RTRIM(Articulo)) = @Articulo;
                    IF @@ROWCOUNT = 0 INSERT INTO dbo.PROD_ARTICULO (Articulo, Tanda, Sector, FechaHora) VALUES (@Articulo, @Tanda, @Sector, GETDATE());
                    """, new { Articulo = x.Articulo.Trim(), Tanda = tanda, Sector = (x.Sector ?? "").Trim() }, tx, cancellationToken: token));
            }
            await tx.CommitAsync(token);
            await events.LogAuditAsync(Modulo, "GuardarArticulos", "PROD_ARTICULO", "", $"Se guardó la tanda/sector de {items.Count} artículos.",
                new { Usuario = appUserSession.GetCurrentUserName().Trim(), Cantidad = items.Count }, token);
            return items.Count;
        }, ct);

    private static async Task<bool> ExisteAsync(SqlConnection cn, string objeto, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(@O, N'U') IS NULL THEN 0 ELSE 1 END;", new { O = objeto }, cancellationToken: ct)) == 1;

    private static async Task<string> ConfigAsync(SqlConnection cn, string clave, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(varchar(max), ValorAux), ''), VALOR))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = clave.ToUpperInvariant() }, cancellationToken: ct)) ?? "";

    private static int EntOrDefault(string valor, int porDefecto, int min, int max)
        => int.TryParse(valor.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n : porDefecto;

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, CancellationToken, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessionService, appUserSession, out _))
            throw new CargaComprobantesReglaException("Ingresá con un usuario autorizado en la base activa.");
        var user = appUserSession.GetCurrentUserName().Trim();
        var system = appUserSession.CurrentUser?.SystemCode ?? string.Empty;
        try
        {
            await using var cn = new SqlConnection(sessionService.GetConnectionString());
            await cn.OpenAsync(ct);
            if (!await permissions.HasAccessAsync(MenuKey, ct))
            {
                var restringido = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                    SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.TA_TAREAS
                        WHERE UPPER(LTRIM(RTRIM(USUARIO)))=UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(SISTEMA)))=UPPER(@Sistema) AND ISNULL(TAREA,'')<>'')
                        OR EXISTS(SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB
                        WHERE UPPER(LTRIM(RTRIM(USUARIO)))=UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(SISTEMA)))=UPPER(@Sistema) AND ISNULL(Clave,'')<>'')
                        THEN 1 ELSE 0 END;
                    """, new { Usuario = user, Sistema = system }, commandTimeout: 5, cancellationToken: ct));
                if (restringido != 0) throw new CargaComprobantesReglaException("Tu usuario no tiene acceso al plan de producción.");
            }
            return await operacion(cn, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (CargaComprobantesReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudo calcular el plan de producción. Volvé a intentar.";
            var code = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            throw new AppUserFacingException(mensaje, code, ex);
        }
    }
}
