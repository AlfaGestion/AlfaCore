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
    /// <summary>Planificación de mostrador: encargos, venta de referencia (evento o promedio), stock y tanda de cada artículo.</summary>
    Task<ProduccionMostrador> GetMostradorAsync(ProduccionMostradorFiltro filtro, CancellationToken ct = default);
    Task<IReadOnlyList<ProduccionEvento>> ListarEventosAsync(CancellationToken ct = default);
    /// <summary>Alta o modificación de un evento; devuelve su id.</summary>
    Task<int> GuardarEventoAsync(ProduccionEvento evento, CancellationToken ct = default);
    Task EliminarEventoAsync(int idEvento, CancellationToken ct = default);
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
    public const string ClaveMostradorSinEncargos = "PROD_MOSTRADOR_SIN_ENCARGOS";
    public const string ClaveDiasAnticipo = "PROD_DIAS_ANTICIPO_PLAN";
    public const string ClaveDiasAtrasados = "PROD_DIAS_ATRASADOS_PLAN";
    private const string Modulo = "ProduccionPlan";

    public Task<ProduccionPlanFiltro> GetDefaultsAsync(CancellationToken ct = default)
        => EjecutarAsync("Defaults", async (cn, token) =>
        {
            var semanas = EntOrDefault(await ConfigAsync(cn, ClaveSemanas, token), 4, 1, 52);
            var anticipo = EntOrDefault(await ConfigAsync(cn, ClaveDiasAnticipo, token), 0, 0, 30);
            var usa = !string.Equals((await ConfigAsync(cn, ClaveUsaVentaEsperada, token)).Trim(), "NO", StringComparison.OrdinalIgnoreCase);
            var sinEnc = !string.Equals((await ConfigAsync(cn, ClaveMostradorSinEncargos, token)).Trim(), "NO", StringComparison.OrdinalIgnoreCase);
            return new ProduccionPlanFiltro { Fecha = DateTime.Today.AddDays(1), SemanasVentaEsperada = semanas, DiasAnticipo = anticipo, UsaVentaEsperada = usa, MostradorSinEncargos = sinEnc };
        }, ct);

    public Task<ProduccionPlan> GetPlanAsync(ProduccionPlanFiltro filtro, CancellationToken ct = default)
        => EjecutarAsync("Plan", async (cn, token) =>
        {
            var fecha = filtro.Fecha.Date;
            var semanas = Math.Clamp(filtro.SemanasVentaEsperada, 1, 52);
            var anticipo = Math.Clamp(filtro.DiasAnticipo, 0, 30);
            var atrasados = EntOrDefault(await ConfigAsync(cn, ClaveDiasAtrasados, token), 7, 0, 90);
            var turno = NormalizarTurno(filtro.Turno);
            var corte = EntOrDefault(await ConfigAsync(cn, PedidoSectorService.ClaveHoraCorte, token), PedidoSectorCalculo.HoraCorteTurnoPorDefecto, 1, 23);
            var plan = new ProduccionPlan { Fecha = fecha, Turno = turno, CalculadoEn = await cn.ExecuteScalarAsync<DateTime>(new CommandDefinition("SELECT GETDATE();", cancellationToken: token)) };

            var tieneConfig = await ExisteAsync(cn, "dbo.PROD_ARTICULO", token);
            var tieneEstado = await ExisteAsync(cn, "dbo.PROD_PEDIDO_ESTADO", token);
            var tieneRubros = await ExisteAsync(cn, "dbo.PROD_RUBRO_SECTOR", token);
            var tieneFamilias = await ProduccionSectorService.HaySectorPorFamiliaAsync(cn, token);
            var articulos = (await cn.QueryAsync<ProduccionPlanLinea>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(a.IDARTICULO)) AS Articulo, LTRIM(RTRIM(ISNULL(a.DESCRIPCION, ''))) AS Descripcion,
                       LTRIM(RTRIM(ISNULL(a.IDUNIDAD, ''))) AS Unidad,
                       CONVERT(decimal(18,4), ISNULL(a.PUNTOPEDIDO, 0)) AS Minimo,
                       {(tieneConfig ? "CONVERT(decimal(18,4), ISNULL(p.Tanda, 0)) AS Tanda, LTRIM(RTRIM(ISNULL(p.Sector, N''))) AS SectorPropio" : "CONVERT(decimal(18,4), 0) AS Tanda, N'' AS SectorPropio")},
                       {ProduccionSectorService.SqlSectorPorDefecto(tieneFamilias, tieneRubros, "a", "rs")} AS SectorRubro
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

            var pedidosFilas = (await cn.QueryAsync<(string Articulo, decimal Cantidad, int EsTarde)>(new CommandDefinition($"""
                    SELECT LTRIM(RTRIM(i.IDARTICULO)) AS Articulo, SUM(ISNULL(i.CANTIDAD, 0)) AS Cantidad,
                           CASE WHEN c.FECHAENTREGA < @Fecha THEN 0
                                WHEN c.FECHAENTREGA >= DATEADD(day, 1, @Fecha) THEN 1
                                WHEN DATEPART(hour, c.FECHAENTREGA) < @Corte THEN 0 ELSE 1 END AS EsTarde
                    FROM dbo.V_MV_CPTE c
                    JOIN dbo.V_MV_CPTEINSUMOS i ON LTRIM(RTRIM(i.TC)) = 'NP' AND LTRIM(RTRIM(i.IDCOMPROBANTE)) = LTRIM(RTRIM(c.IDCOMPROBANTE)) AND ISNULL(i.IDCOMPLEMENTO, 0) = 0
                    WHERE LTRIM(RTRIM(c.TC)) = 'NP' AND ISNULL(c.IDCOMPLEMENTO, 0) = 0 AND ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.BLOQUEADA, 0) = 0
                      AND ISNULL(c.FINALIZADA, 0) = 0 AND ISNULL(c.CERRADA, 0) = 0
                      AND c.FECHAENTREGA >= DATEADD(day, -@Atrasados, @Fecha) AND c.FECHAENTREGA < DATEADD(day, @Anticipo + 1, @Fecha)
                      {(tieneEstado ? """
                      AND NOT EXISTS (SELECT 1 FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = c.ID AND e.Estado = 3
                                      AND e.IdEstado = (SELECT MAX(e2.IdEstado) FROM dbo.PROD_PEDIDO_ESTADO e2 WHERE e2.IdCpte = c.ID))
                      """ : "")}
                    GROUP BY LTRIM(RTRIM(i.IDARTICULO)),
                           CASE WHEN c.FECHAENTREGA < @Fecha THEN 0
                                WHEN c.FECHAENTREGA >= DATEADD(day, 1, @Fecha) THEN 1
                                WHEN DATEPART(hour, c.FECHAENTREGA) < @Corte THEN 0 ELSE 1 END;
                """, new { Fecha = fecha, Anticipo = anticipo, Atrasados = atrasados, Corte = corte }, commandTimeout: 90, cancellationToken: token)));
            Dictionary<string, decimal> PorTurno(IEnumerable<(string Articulo, decimal Cantidad, int EsTarde)> filas, bool tarde)
                => filas.Where(x => (x.EsTarde == 1) == tarde).GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad), StringComparer.OrdinalIgnoreCase);

            // Promedio de mostrador: sin las ventas que salieron de un pedido (ya están en los pedidos del plan).
            var sinEncargos = filtro.MostradorSinEncargos;
            var ventaFilas = new List<(string Articulo, decimal Cantidad, int EsTarde)>();
            (ProduccionEvento Evento, DateTime Referencia)? evento = null;
            if (filtro.UsaVentaEsperada && await ExisteAsync(cn, "dbo.PROD_EVENTO", token))
                evento = ProduccionEventoCalculo.Buscar(await LeerEventosAsync(cn, token), fecha);
            if (evento is { } ev) plan.Evento = ev.Evento.Nombre;
            if (filtro.UsaVentaEsperada)
                ventaFilas = evento is { } e0
                    ? await LeerVentaAsync(cn, ids, e0.Referencia.Date, e0.Referencia.Date.AddDays(1), null, false, corte, token)
                    : await LeerVentaAsync(cn, ids, fecha.AddDays(-7 * semanas), fecha, fecha, sinEncargos, corte, token);
            Dictionary<string, decimal> VentaTurno(bool tarde) => PorTurno(ventaFilas, tarde)
                .ToDictionary(x => x.Key, x => evento is { } e ? ProduccionEventoCalculo.Ajustar(x.Value, e.Evento.Porcentaje) : ProduccionPlanCalculo.VentaEsperada(x.Value, semanas), StringComparer.OrdinalIgnoreCase);
            if (evento is { } ee)
                plan.Avisos.Add($"Evento «{ee.Evento.Nombre}»: el objetivo del día son las ventas del {ee.Referencia:dd/MM/yyyy}{(ee.Evento.Porcentaje != 0 ? $" {ee.Evento.Porcentaje:+0.##;-0.##} %" : "")}; el mostrador es lo que falta para llegar a él después de descontar los encargos (no el promedio de las últimas semanas).");

            var stock = (await cn.QueryAsync<(string Articulo, decimal Saldo)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDArticulo)), SUM(ISNULL(CantidadUD, 0)) FROM dbo.V_MV_STOCK
                WHERE ISNULL(Anulado, 0) = 0 AND LTRIM(RTRIM(IDArticulo)) IN @Ids GROUP BY LTRIM(RTRIM(IDArticulo));
                """, new { Ids = ids }, commandTimeout: 90, cancellationToken: token))).ToDictionary(x => x.Articulo, x => x.Saldo);

            // OP pendientes: órdenes propias (PROD_OP) planificadas o en producción; cuentan por su cantidad planificada.
            // La OP sin turno (anteriores a esta función) cuenta como de la mañana.
            var tieneTurnoOp = await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN COL_LENGTH(N'dbo.PROD_OP', N'Turno') IS NULL THEN 0 ELSE 1 END;", cancellationToken: token)) == 1;
            var opFilas = !await ExisteAsync(cn, "dbo.PROD_OP", token) || !await ExisteAsync(cn, "dbo.PROD_OP_LINEA", token)
                ? new List<(string Articulo, decimal Cantidad, int EsTarde)>()
                : (await cn.QueryAsync<(string Articulo, decimal Cantidad, int EsTarde)>(new CommandDefinition($"""
                    SELECT LTRIM(RTRIM(l.Articulo)), SUM(ISNULL(l.CantidadPlan, 0)),
                           {(tieneTurnoOp ? "CASE WHEN LTRIM(RTRIM(ISNULL(o.Turno, N''))) = N'Tarde' THEN 1 ELSE 0 END" : "0")}
                    FROM dbo.PROD_OP o JOIN dbo.PROD_OP_LINEA l ON l.IdOp = o.IdOp
                    WHERE o.Estado IN (0, 1) AND LTRIM(RTRIM(l.Articulo)) IN @Ids
                    GROUP BY LTRIM(RTRIM(l.Articulo)){(tieneTurnoOp ? ", CASE WHEN LTRIM(RTRIM(ISNULL(o.Turno, N''))) = N'Tarde' THEN 1 ELSE 0 END" : "")};
                    """, new { Ids = ids }, commandTimeout: 60, cancellationToken: token))).AsList();

            foreach (var a in articulos) a.Stock = stock.GetValueOrDefault(a.Articulo);
            // Packs (artículos marcados «Es combo») y recetas: la demanda baja de pack a receta y de receta a receta.
            var formulas = await LeerFormulasAsync(cn, ids, token);
            // Solo los artículos marcados «Es combo» se abren como pack; el resto de lo pedido que no es de producción no se mira.
            var combos = await ProduccionSectorService.LeerCombosAsync(cn, null, token);
            var pendientes = pedidosFilas.Select(x => x.Articulo).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(x => combos.Contains(x) && !ids.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
            var leidos = new HashSet<string>(ids.Concat(pendientes), StringComparer.OrdinalIgnoreCase);
            for (var nivel = 0; pendientes.Length > 0 && nivel < ProduccionPlanCalculo.MaxNivelesDemanda; nivel++)
            {
                var filas = await LeerFormulasAsync(cn, pendientes, token);
                formulas.AddRange(filas);
                pendientes = filas.Select(x => x.Insumo).Where(combos.Contains).Where(leidos.Add).ToArray();
            }
            var entradaManana = new ProduccionPlanCalculo.TurnoEntrada(PorTurno(pedidosFilas, false), VentaTurno(false), PorTurno(opFilas, false));
            var entradaTarde = new ProduccionPlanCalculo.TurnoEntrada(PorTurno(pedidosFilas, true), VentaTurno(true), PorTurno(opFilas, true));
            plan.Avisos.AddRange(ProduccionPlanCalculo.ExplotarTurno(articulos, turno, entradaManana, entradaTarde, formulas, await LeerEquivalenciasAsync(cn, ids, token), ventaEsObjetivo: evento is not null, combos: combos));
            if (turno.Length > 0) plan.Avisos.Add(turno == PedidoSectorCalculo.TurnoManana
                ? $"Turno Mañana: pedidos con entrega antes de las {corte}:00 (más los atrasados), el stock mínimo y la venta esperada de la mañana."
                : $"Turno Tarde: pedidos con entrega desde las {corte}:00 (y los de días siguientes). Parte de lo que sobra de la mañana, aunque su orden todavía no esté generada.");

            var sectorFiltro = filtro.Sector.Trim();
            plan.Lineas = articulos
                .Where(x => sectorFiltro.Length == 0 || string.Equals(x.Sector, sectorFiltro, StringComparison.OrdinalIgnoreCase))
                .Where(x => filtro.IncluirTodos || x.Pedidos > 0 || x.ParaOtros > 0 || x.VentaEsperada > 0 || x.Minimo > 0 || x.OpPendientes > 0)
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

    /// <summary>
    /// Unidades vendidas por artículo entre dos fechas (ventas y movimiento de insumos), partidas en antes/después de la hora de corte.
    /// mismoDiaQue: solo los días de la misma semana que esa fecha. sinEncargos: sin las ventas que salieron de un pedido (origen NP).
    /// </summary>
    private static async Task<List<(string Articulo, decimal Cantidad, int EsTarde)>> LeerVentaAsync(
        SqlConnection cn, string[] ids, DateTime desde, DateTime hasta, DateTime? mismoDiaQue, bool sinEncargos, int corte, CancellationToken ct)
        => (await cn.QueryAsync<(string Articulo, decimal Cantidad, int EsTarde)>(new CommandDefinition($"""
            WITH t AS (
                SELECT LTRIM(RTRIM(CODIGO)) AS TC FROM dbo.V_TA_CPTE WHERE UPPER(LTRIM(RTRIM(ISNULL(SISTEMA, '')))) = 'VENTAS'
                UNION SELECT '{StockComprobanteReglas.TcInsumos}'
            ), h AS (
                SELECT LTRIM(RTRIM(c.TC)) AS TC, LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComp, MIN(c.FechaHora_Grabacion) AS Hora,
                       MAX(CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(c.TCORIGEN, '')))) = 'NP' THEN 1 ELSE 0 END) AS Enc
                FROM dbo.V_MV_CPTE c WHERE c.FECHA >= @Desde AND c.FECHA < @Hasta
                GROUP BY LTRIM(RTRIM(c.TC)), LTRIM(RTRIM(c.IDCOMPROBANTE))
            )
            SELECT LTRIM(RTRIM(m.IDArticulo)), SUM(-ISNULL(m.CantidadUD, 0)),
                   CASE WHEN h.Hora IS NOT NULL AND DATEPART(hour, h.Hora) >= @Corte THEN 1 ELSE 0 END
            FROM dbo.V_MV_STOCK m JOIN t ON t.TC = LTRIM(RTRIM(m.TC))
            LEFT JOIN h ON h.TC = LTRIM(RTRIM(m.TC)) AND h.IdComp = LTRIM(RTRIM(m.IDCOMPROBANTE))
            LEFT JOIN h h2 ON h2.TC = LTRIM(RTRIM(ISNULL(m.TC_Origen, ''))) AND h2.IdComp = LTRIM(RTRIM(ISNULL(m.IdComprobante_Origen, '')))
            WHERE ISNULL(m.Anulado, 0) = 0 AND LTRIM(RTRIM(m.IDArticulo)) IN @Ids
              AND m.FECHA >= @Desde AND m.FECHA < @Hasta
              {(mismoDiaQue is not null ? "AND DATEDIFF(day, CONVERT(date, m.FECHA), @Fecha) % 7 = 0" : "")}
              {(sinEncargos ? "AND ISNULL(h.Enc, 0) = 0 AND ISNULL(h2.Enc, 0) = 0" : "")}
            GROUP BY LTRIM(RTRIM(m.IDArticulo)), CASE WHEN h.Hora IS NOT NULL AND DATEPART(hour, h.Hora) >= @Corte THEN 1 ELSE 0 END;
            """, new { Ids = ids, Fecha = mismoDiaQue ?? desde, Corte = corte, Desde = desde, Hasta = hasta }, commandTimeout: 120, cancellationToken: ct))).AsList();

    public Task<ProduccionMostrador> GetMostradorAsync(ProduccionMostradorFiltro filtro, CancellationToken ct = default)
        => EjecutarAsync("Mostrador", async (cn, token) =>
        {
            var fecha = filtro.Fecha.Date;
            var semanas = Math.Clamp(filtro.Semanas, 1, 52);
            var corte = EntOrDefault(await ConfigAsync(cn, PedidoSectorService.ClaveHoraCorte, token), PedidoSectorCalculo.HoraCorteTurnoPorDefecto, 1, 23);
            var salida = new ProduccionMostrador { Fecha = fecha };
            // Encargos a cubrir: lo que piden los pedidos (y lo que otras recetas necesitan), con todos los artículos de producción.
            var plan = await GetPlanAsync(new ProduccionPlanFiltro
            {
                Fecha = fecha, DiasAnticipo = filtro.DiasAnticipo, UsaVentaEsperada = false, IncluirTodos = true, SemanasVentaEsperada = semanas
            }, token);
            salida.Avisos.AddRange(plan.Avisos);
            var ids = plan.Lineas.Select(x => x.Articulo).ToArray();
            if (ids.Length == 0) return salida;

            var eventos = await ExisteAsync(cn, "dbo.PROD_EVENTO", token) ? await LeerEventosAsync(cn, token) : [];
            salida.Eventos = eventos.Where(x => x.Activo).ToList();
            var evento = filtro.IdEvento > 0 ? eventos.FirstOrDefault(x => x.IdEvento == filtro.IdEvento) : ProduccionEventoCalculo.Buscar(eventos, fecha)?.Evento;
            if (evento is not null)
            {
                salida.IdEvento = evento.IdEvento; salida.Evento = evento.Nombre; salida.Porcentaje = evento.Porcentaje;
                salida.Referencia = ProduccionEventoCalculo.DiaDeReferencia(evento, fecha);
            }
            var prom = (await LeerVentaAsync(cn, ids, fecha.AddDays(-7 * semanas), fecha, fecha, true, corte, token))
                .GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad), StringComparer.OrdinalIgnoreCase);
            async Task<Dictionary<string, decimal>> DiaAsync(bool sinEnc)
            {
                var vacio = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                if (salida.Referencia is not { } r) return vacio;
                return (await LeerVentaAsync(cn, ids, r.Date, r.Date.AddDays(1), null, sinEnc, corte, token))
                    .GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad), StringComparer.OrdinalIgnoreCase);
            }
            var mostradorEvento = await DiaAsync(true);
            var totalEvento = await DiaAsync(false);
            foreach (var l in plan.Lineas)
                salida.Filas.Add(new ProduccionMostradorFila
                {
                    Articulo = l.Articulo, Descripcion = l.Descripcion, Unidad = l.Unidad, Sector = l.Sector,
                    Encargos = l.Pedidos + l.ParaOtros,
                    BaseEvento = mostradorEvento.GetValueOrDefault(l.Articulo), BaseTotalEvento = totalEvento.GetValueOrDefault(l.Articulo),
                    BasePromedio = ProduccionPlanCalculo.VentaEsperada(prom.GetValueOrDefault(l.Articulo), semanas),
                    Stock = Math.Max(l.Stock, 0m) + l.OpPendientes, Tanda = l.Tanda
                });
            salida.Filas = salida.Filas.Where(x => x.Encargos > 0 || x.BaseEvento > 0 || x.BaseTotalEvento > 0 || x.BasePromedio > 0)
                .OrderBy(x => x.Sector).ThenBy(x => x.Descripcion).ToList();
            return salida;
        }, ct);

    private static async Task<List<ProduccionEvento>> LeerEventosAsync(SqlConnection cn, CancellationToken ct)
        => (await cn.QueryAsync<ProduccionEvento>(new CommandDefinition("""
            SELECT IdEvento, LTRIM(RTRIM(Nombre)) AS Nombre, Desde, Hasta, RefDesde, Porcentaje, Activo FROM dbo.PROD_EVENTO ORDER BY Desde DESC, IdEvento;
            """, cancellationToken: ct))).AsList();

    public Task<IReadOnlyList<ProduccionEvento>> ListarEventosAsync(CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<ProduccionEvento>>("Eventos", async (cn, token) =>
            await ExisteAsync(cn, "dbo.PROD_EVENTO", token) ? await LeerEventosAsync(cn, token) : [], ct);

    public Task<int> GuardarEventoAsync(ProduccionEvento evento, CancellationToken ct = default)
        => EjecutarAsync("GuardarEvento", async (cn, token) =>
        {
            var error = ProduccionEventoCalculo.Validar(evento);
            if (error is not null) throw new CargaComprobantesReglaException(error);
            if (!await ExisteAsync(cn, "dbo.PROD_EVENTO", token))
                throw new CargaComprobantesReglaException("La base activa no tiene eventos de producción. Aplicá el update 2026-12-17-103.");
            var p = new { evento.IdEvento, Nombre = evento.Nombre.Trim(), Desde = evento.Desde.Date, Hasta = evento.Hasta.Date, RefDesde = evento.RefDesde.Date, evento.Porcentaje, evento.Activo };
            if (evento.IdEvento > 0)
            {
                var n = await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_EVENTO SET Nombre=@Nombre, Desde=@Desde, Hasta=@Hasta, RefDesde=@RefDesde, Porcentaje=@Porcentaje, Activo=@Activo WHERE IdEvento=@IdEvento;", p, cancellationToken: token));
                if (n == 0) throw new CargaComprobantesReglaException("El evento ya no existe.");
                return evento.IdEvento;
            }
            return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT INTO dbo.PROD_EVENTO (Nombre, Desde, Hasta, RefDesde, Porcentaje, Activo) VALUES (@Nombre, @Desde, @Hasta, @RefDesde, @Porcentaje, @Activo);
                SELECT CONVERT(int, SCOPE_IDENTITY());
                """, p, cancellationToken: token));
        }, ct);

    public Task EliminarEventoAsync(int idEvento, CancellationToken ct = default)
        => EjecutarAsync("EliminarEvento", async (cn, token) =>
        {
            if (await ExisteAsync(cn, "dbo.PROD_EVENTO", token))
                await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.PROD_EVENTO WHERE IdEvento = @Id;", new { Id = idEvento }, cancellationToken: token));
            return true;
        }, ct);

    public static string NormalizarTurno(string? turno)
    {
        var t = (turno ?? "").Trim();
        if (string.Equals(t, PedidoSectorCalculo.TurnoManana, StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Manana", StringComparison.OrdinalIgnoreCase)) return PedidoSectorCalculo.TurnoManana;
        return string.Equals(t, PedidoSectorCalculo.TurnoTarde, StringComparison.OrdinalIgnoreCase) ? PedidoSectorCalculo.TurnoTarde : "";
    }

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
    internal static async Task<List<FormulaRenglon>> LeerFormulasAsync(SqlConnection cn, IEnumerable<string> ids, CancellationToken ct)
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
    internal static async Task<List<UnidadEquivalencia>> LeerEquivalenciasAsync(SqlConnection cn, IEnumerable<string> ids, CancellationToken ct)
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
