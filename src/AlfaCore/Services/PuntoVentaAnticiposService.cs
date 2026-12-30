using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class PuntoVentaAnticiposService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppEventService appEvents,
    ILogger<PuntoVentaAnticiposService> logger) : IPuntoVentaAnticiposService
{
    private const string ModuleName = "PuntoVentaAnticipos";

    public Task<PuntoVentaNpPaginaDto> BuscarNotasPedidoAsync(PuntoVentaNpListadoFiltro filtro, CancellationToken ct = default)
        => ExecuteLoggedAsync("BuscarNotasPedido", async token =>
        {
            var buscar = (filtro.Buscar ?? string.Empty).Trim();
            var tipoComprobante = NormalizarTipoConsulta(filtro.TipoComprobante);
            var estado = (filtro.Estado ?? string.Empty).Trim().ToUpperInvariant();
            var pagina = Math.Max(1, filtro.Pagina);
            var tamano = Math.Clamp(filtro.TamanoPagina <= 0 ? 20 : filtro.TamanoPagina, 1, 50);
            var offset = checked((pagina - 1) * tamano);
            var sucursal = (filtro.Sucursal ?? string.Empty).Trim();
            var unidad = (filtro.Unidad ?? string.Empty).Trim();
            var busquedaEsComprobante = EsBusquedaExacta(buscar);
            var busquedaEsNumero = buscar.Length > 0 && buscar.Length <= 8 && buscar.All(char.IsDigit);
            var condicionEstado = estado switch
            {
                "PENDIENTE" => """
                    AND (c.ANULADA = 0 OR c.ANULADA IS NULL)
                    AND (c.BLOQUEADA = 0 OR c.BLOQUEADA IS NULL)
                    AND (c.FINALIZADA = 0 OR c.FINALIZADA IS NULL)
                    AND (c.CERRADA = 0 OR c.CERRADA IS NULL)
                    """,
                "ANULADA" => "AND c.ANULADA = 1",
                "BLOQUEADA" => """
                    AND (c.ANULADA = 0 OR c.ANULADA IS NULL)
                    AND c.BLOQUEADA = 1
                    """,
                "FINALIZADA" => """
                    AND (c.ANULADA = 0 OR c.ANULADA IS NULL)
                    AND (c.BLOQUEADA = 0 OR c.BLOQUEADA IS NULL)
                    AND c.FINALIZADA = 1
                    """,
                "CERRADA" => """
                    AND (c.ANULADA = 0 OR c.ANULADA IS NULL)
                    AND (c.BLOQUEADA = 0 OR c.BLOQUEADA IS NULL)
                    AND (c.FINALIZADA = 0 OR c.FINALIZADA IS NULL)
                    AND c.CERRADA = 1
                    """,
                _ => string.Empty
            };
            var condicionesCabecera = new List<string>();
            if (!filtro.IncluirAnuladas)
                condicionesCabecera.Add("AND (c.ANULADA = 0 OR c.ANULADA IS NULL)");
            if (filtro.Desde is not null)
                condicionesCabecera.Add("AND c.FECHA >= @Desde");
            if (filtro.Hasta is not null)
                condicionesCabecera.Add("AND c.FECHA < DATEADD(day, 1, @Hasta)");
            if (filtro.EntregaDesde is not null)
                condicionesCabecera.Add("AND c.FECHAENTREGA >= @EntregaDesde");
            if (filtro.EntregaHasta is not null)
                condicionesCabecera.Add("AND c.FECHAENTREGA < DATEADD(day, 1, @EntregaHasta)");
            if (sucursal.Length > 0)
                condicionesCabecera.Add("AND c.SUCURSAL IN (@Sucursal, ' ' + @Sucursal, '  ' + @Sucursal)");
            if (unidad.Length > 0)
                condicionesCabecera.Add("AND c.UNEGOCIO IN (@Unidad, ' ' + @Unidad, '  ' + @Unidad)");
            var condicionesCabeceraSql = string.Join("\n                      ", condicionesCabecera);
            // La búsqueda se hace por candidatos separados para que cada campo pueda
            // aprovechar su índice. Un OR entre cinco columnas hacía escanear todo el maestro.
            var condicionesBusqueda = buscar.Length == 0
                ? Array.Empty<string>()
                : busquedaEsNumero
                    ? ["c.NUMERO IN (@Buscar, @BuscarNumero8)"]
                    : busquedaEsComprobante
                        ? [
                            "c.IDCOMPROBANTE IN (@Buscar, ' ' + @Buscar, '  ' + @Buscar)",
                            "c.CUENTA IN (@Buscar, ' ' + @Buscar, '  ' + @Buscar)",
                            "c.DOCUMENTONUMERO IN (@Buscar, ' ' + @Buscar, '  ' + @Buscar)"
                        ]
                        : [
                            "c.IDCOMPROBANTE LIKE @BuscarLike",
                            "c.CUENTA LIKE @BuscarLike",
                            "c.NOMBRE LIKE @BuscarLike",
                            "c.TELEFONO LIKE @BuscarLike",
                            "c.DOCUMENTONUMERO LIKE @BuscarLike"
                        ];
            var candidatosSql = string.Join(
                "\n                UNION ALL\n",
                condicionesBusqueda.Select(condicion =>
                    $"SELECT c.ID FROM dbo.V_MV_CPTE c WHERE c.TC IN (@TipoComprobante, ' ' + @TipoComprobante, '  ' + @TipoComprobante) AND {condicion}"));
            var busquedaCte = buscar.Length == 0
                ? string.Empty
                : $"candidatos AS\n    (\n        {candidatosSql}\n    ),";
            var condicionBusqueda = buscar.Length == 0
                ? string.Empty
                : "AND EXISTS (SELECT 1 FROM candidatos b WHERE b.ID = c.ID)";

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            // Orden elegido entre dos literales fijos (nunca texto del usuario).
            var ordenConsulta = filtro.OrdenarPorEntrega
                ? "CASE WHEN c.FECHAENTREGA IS NULL THEN 1 ELSE 0 END, c.FECHAENTREGA ASC, c.ID ASC"
                : "c.FECHA DESC, c.ID DESC";
            var ordenResultado = filtro.OrdenarPorEntrega
                ? "CASE WHEN c.FECHAENTREGA IS NULL THEN 1 ELSE 0 END, c.FECHAENTREGA ASC, c.ID ASC"
                : "c.FECHA DESC, c.ID DESC";

            var sqlBase = $"""
                WITH
                {busquedaCte}
                np_ids AS
                (
                    SELECT c.ID
                    FROM dbo.V_MV_CPTE c
                    WHERE c.TC IN (@TipoComprobante, ' ' + @TipoComprobante, '  ' + @TipoComprobante)
                      {condicionBusqueda}
                      {condicionesCabeceraSql}
                      {condicionEstado}
                    ORDER BY /*ORDEN_CONSULTA*/
                    OFFSET @Offset ROWS FETCH NEXT @TamanoConSiguiente ROWS ONLY
                )
                SELECT c.ID,
                    LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                    LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                    LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente,
                    LTRIM(RTRIM(ISNULL(c.TELEFONO, ''))) AS Telefono,
                    c.FECHA AS Fecha,
                    c.FECHAENTREGA AS FechaEntrega,
                    CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteComercial,
                    LTRIM(RTRIM(CONVERT(nvarchar(max), ISNULL(c.COMENTARIOS, N'')))) AS Comentarios,
                    CAST(NULL AS decimal(18,2)) AS TotalAnticiposVigentes,
                    CAST(0 AS bit) AS TotalAnticiposVerificado,
                    CONVERT(varchar(20), 'NO_VERIFICADO') AS EstadoAnticipos,
                    CONVERT(varchar(20), CASE WHEN c.ANULADA = 1 THEN 'ANULADA' WHEN c.BLOQUEADA = 1 THEN 'BLOQUEADA'
                        WHEN c.FINALIZADA = 1 THEN 'FINALIZADA' WHEN c.CERRADA = 1 THEN 'CERRADA' ELSE 'PENDIENTE' END) AS EstadoComprobante,
                    CONVERT(bit, 0) AS Facturada,
                    CONVERT(varchar(20), CASE WHEN c.FINALIZADA = 1 THEN 'LISTO' ELSE 'PENDIENTE' END) AS EstadoProduccion,
                    CONVERT(varchar(20), CASE WHEN c.ANULADA = 1 THEN 'ANULADA' ELSE 'PENDIENTE' END) AS EstadoEntrega
                FROM dbo.V_MV_CPTE c
                INNER JOIN np_ids p ON p.ID = c.ID
                ORDER BY /*ORDEN_RESULTADO*/
                OPTION (RECOMPILE);
                """;
            var sql = sqlBase
                .Replace("/*ORDEN_CONSULTA*/", ordenConsulta, StringComparison.Ordinal)
                .Replace("/*ORDEN_RESULTADO*/", ordenResultado, StringComparison.Ordinal);

            var items = (await cn.QueryAsync<PuntoVentaNpResumenRow>(new CommandDefinition(sql, new
            {
                Buscar = buscar,
                BuscarLike = $"{buscar.Replace("%", "[%]").Replace("_", "[_]")}%",
                BuscarNumero8 = busquedaEsNumero ? buscar.PadLeft(8, '0') : string.Empty,
                TipoComprobante = tipoComprobante,
                Estado = estado,
                Desde = filtro.Desde?.Date,
                Hasta = filtro.Hasta?.Date,
                EntregaDesde = filtro.EntregaDesde?.Date,
                EntregaHasta = filtro.EntregaHasta?.Date,
                Sucursal = sucursal,
                Unidad = unidad,
                IncluirAnuladas = filtro.IncluirAnuladas,
                Offset = offset,
                TamanoConSiguiente = tamano + 1
            }, cancellationToken: token))).AsList();

            var tieneSiguiente = items.Count > tamano;
            if (tieneSiguiente)
                items.RemoveAt(items.Count - 1);

            // La verificación pesada de facturación se limita a los pedidos visibles de esta
            // página. Es equivalente al cálculo anterior, pero evita recorrer toda la historia.
            var idsPagina = items.Select(x => x.Id).Distinct().ToArray();
            var idsFacturados = new HashSet<int>();
            if (tipoComprobante == "NP" && idsPagina.Length > 0)
            {
                var marcaFacturadaSql = await ExisteTablaAsync(cn, "PROD_PEDIDO_ESTADO", token)
                    ? " OR EXISTS (SELECT 1 FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = p.Id AND CONVERT(int, e.Estado) = 7)"
                    : string.Empty;
                var facturados = await cn.QueryAsync<int>(new CommandDefinition($"""
                    WITH pagina AS
                    (
                        SELECT c.ID, c.TC, LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante
                        FROM dbo.V_MV_CPTE c
                        WHERE c.ID IN @Ids
                    ),
                    pedido_items AS
                    (
                        SELECT p.ID,
                               LTRIM(RTRIM(i.IDARTICULO)) AS IdArticulo,
                               SUM(CONVERT(decimal(18,4), ISNULL(i.CANTIDAD, 0))) AS CantidadPedida
                        FROM pagina p
                        INNER JOIN dbo.V_MV_CPTEINSUMOS i
                            ON i.TC IN ('NP', ' NP', '  NP')
                           AND i.IDCOMPROBANTE IN (p.IdComprobante, ' ' + p.IdComprobante, '  ' + p.IdComprobante)
                           AND ISNULL(i.IDCOMPLEMENTO, 0) = 0
                        GROUP BY p.ID, LTRIM(RTRIM(i.IDARTICULO))
                    ),
                    aplicadas AS
                    (
                        SELECT p.ID,
                            LTRIM(RTRIM(i.IDARTICULO)) AS IdArticulo,
                            SUM(CONVERT(decimal(18,4), ISNULL(i.CANTIDAD, 0))) AS CantidadAplicada
                        FROM pagina p
                        INNER JOIN dbo.MV_APLICACION a
                            ON a.TCO_ORIGEN IN ('NP', ' NP', '  NP')
                           AND a.IDCOMPROBANTE_ORIGEN IN (p.IdComprobante, ' ' + p.IdComprobante, '  ' + p.IdComprobante)
                        INNER JOIN dbo.V_MV_CPTEINSUMOS i
                            ON i.TC = a.TC
                           AND i.IDCOMPROBANTE = a.IDCOMPROBANTE
                        GROUP BY
                            p.ID,
                            LTRIM(RTRIM(i.IDARTICULO))
                    )
                    SELECT p.ID
                    FROM pagina p
                    WHERE NOT EXISTS
                    (
                        SELECT 1
                        FROM pedido_items i
                        LEFT JOIN aplicadas a
                            ON a.ID = i.ID
                           AND a.IdArticulo = LTRIM(RTRIM(i.IDARTICULO))
                        WHERE i.ID = p.ID
                          AND i.CantidadPedida - ISNULL(a.CantidadAplicada, 0) > 0
                    ){marcaFacturadaSql};
                    """, new { Ids = idsPagina }, cancellationToken: token));
                idsFacturados = facturados.ToHashSet();
            }

            var anticiposPorNp = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            var idsSinResumenLegacy = new List<string>();
            foreach (var item in items)
            {
                if (PuntoVentaAnticiposCalculador.TryLeerResumenLegacy(item.Comentarios, out var sena, out _))
                    anticiposPorNp[item.IdComprobante.Trim()] = sena;
                else
                    idsSinResumenLegacy.Add(item.IdComprobante.Trim());
            }

            // La consulta rápida de F9 no debe abrir una segunda búsqueda pesada
            // sobre los movimientos para cada página. El detalle del pedido sigue
            // verificando las cobranzas; para el listado buscamos únicamente por
            // PRVENTA, evitando recorrer observaciones largas de toda la historia.
            if (idsSinResumenLegacy.Count > 0 && buscar.Length > 0)
            {
                var anticipos = await cn.QueryAsync<AnticipoListadoRow>(new CommandDefinition("""
                    SELECT LTRIM(RTRIM(PRVENTA)) AS IdNotaPedido,
                           SUM(CONVERT(decimal(18,2), ISNULL(IMPORTE, 0))) AS Importe
                    FROM dbo.V_MV_CPTE
                    WHERE TC IN ('CB', ' CB', '  CB', 'CBCT', ' CBCT', '  CBCT', 'CBFP', ' CBFP', '  CBFP')
                      AND ISNULL(ANULADA, 0) = 0
                      AND PRVENTA IN @Ids
                    GROUP BY LTRIM(RTRIM(PRVENTA));
                    """, new { Ids = idsSinResumenLegacy }, cancellationToken: token));
                foreach (var anticipo in anticipos)
                    anticiposPorNp[anticipo.IdNotaPedido.Trim()] = anticipo.Importe;
            }

            // F9 de VB6 devuelve primero solo las NP. La preparación y las
            // cobranzas se consultan al abrir el comprobante seleccionado.
            // Evitamos hacer un APPLY por fila sobre tablas de movimientos.
            return new PuntoVentaNpPaginaDto
            {
                Items = items.Select(x => new PuntoVentaNpResumenDto
                {
                    Id = x.Id, IdComprobante = x.IdComprobante, Cuenta = x.Cuenta, Cliente = x.Cliente,
                    Fecha = x.Fecha, FechaEntrega = x.FechaEntrega, Telefono = x.Telefono, ImporteComercial = x.ImporteComercial,
                    TotalAnticiposVigentes = anticiposPorNp.TryGetValue(x.IdComprobante.Trim(), out var anticipo) ? anticipo : null,
                    TotalAnticiposVerificado = anticiposPorNp.ContainsKey(x.IdComprobante.Trim()),
                    EstadoAnticipos = anticiposPorNp.ContainsKey(x.IdComprobante.Trim()) ? "VERIFICADO" : "SIN_SEÑA", EstadoComprobante = x.EstadoComprobante,
                    Facturada = idsFacturados.Contains(x.Id),
                    EstadoProduccion = x.EstadoProduccion, EstadoEntrega = x.EstadoEntrega
                }).ToList(),
                // No se ejecuta COUNT(*) OVER(): F9 debe traer la primera página sin recorrer
                // todas las NP. El total es suficiente para habilitar la navegación y se ajusta
                // al llegar a la última página.
                Total = offset + items.Count + (tieneSiguiente ? 1 : 0),
                TieneSiguiente = tieneSiguiente,
                Pagina = pagina, TamanoPagina = tamano
            };
        }, "No se pudieron consultar los encargos.", ct);

    public Task<int> ContarPendientesAsync(string tipoComprobante, string sucursal, DateTime? fecha = null, CancellationToken ct = default)
        => ExecuteLoggedAsync("ContarPendientes", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(1)
                FROM dbo.V_MV_CPTE
                -- El IN sobre la columna permite usar el índice; LTRIM solo recorre toda la tabla.
                WHERE TC IN (@TipoComprobante, ' ' + @TipoComprobante, '  ' + @TipoComprobante)
                  AND LTRIM(RTRIM(TC)) = @TipoComprobante
                  AND ISNULL(ANULADA, 0) = 0
                  AND ISNULL(BLOQUEADA, 0) = 0
                  AND ISNULL(FINALIZADA, 0) = 0
                  AND ISNULL(CERRADA, 0) = 0
                  AND (@Sucursal = '' OR LTRIM(RTRIM(ISNULL(SUCURSAL, ''))) = @Sucursal)
                  AND (@Fecha IS NULL OR (FECHA >= @Fecha AND FECHA < DATEADD(day, 1, @Fecha)))
                OPTION (RECOMPILE);
                """, new
            {
                Fecha = fecha?.Date,
                TipoComprobante = NormalizarTipoConsulta(tipoComprobante),
                Sucursal = (sucursal ?? string.Empty).Trim()
            }, cancellationToken: token));
        }, "No se pudieron consultar los pendientes.", ct);

    private static string NormalizarTipoConsulta(string? tipoComprobante)
        => string.Equals(tipoComprobante?.Trim(), "RM", StringComparison.OrdinalIgnoreCase) ? "RM" : "NP";

    private static bool EsBusquedaExacta(string buscar)
    {
        if (buscar.Length < 6)
            return false;
        var sinLetraFinal = buscar.TrimEnd('X', 'x');
        return sinLetraFinal.Length >= 6 && sinLetraFinal.All(char.IsDigit);
    }

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    private static async Task<bool> ExisteColumnaAsync(
        SqlConnection cn,
        string objeto,
        string columna,
        CancellationToken ct)
    {
        const string sql = """
            SELECT CASE WHEN COL_LENGTH(@Objeto, @Columna) IS NULL THEN 0 ELSE 1 END;
            """;

        return await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            sql,
            new { Objeto = $"dbo.{objeto}", Columna = columna },
            cancellationToken: ct)) == 1;
    }

    private static async Task<bool> ExisteTablaAsync(SqlConnection cn, string tabla, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(@Objeto, 'U') IS NULL THEN 0 ELSE 1 END;",
            new { Objeto = $"dbo.{tabla}" }, cancellationToken: ct)) == 1;

    /// <summary>
    /// Lo que falta facturar de un remito, según la vista oficial de saldos (por artículo), repartido en sus
    /// renglones. Se informa como "ya entregado" lo facturado, así el POS carga solo la diferencia.
    /// </summary>
    private static async Task AplicarPendienteRemitoAsync(SqlConnection cn, string comprobante, List<PuntoVentaNpItemDto> items, CancellationToken ct)
    {
        var saldos = (await cn.QueryAsync<(string Articulo, decimal Saldo)>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(IDARTICULO)) AS Articulo, CONVERT(decimal(18,4), SUM(SALDO)) AS Saldo
            FROM dbo.VT_V_MV_INSUMOS_SALDOSRM
            WHERE TC IN ('RM', ' RM', '  RM') AND IDCOMPROBANTE = @Comprobante
            GROUP BY LTRIM(RTRIM(IDARTICULO));
            """, new { Comprobante = comprobante }, commandTimeout: 30, cancellationToken: ct)))
            .ToDictionary(x => x.Articulo, x => x.Saldo, StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            var saldo = saldos.GetValueOrDefault(item.IdArticulo.Trim());
            var pendiente = Math.Clamp(saldo, 0m, Math.Max(item.Cantidad, 0m));
            saldos[item.IdArticulo.Trim()] = saldo - pendiente;
            item.CantidadEntregada = item.Cantidad - pendiente;
        }
    }

    public Task<PuntoVentaNpAnticiposDto?> GetNotaPedidoParaEditarAsync(string idComprobante, string? cuenta = null, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetNotaPedidoParaEditar", async token =>
        {
            var comprobante = (idComprobante ?? string.Empty).Trim();
            var cuentaNormalizada = (cuenta ?? string.Empty).Trim();
            if (comprobante.Length == 0)
                return null;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var tienePresentacion = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "PRESENTACION", token);
            var tieneObservaciones = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "OBSERVACIONES", token);
            var presentacionSql = tienePresentacion ? "LTRIM(RTRIM(ISNULL(i.PRESENTACION, '')))" : "CONVERT(nvarchar(50), N'')";
            var observacionesSql = tieneObservaciones ? "LTRIM(RTRIM(ISNULL(i.OBSERVACIONES, '')))" : "CONVERT(nvarchar(4000), N'')";

            var cabecera = await cn.QuerySingleOrDefaultAsync<NpCabecera>(new CommandDefinition("""
                SELECT TOP (1)
                    c.ID,
                    CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                    LTRIM(RTRIM(c.TC)) AS Tc,
                    LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                    LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                    ISNULL(c.CUENTA, '') AS CuentaClave,
                    LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente,
                    LTRIM(RTRIM(ISNULL(c.TELEFONO, ''))) AS Telefono,
                    LTRIM(RTRIM(CONVERT(nvarchar(max), COALESCE(NULLIF(CONVERT(nvarchar(max), c.OBSERVACIONES), N''), CONVERT(nvarchar(max), ISNULL(c.COMENTARIOS, N'')))))) AS Observaciones,
                    c.FECHA AS Fecha,
                    c.FECHAENTREGA AS FechaEntrega,
                    CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteComercial,
                    CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada,
                    CONVERT(bit, ISNULL(c.BLOQUEADA, 0)) AS Bloqueada,
                    CONVERT(bit, ISNULL(c.FINALIZADA, 0)) AS Finalizada,
                    CONVERT(bit, ISNULL(c.CERRADA, 0)) AS Cerrada
                FROM dbo.V_MV_CPTE c
                WHERE c.TC IN ('NP', ' NP', '  NP')
                  AND c.IDCOMPROBANTE = @Comprobante
                  AND (@Cuenta = '' OR LTRIM(RTRIM(c.CUENTA)) = @Cuenta)
                ORDER BY c.ID DESC;
                """, new { Comprobante = comprobante, Cuenta = cuentaNormalizada }, cancellationToken: token));
            if (cabecera is null)
                return null;

            var items = (await cn.QueryAsync<PuntoVentaNpItemDto>(new CommandDefinition($"""
                SELECT i.ID AS LineaId,
                       LTRIM(RTRIM(ISNULL(i.IDARTICULO, ''))) AS IdArticulo,
                       LTRIM(RTRIM(ISNULL(i.DESCRIPCION, ''))) AS Descripcion,
                       CONVERT(decimal(18,4), ISNULL(i.CANTIDAD, 0)) AS Cantidad,
                       CONVERT(decimal(18,2), {PuntoVentaNpSql.PrecioUnitario("i")}) AS Precio,
                       CONVERT(decimal(18,2), ISNULL(i.TOTAL, i.IMPORTE)) AS Importe,
                       CONVERT(decimal(18,4), 0) AS CantidadPreparada,
                       CONVERT(decimal(18,4), 0) AS CantidadEntregada,
                       {presentacionSql} AS Presentacion,
                       {observacionesSql} AS Observaciones
                FROM dbo.V_MV_CPTEINSUMOS i
                WHERE i.TC IN ('NP', ' NP', '  NP')
                  AND i.IDCOMPROBANTE = @Comprobante
                  AND ISNULL(i.IDCOMPLEMENTO, 0) = @IdComplemento
                ORDER BY i.SECUENCIA, i.ID;
                """, new { Comprobante = cabecera.IdComprobante, cabecera.IdComplemento }, cancellationToken: token))).AsList();

            const string cobranzasSql = """
                SELECT c.ID,
                       CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                       LTRIM(RTRIM(c.TC)) AS Tc,
                       LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                       LTRIM(RTRIM(ISNULL(c.PRVENTA, ''))) AS PrVenta,
                       LTRIM(RTRIM(CONVERT(nvarchar(max), COALESCE(NULLIF(CONVERT(nvarchar(max), c.COMENTARIOS), N''), CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))))) AS Observaciones,
                       LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                       c.FECHA AS Fecha,
                       CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteOriginal,
                       CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada,
                       ISNULL(mp.CodigoMedioPago, '') AS CodigoMedioPago,
                       ISNULL(mp.DescripcionMedioPago, '') AS DescripcionMedioPago
                FROM dbo.V_MV_CPTE c
                OUTER APPLY
                (
                    SELECT TOP (1) LTRIM(RTRIM(a.CUENTA)) AS CodigoMedioPago,
                           ISNULL(LTRIM(RTRIM(m.DESCRIPCION)), LTRIM(RTRIM(a.CUENTA))) AS DescripcionMedioPago
                    FROM dbo.MV_ASIENTOS a
                    LEFT JOIN dbo.MA_CUENTAS m ON LTRIM(RTRIM(m.CODIGO)) = LTRIM(RTRIM(a.CUENTA))
                    WHERE a.TC = c.TC
                      AND a.SUCURSAL = c.SUCURSAL
                      AND a.NUMERO = c.NUMERO
                      AND a.LETRA = c.LETRA
                      AND a.SECUENCIA > 1
                      AND a.[DEBE-HABER] = 'D'
                    ORDER BY a.SECUENCIA
                ) mp
                WHERE c.CUENTA = @CuentaClave
                  AND c.TC IN ('CB', ' CB', '  CB', 'CBCT', ' CBCT', '  CBCT', 'CBFP', ' CBFP', '  CBFP')
                  AND c.FECHA >= @Desde
                  AND /*RELACION*/
                ORDER BY c.FECHA, c.ID;
                """;

            var parametrosCobranzas = new
            {
                CuentaClave = cabecera.CuentaClave,
                Comprobante = cabecera.IdComprobante,
                LegacyObservation = $"Cob.NP {cabecera.IdComprobante}",
                Desde = (cabecera.Fecha ?? DateTime.Today).AddDays(-NotaPedidoAnticipo.DiasAtrasCobranzas)
            };
            var cobranzas = (await cn.QueryAsync<NpCobranza>(new CommandDefinition(
                cobranzasSql.Replace("/*RELACION*/", "c.PRVENTA IN (@Comprobante, ' ' + @Comprobante, '  ' + @Comprobante)", StringComparison.Ordinal),
                parametrosCobranzas,
                cancellationToken: token))).AsList();

            // Las NP antiguas podían relacionar el anticipo solo en OBSERVACIONES.
            // Ese camino se consulta únicamente cuando no hay relación directa por PRVENTA.
            if (cobranzas.Count == 0)
            {
                cobranzas = (await cn.QueryAsync<NpCobranza>(new CommandDefinition(
                    cobranzasSql.Replace("/*RELACION*/", "LTRIM(RTRIM(CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))) = @LegacyObservation", StringComparison.Ordinal),
                    parametrosCobranzas,
                    cancellationToken: token))).AsList();
            }

            var resultado = cobranzas.Select(c => new PuntoVentaNpCobranzaDto
            {
                Id = c.Id,
                IdComplemento = c.IdComplemento,
                Tc = c.Tc,
                IdComprobante = c.IdComprobante,
                PrVenta = c.PrVenta,
                Observaciones = c.Observaciones,
                Cuenta = c.Cuenta,
                Fecha = c.Fecha,
                ImporteOriginal = c.ImporteOriginal,
                CodigoMedioPago = c.CodigoMedioPago,
                DescripcionMedioPago = c.DescripcionMedioPago,
                Anulada = c.Anulada,
                EstadoDisponible = c.Anulada ? PuntoVentaAnticiposEstados.Anulado : PuntoVentaAnticiposEstados.Verificado
            }).ToList();

            return new PuntoVentaNpAnticiposDto
            {
                Id = cabecera.Id,
                Tc = cabecera.Tc,
                IdComprobante = cabecera.IdComprobante,
                Cuenta = cabecera.Cuenta,
                Cliente = cabecera.Cliente,
                Fecha = cabecera.Fecha,
                FechaEntrega = cabecera.FechaEntrega,
                Telefono = cabecera.Telefono,
                Observaciones = cabecera.Observaciones,
                ImporteComercial = cabecera.ImporteComercial,
                Facturada = cabecera.Facturada,
                Cobranzas = resultado,
                TotalAnticiposVigentes = resultado.Where(x => !x.Anulada).Sum(x => x.ImporteOriginal),
                TotalAnticiposVerificado = true,
                EstadoAnticipos = resultado.Any(x => !x.Anulada) ? PuntoVentaAnticiposEstados.Verificado : PuntoVentaAnticiposEstados.NoVerificado,
                Items = items
            };
        }, "No se pudo cargar la nota de pedido para editar.", ct);

    public Task<PuntoVentaNpAnticiposDto?> GetNotaPedidoAsync(string idComprobante, string? cuenta = null, CancellationToken ct = default, string tipoComprobante = "NP")
        => ExecuteLoggedAsync("GetNotaPedido", async token =>
        {
            var comprobante = (idComprobante ?? string.Empty).Trim();
            var cuentaNormalizada = (cuenta ?? string.Empty).Trim();
            var tipo = NormalizarTipoConsulta(tipoComprobante);
            if (comprobante.Length == 0)
                return null;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var marcaFacturadaSql = await ExisteTablaAsync(cn, "PROD_PEDIDO_ESTADO", token)
                ? " OR EXISTS (SELECT 1 FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = c.ID AND CONVERT(int, e.Estado) = 7)"
                : string.Empty;

            // Algunas instalaciones legacy no exponen todavía estos campos en las
            // tablas de movimientos. La consulta del detalle no debe fallar por una
            // columna opcional: los anticipos se leen de V_MV_CPTE y no dependen de
            // la información de preparación ni de la nota de una línea.
            var tieneFechaPreparacion = await ExisteColumnaAsync(cn, "V_MV_CPTE", "FechaPreparacion", token);
            var tieneCantidadPreparada = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "CANTIDADPREPARADA", token);
            var tieneCantidadEntregada = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "EntregadoMostrador", token);
            var tienePresentacion = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "PRESENTACION", token);
            var tieneObservacionesLinea = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "OBSERVACIONES", token);
            var fechaPreparacionSql = tieneFechaPreparacion
                ? "c.FECHAPREPARACION"
                : "CONVERT(datetime, NULL)";
            var observacionesLineaSql = tieneObservacionesLinea
                ? "LTRIM(RTRIM(ISNULL(i.OBSERVACIONES, '')))"
                : "CONVERT(nvarchar(4000), N'')";
            var cantidadPreparadaSql = tieneCantidadPreparada
                ? "CONVERT(decimal(18,4), ISNULL(i.CANTIDADPREPARADA, 0))"
                : "CONVERT(decimal(18,4), 0)";
            var cantidadEntregadaSql = tieneCantidadEntregada
                ? "CONVERT(decimal(18,4), ISNULL(i.EntregadoMostrador, 0))"
                : "CONVERT(decimal(18,4), 0)";
            var presentacionSql = tienePresentacion
                ? "LTRIM(RTRIM(ISNULL(i.PRESENTACION, '')))"
                : "CONVERT(nvarchar(50), N'')";

            var cabeceraSql = $"""
                SELECT TOP (1)
                    c.ID,
                    CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                    LTRIM(RTRIM(c.TC)) AS Tc,
                    LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                    LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                    ISNULL(c.CUENTA, '') AS CuentaClave,
                    LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente,
                    LTRIM(RTRIM(ISNULL(c.TELEFONO, ''))) AS Telefono,
                    LTRIM(RTRIM(CONVERT(nvarchar(max),
                        COALESCE(NULLIF(CONVERT(nvarchar(max), c.OBSERVACIONES), N''),
                                 CONVERT(nvarchar(max), ISNULL(c.COMENTARIOS, N'')))))) AS Observaciones,
                    c.FECHA AS Fecha,
                    c.FECHAENTREGA AS FechaEntrega,
                    {fechaPreparacionSql} AS FechaPreparacion,
                    CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteComercial,
                    CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada,
                    CONVERT(bit, ISNULL(c.BLOQUEADA, 0)) AS Bloqueada,
                    CONVERT(bit, ISNULL(c.FINALIZADA, 0)) AS Finalizada,
                    CONVERT(bit, CASE WHEN '{tipo}' = 'NP' AND (NOT EXISTS
                        (SELECT 1 FROM dbo.VT_V_MV_INSUMOS_SALDOSRM s
                         WHERE s.TC = c.TC AND s.IDCOMPROBANTE = c.IDCOMPROBANTE
                           AND LTRIM(RTRIM(s.TC)) = 'NP'
                           AND LTRIM(RTRIM(s.IDCOMPROBANTE)) = LTRIM(RTRIM(c.IDCOMPROBANTE))
                           AND ISNULL(s.SALDO, 0) > 0){marcaFacturadaSql.Replace("c.ID", "c.ID", StringComparison.Ordinal)}) THEN 1 ELSE 0 END) AS Facturada,
                    CONVERT(bit, ISNULL(c.CERRADA, 0)) AS Cerrada
                FROM dbo.V_MV_CPTE c
                -- Las igualdades directas permiten usar índices; LTRIM solo recorre tablas enteras.
                WHERE c.TC IN ('{tipo}', ' {tipo}', '  {tipo}')
                  AND c.IDCOMPROBANTE = @Comprobante
                  AND (@Cuenta = '' OR LTRIM(RTRIM(c.CUENTA)) = @Cuenta)
                ORDER BY c.ID DESC;
                """;

            var cabecera = await cn.QuerySingleOrDefaultAsync<NpCabecera>(new CommandDefinition(
                cabeceraSql,
                new { Comprobante = comprobante, Cuenta = cuentaNormalizada },
                cancellationToken: token));
            if (cabecera is null)
                return null;

            var items = (await cn.QueryAsync<PuntoVentaNpItemDto>(new CommandDefinition($"""
                SELECT
                    i.ID AS LineaId,
                    LTRIM(RTRIM(ISNULL(i.IDARTICULO, ''))) AS IdArticulo,
                    LTRIM(RTRIM(ISNULL(i.DESCRIPCION, ''))) AS Descripcion,
                    CONVERT(decimal(18,4), ISNULL(i.CANTIDAD, 0)) AS Cantidad,
                    CONVERT(decimal(18,2), {PuntoVentaNpSql.PrecioUnitario("i")}) AS Precio,
                    CONVERT(decimal(18,2), ISNULL(i.TOTAL, i.IMPORTE)) AS Importe,
                    {cantidadPreparadaSql} AS CantidadPreparada,
                    {cantidadEntregadaSql} AS CantidadEntregada,
                    {presentacionSql} AS Presentacion,
                    {observacionesLineaSql} AS Observaciones
                FROM dbo.V_MV_CPTEINSUMOS i
                WHERE i.TC IN ('{tipo}', ' {tipo}', '  {tipo}')
                  AND i.IDCOMPROBANTE = @Comprobante
                  AND ISNULL(i.IDCOMPLEMENTO, 0) = @IdComplemento
                ORDER BY i.SECUENCIA, i.ID;
                """, new { Comprobante = cabecera.IdComprobante, IdComplemento = cabecera.IdComplemento }, cancellationToken: token))).AsList();

            const string cobranzasSql = """
                SELECT
                    c.ID,
                    CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                    LTRIM(RTRIM(c.TC)) AS Tc,
                    LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                    LTRIM(RTRIM(ISNULL(c.PRVENTA, ''))) AS PrVenta,
                    LTRIM(RTRIM(CONVERT(nvarchar(max),
                        COALESCE(NULLIF(CONVERT(nvarchar(max), c.COMENTARIOS), N''),
                                 CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))))) AS Observaciones,
                    LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                    c.FECHA AS Fecha,
                    CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteOriginal,
                    CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada,
                    ISNULL(mp.CodigoMedioPago, '') AS CodigoMedioPago,
                    ISNULL(mp.DescripcionMedioPago, '') AS DescripcionMedioPago
                FROM dbo.V_MV_CPTE c
                OUTER APPLY
                (
                    SELECT TOP (1)
                        LTRIM(RTRIM(a.CUENTA)) AS CodigoMedioPago,
                        ISNULL(LTRIM(RTRIM(m.DESCRIPCION)), LTRIM(RTRIM(a.CUENTA))) AS DescripcionMedioPago
                    FROM dbo.MV_ASIENTOS a
                    LEFT JOIN dbo.MA_CUENTAS m ON LTRIM(RTRIM(m.CODIGO)) = LTRIM(RTRIM(a.CUENTA))
                    WHERE LTRIM(RTRIM(a.TC)) = LTRIM(RTRIM(c.TC))
                      AND LTRIM(RTRIM(a.SUCURSAL)) = LTRIM(RTRIM(c.SUCURSAL))
                      AND LTRIM(RTRIM(a.NUMERO)) = LTRIM(RTRIM(c.NUMERO))
                      AND LTRIM(RTRIM(a.LETRA)) = LTRIM(RTRIM(c.LETRA))
                      AND a.SECUENCIA > 1
                      AND LTRIM(RTRIM(a.[DEBE-HABER])) = 'D'
                    ORDER BY a.SECUENCIA
                ) mp
                WHERE c.CUENTA = @CuentaClave
                  AND c.TC IN ('CB', ' CB', '  CB', 'CBCT', 'CBFP')
                  AND c.FECHA >= @Desde
                  AND (
                      LTRIM(RTRIM(ISNULL(c.PRVENTA, ''))) = @PrVenta
                      OR LTRIM(RTRIM(CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))) = @LegacyObservation
                  )
                ORDER BY c.FECHA, c.ID;
                """;

            if (tipo == "RM")
                await AplicarPendienteRemitoAsync(cn, cabecera.IdComprobante, items, token);

            List<NpCobranza> cobranzas;
            try
            {
                cobranzas = tipo == "RM" ? [] : (await cn.QueryAsync<NpCobranza>(new CommandDefinition(
                    cobranzasSql,
                    new
                    {
                        PrVenta = cabecera.IdComprobante,
                        LegacyObservation = $"Cob.NP {cabecera.IdComprobante}",
                        cabecera.CuentaClave,
                        // Sin límite de fecha recorre todas las cobranzas de la cuenta (ver NotaPedidoAnticipo).
                        Desde = (cabecera.Fecha ?? DateTime.Today).AddDays(-NotaPedidoAnticipo.DiasAtrasCobranzas)
                    },
                    cancellationToken: token))).AsList();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "No se pudieron leer las cobranzas relacionadas de la NP {Comprobante}; se continúa con el detalle comercial.", cabecera.IdComprobante);
                cobranzas = [];
            }

            cobranzas = cobranzas
                .GroupBy(x => x.Id)
                .Select(x => x.First())
                .OrderBy(x => x.Fecha)
                .ThenBy(x => x.Id)
                .ToList();

            IReadOnlyList<NpAplicacion> aplicaciones;
            try
            {
                aplicaciones = cobranzas.Count == 0
                    ? Array.Empty<NpAplicacion>()
                    : (await cn.QueryAsync<NpAplicacion>(new CommandDefinition("""
                    SELECT
                        LTRIM(RTRIM(a.TC)) AS TcCobranza,
                        LTRIM(RTRIM(a.IDCOMPROBANTE)) AS IdCobranza,
                        LTRIM(RTRIM(ISNULL(a.TCO_ORIGEN, ''))) AS TcDestino,
                        LTRIM(RTRIM(ISNULL(a.IDCOMPROBANTE_ORIGEN, ''))) AS IdDestino,
                        CONVERT(decimal(18,2), ISNULL(a.IMPORTE, 0)) AS Importe
                    FROM dbo.MV_APLICACION a
                    WHERE a.CUENTA = @CuentaClave
                      AND a.IDCOMPROBANTE IN @Comprobantes
                      AND LTRIM(RTRIM(a.TC)) IN @Tipos;
                    """, new
                {
                    cabecera.CuentaClave,
                    Tipos = cobranzas.Select(x => x.Tc.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    Comprobantes = cobranzas.Select(x => x.IdComprobante.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                    }, cancellationToken: token))).AsList();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "No se pudieron leer las aplicaciones de anticipos de la NP {Comprobante}; se continúa sin aplicaciones.", cabecera.IdComprobante);
                aplicaciones = Array.Empty<NpAplicacion>();
            }

            IReadOnlyList<ComprobanteAccionDto> acciones;
            try
            {
                acciones = (await cn.QueryAsync<ComprobanteAccionDto>(new CommandDefinition("""
                SELECT
                    LTRIM(RTRIM(ISNULL(a.TIPO_ACCION, ''))) AS TipoAccion,
                    CAST(ISNULL(a.SYSTEMUSER, '') AS nvarchar(max)) AS Comentario,
                    a.FECHAHORA AS FechaHora,
                    LTRIM(RTRIM(ISNULL(a.USUARIO, ''))) AS Usuario,
                    LTRIM(RTRIM(ISNULL(a.PC, ''))) AS Pc,
                    LTRIM(RTRIM(ISNULL(a.PROCESO, ''))) AS Proceso
                FROM dbo.V_MV_CPTEACCIONES a
                WHERE a.TC IN ('NP', ' NP', '  NP')
                  AND a.IDCOMPROBANTE = @Comprobante
                  AND (@Cuenta = '' OR LTRIM(RTRIM(ISNULL(a.CUENTA, ''))) = @Cuenta)
                ORDER BY a.FECHAHORA DESC, a.ID DESC;
                """, new { Comprobante = cabecera.IdComprobante, Cuenta = cabecera.Cuenta }, cancellationToken: token))).AsList();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "No se pudieron leer las acciones de la NP {Comprobante}; se continúa sin historial.", cabecera.IdComprobante);
                acciones = Array.Empty<ComprobanteAccionDto>();
            }

            IReadOnlyList<PuntoVentaNpVersionDto> versiones = Array.Empty<PuntoVentaNpVersionDto>();
            try
            {
                var existeVersionado = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT CASE WHEN OBJECT_ID(N'dbo.ALFACORE_NP_VERSIONES', N'U') IS NULL THEN 0 ELSE 1 END;",
                    cancellationToken: token)) == 1;
                if (existeVersionado)
                {
                    var versionesRows = (await cn.QueryAsync<PuntoVentaNpVersionDto>(new CommandDefinition("""
                        SELECT ID_VERSION AS IdVersion, NUMERO_VERSION AS NumeroVersion,
                               LTRIM(RTRIM(USUARIO)) AS Usuario, FECHAHORA AS FechaHora,
                               IMPORTE_ANTERIOR AS ImporteAnterior, IMPORTE_NUEVO AS ImporteNuevo
                        FROM dbo.ALFACORE_NP_VERSIONES
                        WHERE ID_NOTA_PEDIDO = @Id AND LTRIM(RTRIM(TC)) = 'NP'
                        ORDER BY NUMERO_VERSION DESC;
                        """, new { Id = cabecera.Id }, cancellationToken: token))).AsList();
                    var detalles = (await cn.QueryAsync<PuntoVentaNpVersionDetalleDto>(new CommandDefinition("""
                        SELECT d.ID_VERSION AS IdVersion, LTRIM(RTRIM(d.TIPO_DATO)) AS TipoDato,
                               LTRIM(RTRIM(d.OPERACION)) AS Operacion, LTRIM(RTRIM(d.CAMPO)) AS Campo,
                               LTRIM(RTRIM(ISNULL(d.CLAVE_LINEA, ''))) AS ClaveLinea,
                               LTRIM(RTRIM(ISNULL(d.IDARTICULO, ''))) AS IdArticulo,
                               LTRIM(RTRIM(ISNULL(d.DESCRIPCION, ''))) AS Descripcion,
                               ISNULL(CONVERT(nvarchar(max), d.VALOR_ANTERIOR), '') AS ValorAnterior,
                               ISNULL(CONVERT(nvarchar(max), d.VALOR_NUEVO), '') AS ValorNuevo
                        FROM dbo.ALFACORE_NP_VERSIONES_DETALLE d
                        INNER JOIN dbo.ALFACORE_NP_VERSIONES v ON v.ID_VERSION = d.ID_VERSION
                        WHERE v.ID_NOTA_PEDIDO = @Id AND LTRIM(RTRIM(v.TC)) = 'NP'
                        ORDER BY d.ID_DETALLE;
                        """, new { Id = cabecera.Id }, cancellationToken: token))).AsList();
                    versiones = versionesRows.Select(x => new PuntoVentaNpVersionDto
                    {
                        IdVersion = x.IdVersion,
                        NumeroVersion = x.NumeroVersion,
                        Usuario = x.Usuario,
                        FechaHora = x.FechaHora,
                        ImporteAnterior = x.ImporteAnterior,
                        ImporteNuevo = x.ImporteNuevo,
                        Detalles = detalles.Where(d => d.IdVersion == x.IdVersion).ToList()
                    }).ToList();
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "No se pudo leer el versionado de la NP {Comprobante}; se continúa sin versiones.", cabecera.IdComprobante);
            }

            var aplicacionesPorCobranza = aplicaciones
                .GroupBy(x => (Tc: x.TcCobranza, Id: x.IdCobranza), StringTupleComparer.Instance)
                .ToDictionary(x => x.Key, x => (IReadOnlyList<NpAplicacion>)x.ToList(), StringTupleComparer.Instance);

            var resultadoCobranzas = cobranzas.Select(cobranza =>
            {
                var key = (Tc: cobranza.Tc, Id: cobranza.IdComprobante);
                var relacionadas = aplicacionesPorCobranza.TryGetValue(key, out var filas)
                    ? filas
                    : Array.Empty<NpAplicacion>();
                var calculo = PuntoVentaAnticiposCalculador.Calcular(cobranza.ImporteOriginal, cobranza.Anulada, relacionadas
                    .Select(x => new PuntoVentaNpAplicacionDto
                    {
                        TcCobranza = x.TcCobranza,
                        IdCobranza = x.IdCobranza,
                        TcDestino = x.TcDestino,
                        IdDestino = x.IdDestino,
                        Importe = x.Importe
                    }).ToList());
                var relacion = PuntoVentaAnticiposCalculador.ClasificarRelacion(
                    cobranza.PrVenta, cobranza.Observaciones, cabecera.IdComprobante);

                return new PuntoVentaNpCobranzaDto
                {
                    Id = cobranza.Id,
                    IdComplemento = cobranza.IdComplemento,
                    Tc = cobranza.Tc,
                    IdComprobante = cobranza.IdComprobante,
                    PrVenta = cobranza.PrVenta,
                    Observaciones = cobranza.Observaciones,
                    Cuenta = cobranza.Cuenta,
                    Fecha = cobranza.Fecha,
                    ImporteOriginal = cobranza.ImporteOriginal,
                    CodigoMedioPago = cobranza.CodigoMedioPago,
                    DescripcionMedioPago = cobranza.DescripcionMedioPago,
                    Anulada = cobranza.Anulada,
                    ImporteAplicado = calculo.Aplicado,
                    ImporteDisponible = calculo.Disponible,
                    ImporteDisponibleVerificado = calculo.Verificado,
                    EstadoDisponible = calculo.Estado,
                    TipoRelacion = relacion.Tipo,
                    RelacionVerificada = relacion.Verificada,
                    AdvertenciaRelacion = relacion.Advertencia,
                    Aplicaciones = relacionadas.Select(x => new PuntoVentaNpAplicacionDto
                    {
                        TcCobranza = x.TcCobranza,
                        IdCobranza = x.IdCobranza,
                        TcDestino = x.TcDestino,
                        IdDestino = x.IdDestino,
                        Importe = x.Importe
                    }).ToList()
                };
            }).ToList();

            var total = PuntoVentaAnticiposCalculador.Totalizar(resultadoCobranzas);
            return new PuntoVentaNpAnticiposDto
            {
                Id = cabecera.Id,
                Tc = cabecera.Tc,
                IdComprobante = cabecera.IdComprobante,
                Cuenta = cabecera.Cuenta,
                Cliente = cabecera.Cliente,
                Fecha = cabecera.Fecha,
                FechaEntrega = cabecera.FechaEntrega,
                FechaPreparacion = cabecera.FechaPreparacion,
                Telefono = cabecera.Telefono,
                Observaciones = cabecera.Observaciones,
                ImporteComercial = cabecera.ImporteComercial,
                EstadoComprobante = Estado(cabecera),
                Facturada = cabecera.Facturada,
                Cobranzas = resultadoCobranzas,
                TotalAnticiposVigentes = total.Total,
                TotalAnticiposVerificado = total.Verificado,
                EstadoAnticipos = total.Estado,
                EstadoProduccion = EstadoProduccion(cabecera, items),
                Acciones = acciones,
                Versiones = versiones,
                Items = items
            };
        }, "No se pudieron consultar los anticipos de la nota de pedido.", ct);

    public Task<PuntoVentaNpAnticiposDto?> GetNotaPedidoParaFacturarAsync(string idComprobante, string? cuenta = null, CancellationToken ct = default, string tipoComprobante = "NP")
        => ExecuteLoggedAsync("GetNotaPedidoParaFacturar", async token =>
        {
            var comprobante = (idComprobante ?? string.Empty).Trim();
            var cuentaNormalizada = (cuenta ?? string.Empty).Trim();
            var tipo = NormalizarTipoConsulta(tipoComprobante);
            if (comprobante.Length == 0)
                return null;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var marcaFacturadaSql = await ExisteTablaAsync(cn, "PROD_PEDIDO_ESTADO", token)
                ? " OR EXISTS (SELECT 1 FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = c.ID AND CONVERT(int, e.Estado) = 7)"
                : string.Empty;

            var tieneObservacionesLinea = await ExisteColumnaAsync(cn, "V_MV_CPTEINSUMOS", "OBSERVACIONES", token);
            var observacionesLineaSql = tieneObservacionesLinea
                ? "LTRIM(RTRIM(ISNULL(i.OBSERVACIONES, N'')))"
                : "CONVERT(nvarchar(4000), N'')";

            var cabeceraSql = $"""
                SELECT TOP (1)
                    c.ID,
                    CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                    LTRIM(RTRIM(c.TC)) AS Tc,
                    LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                    LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                    LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente,
                    CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteComercial,
                    CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada,
                    CONVERT(bit, ISNULL(c.BLOQUEADA, 0)) AS Bloqueada,
                    CONVERT(bit, ISNULL(c.FINALIZADA, 0)) AS Finalizada,
                    CONVERT(bit, CASE WHEN '{tipo}' = 'NP' AND (NOT EXISTS
                        (SELECT 1 FROM dbo.VT_V_MV_INSUMOS_SALDOSRM s
                         WHERE s.TC = c.TC AND s.IDCOMPROBANTE = c.IDCOMPROBANTE
                           AND LTRIM(RTRIM(s.TC)) = 'NP'
                           AND LTRIM(RTRIM(s.IDCOMPROBANTE)) = LTRIM(RTRIM(c.IDCOMPROBANTE))
                           AND ISNULL(s.SALDO, 0) > 0){marcaFacturadaSql}) THEN 1 ELSE 0 END) AS Facturada,
                    CONVERT(bit, ISNULL(c.CERRADA, 0)) AS Cerrada
                FROM dbo.V_MV_CPTE c
                WHERE LTRIM(RTRIM(c.TC)) = '{tipo}'
                  AND LTRIM(RTRIM(c.IDCOMPROBANTE)) = @Comprobante
                  AND (@Cuenta = '' OR LTRIM(RTRIM(c.CUENTA)) = @Cuenta)
                ORDER BY c.ID DESC;
                """;

            var cabecera = await cn.QuerySingleOrDefaultAsync<NpCabecera>(new CommandDefinition(
                cabeceraSql, new { Comprobante = comprobante, Cuenta = cuentaNormalizada }, cancellationToken: token));
            if (cabecera is null)
                return null;

            var items = (await cn.QueryAsync<PuntoVentaNpItemDto>(new CommandDefinition($"""
                SELECT
                    i.ID AS LineaId,
                    LTRIM(RTRIM(ISNULL(i.IDARTICULO, ''))) AS IdArticulo,
                    LTRIM(RTRIM(ISNULL(i.DESCRIPCION, ''))) AS Descripcion,
                    CONVERT(decimal(18,4), ISNULL(i.CANTIDAD, 0)) AS Cantidad,
                    CONVERT(decimal(18,2), CASE WHEN ISNULL(i.CANTIDAD, 0) = 0 THEN ISNULL(i.IMPORTE, 0)
                        ELSE ISNULL(i.TOTAL, i.IMPORTE) / NULLIF(i.CANTIDAD, 0) END) AS Precio,
                    CONVERT(decimal(18,2), ISNULL(i.TOTAL, i.IMPORTE)) AS Importe,
                    CONVERT(decimal(18,4), 0) AS CantidadEntregada,
                    CONVERT(nvarchar(100), N'') AS Presentacion,
                    {observacionesLineaSql} AS Observaciones
                FROM dbo.V_MV_CPTEINSUMOS i
                WHERE LTRIM(RTRIM(i.TC)) = '{tipo}'
                  AND LTRIM(RTRIM(i.IDCOMPROBANTE)) = @Comprobante
                  AND ISNULL(i.IDCOMPLEMENTO, 0) = @IdComplemento
                ORDER BY i.SECUENCIA, i.ID;
                """, new { Comprobante = cabecera.IdComprobante, IdComplemento = cabecera.IdComplemento }, cancellationToken: token))).AsList();

            // La facturación necesita todos los anticipos y su saldo, pero no el
            // historial de acciones/versiones que carga GetNotaPedidoAsync.
            // Primero se busca por PRVENTA sin aplicar funciones a la columna,
            // para permitir el uso del índice en las bases legacy.
            const string cobranzasRelacionadasSql = """
                SELECT
                    c.ID,
                    CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                    LTRIM(RTRIM(c.TC)) AS Tc,
                    LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                    LTRIM(RTRIM(ISNULL(c.PRVENTA, ''))) AS PrVenta,
                    LTRIM(RTRIM(CONVERT(nvarchar(max),
                        COALESCE(NULLIF(CONVERT(nvarchar(max), c.COMENTARIOS), N''),
                                 CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))))) AS Observaciones,
                    LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                    c.FECHA AS Fecha,
                    CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteOriginal,
                    CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada
                FROM dbo.V_MV_CPTE c
                WHERE c.CUENTA = @CuentaClave
                  AND c.TC IN ('CB', ' CB', '  CB', 'CBCT', 'CBFP')
                  AND ISNULL(c.ANULADA, 0) = 0
                  AND c.PRVENTA IN (@Comprobante, ' ' + @Comprobante, '  ' + @Comprobante)
                ORDER BY c.FECHA, c.ID;
                """;

            var cobranzas = (await cn.QueryAsync<NpCobranza>(new CommandDefinition(
                cobranzasRelacionadasSql,
                new { Comprobante = cabecera.IdComprobante, cabecera.CuentaClave },
                cancellationToken: token))).AsList();

            if (cobranzas.Count == 0)
            {
                cobranzas = (await cn.QueryAsync<NpCobranza>(new CommandDefinition("""
                    SELECT
                        c.ID,
                        CONVERT(int, ISNULL(c.IDCOMPLEMENTO, 0)) AS IdComplemento,
                        LTRIM(RTRIM(c.TC)) AS Tc,
                        LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                        LTRIM(RTRIM(ISNULL(c.PRVENTA, ''))) AS PrVenta,
                        LTRIM(RTRIM(CONVERT(nvarchar(max),
                            COALESCE(NULLIF(CONVERT(nvarchar(max), c.COMENTARIOS), N''),
                                     CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))))) AS Observaciones,
                        LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                        c.FECHA AS Fecha,
                        CONVERT(decimal(18,2), ISNULL(c.IMPORTE, 0)) AS ImporteOriginal,
                        CONVERT(bit, ISNULL(c.ANULADA, 0)) AS Anulada
                    FROM dbo.V_MV_CPTE c
                    WHERE c.CUENTA = @CuentaClave
                      AND c.TC IN ('CB', ' CB', '  CB', 'CBCT', 'CBFP')
                      AND ISNULL(c.ANULADA, 0) = 0
                      AND LTRIM(RTRIM(CONVERT(nvarchar(max), ISNULL(c.OBSERVACIONES, N'')))) = @LegacyObservation
                    ORDER BY c.FECHA, c.ID;
                    """, new
                {
                    cabecera.CuentaClave,
                    LegacyObservation = $"Cob.NP {cabecera.IdComprobante}"
                }, cancellationToken: token))).AsList();
            }

            cobranzas = cobranzas
                .GroupBy(x => x.Id)
                .Select(x => x.First())
                .OrderBy(x => x.Fecha)
                .ThenBy(x => x.Id)
                .ToList();

            var aplicaciones = cobranzas.Count == 0
                ? []
                : (await cn.QueryAsync<NpAplicacion>(new CommandDefinition("""
                    SELECT
                        LTRIM(RTRIM(a.TC)) AS TcCobranza,
                        LTRIM(RTRIM(a.IDCOMPROBANTE)) AS IdCobranza,
                        LTRIM(RTRIM(ISNULL(a.TCO_ORIGEN, ''))) AS TcDestino,
                        LTRIM(RTRIM(ISNULL(a.IDCOMPROBANTE_ORIGEN, ''))) AS IdDestino,
                        CONVERT(decimal(18,2), ISNULL(a.IMPORTE, 0)) AS Importe
                    FROM dbo.MV_APLICACION a
                    WHERE a.CUENTA = @CuentaClave
                      AND a.IDCOMPROBANTE IN @Comprobantes
                      AND LTRIM(RTRIM(a.TC)) IN @Tipos;
                    """, new
                {
                    cabecera.CuentaClave,
                    Tipos = cobranzas.Select(x => x.Tc.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    Comprobantes = cobranzas.Select(x => x.IdComprobante.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                }, cancellationToken: token))).AsList();

            var aplicacionesPorCobranza = aplicaciones
                .GroupBy(x => (Tc: x.TcCobranza, Id: x.IdCobranza), StringTupleComparer.Instance)
                .ToDictionary(x => x.Key, x => (IReadOnlyList<NpAplicacion>)x.ToList(), StringTupleComparer.Instance);

            var resultadoCobranzas = cobranzas.Select(cobranza =>
            {
                var key = (Tc: cobranza.Tc, Id: cobranza.IdComprobante);
                var relacionadas = aplicacionesPorCobranza.TryGetValue(key, out var filas)
                    ? filas
                    : Array.Empty<NpAplicacion>();
                var calculo = PuntoVentaAnticiposCalculador.Calcular(cobranza.ImporteOriginal, cobranza.Anulada,
                    relacionadas.Select(x => new PuntoVentaNpAplicacionDto
                    {
                        TcCobranza = x.TcCobranza,
                        IdCobranza = x.IdCobranza,
                        TcDestino = x.TcDestino,
                        IdDestino = x.IdDestino,
                        Importe = x.Importe
                    }).ToList());
                var relacion = PuntoVentaAnticiposCalculador.ClasificarRelacion(
                    cobranza.PrVenta, cobranza.Observaciones, cabecera.IdComprobante);

                return new PuntoVentaNpCobranzaDto
                {
                    Id = cobranza.Id,
                    IdComplemento = cobranza.IdComplemento,
                    Tc = cobranza.Tc,
                    IdComprobante = cobranza.IdComprobante,
                    PrVenta = cobranza.PrVenta,
                    Observaciones = cobranza.Observaciones,
                    Cuenta = cobranza.Cuenta,
                    Fecha = cobranza.Fecha,
                    ImporteOriginal = cobranza.ImporteOriginal,
                    Anulada = cobranza.Anulada,
                    ImporteAplicado = calculo.Aplicado,
                    ImporteDisponible = calculo.Disponible,
                    ImporteDisponibleVerificado = calculo.Verificado,
                    EstadoDisponible = calculo.Estado,
                    TipoRelacion = relacion.Tipo,
                    RelacionVerificada = relacion.Verificada,
                    AdvertenciaRelacion = relacion.Advertencia,
                    Aplicaciones = relacionadas.Select(x => new PuntoVentaNpAplicacionDto
                    {
                        TcCobranza = x.TcCobranza,
                        IdCobranza = x.IdCobranza,
                        TcDestino = x.TcDestino,
                        IdDestino = x.IdDestino,
                        Importe = x.Importe
                    }).ToList()
                };
            }).ToList();

            var totalAnticipos = PuntoVentaAnticiposCalculador.Totalizar(resultadoCobranzas);

            return new PuntoVentaNpAnticiposDto
            {
                Id = cabecera.Id,
                Tc = cabecera.Tc,
                IdComprobante = cabecera.IdComprobante,
                Cuenta = cabecera.Cuenta,
                Cliente = cabecera.Cliente,
                Fecha = cabecera.Fecha,
                FechaEntrega = cabecera.FechaEntrega,
                ImporteComercial = cabecera.ImporteComercial,
                EstadoComprobante = Estado(cabecera),
                Facturada = cabecera.Facturada,
                Cobranzas = resultadoCobranzas,
                TotalAnticiposVigentes = totalAnticipos.Total,
                TotalAnticiposVerificado = totalAnticipos.Verificado,
                EstadoAnticipos = totalAnticipos.Estado,
                Items = items
            };
        }, "No se pudo cargar la nota de pedido para facturar.", ct);

    private static string Estado(NpCabecera cabecera)
        => cabecera.Anulada ? "ANULADA"
            : cabecera.Bloqueada ? "BLOQUEADA"
            : cabecera.Finalizada ? "FINALIZADA"
            : cabecera.Cerrada ? "CERRADA"
            : "PENDIENTE";

    public async Task MarcarEntregadaAsync(int id, string usuario, CancellationToken ct = default)
    {
        await ExecuteLoggedAsync("MarcarEntregada", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var marcaFacturadaSql = await ExisteTablaAsync(cn, "PROD_PEDIDO_ESTADO", token)
                ? " OR EXISTS (SELECT 1 FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = c.ID AND CONVERT(int, e.Estado) = 7)"
                : string.Empty;
            var comprobante = await cn.QuerySingleOrDefaultAsync<string>(new CommandDefinition($"""
                SELECT TOP (1) LTRIM(RTRIM(c.IDCOMPROBANTE))
                FROM dbo.V_MV_CPTE c
                WHERE c.ID = @Id AND LTRIM(RTRIM(c.TC)) = 'NP'
                  AND ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.FINALIZADA, 0) = 0 AND ISNULL(c.CERRADA, 0) = 0
                  AND (NOT EXISTS (
                      SELECT 1 FROM dbo.VT_V_MV_INSUMOS_SALDOSRM s
                      WHERE s.TC = c.TC AND s.IDCOMPROBANTE = c.IDCOMPROBANTE
                        AND LTRIM(RTRIM(s.TC)) = 'NP'
                        AND LTRIM(RTRIM(s.IDCOMPROBANTE)) = LTRIM(RTRIM(c.IDCOMPROBANTE))
                        AND ISNULL(s.SALDO, 0) > 0){marcaFacturadaSql});
                """, new { Id = id }, cancellationToken: token));
            if (string.IsNullOrWhiteSpace(comprobante))
                throw new AppUserFacingException("El pedido todavía no está facturado, ya fue entregado o no existe.", string.Empty);

            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.V_MV_CPTE
                   SET FINALIZADA = 1, FECHAFINALIZACION = GETDATE()
                 WHERE ID = @Id AND LTRIM(RTRIM(TC)) = 'NP'
                   AND ISNULL(FINALIZADA, 0) = 0 AND ISNULL(CERRADA, 0) = 0;
                """, new { Id = id }, cancellationToken: token));
            await appEvents.LogAuditAsync(ModuleName, "MarcarEntregada", "V_MV_CPTE", comprobante,
                $"Pedido {comprobante} marcado como entregado.", new { Id = id, Usuario = (usuario ?? string.Empty).Trim() }, token);
            return true;
        }, "No se pudo marcar el pedido como entregado.", ct);
    }

    private sealed class PuntoVentaNpResumenRow
    {
        public int Id { get; init; }
        public int IdComplemento { get; init; }
        public string IdComprobante { get; init; } = string.Empty;
        public string Cuenta { get; init; } = string.Empty;
        public string Cliente { get; init; } = string.Empty;
        public string Telefono { get; init; } = string.Empty;
        public string Comentarios { get; init; } = string.Empty;
        public DateTime? Fecha { get; init; }
        public DateTime? FechaEntrega { get; init; }
        public decimal ImporteComercial { get; init; }
        public decimal? TotalAnticiposVigentes { get; init; }
        public bool TotalAnticiposVerificado { get; init; }
        public string EstadoAnticipos { get; init; } = string.Empty;
        public string EstadoComprobante { get; init; } = string.Empty;
        public bool Facturada { get; init; }
        public string EstadoProduccion { get; init; } = string.Empty;
        public string EstadoEntrega { get; init; } = string.Empty;
        public int Total { get; init; }
    }

    private sealed class AnticipoListadoRow
    {
        public string IdNotaPedido { get; init; } = string.Empty;
        public decimal Importe { get; init; }
    }

    private async Task<T> ExecuteLoggedAsync<T>(string action, Func<CancellationToken, Task<T>> operation, string userMessage, CancellationToken ct)
    {
        try
        {
            return await operation(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logger.LogInformation("Operacion cancelada {Module}.{Action}", ModuleName, action);
            throw;
        }
        catch (AppValidationException)
        {
            throw;
        }
        catch (AppUserFacingException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var mensaje = ex is SqlException { Number: -2 }
                ? $"{userMessage} La consulta tardó más de lo permitido; probá nuevamente o acotá los filtros."
                : userMessage;
            var incidentId = await appEvents.LogErrorAsync(ModuleName, action, ex, mensaje, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(mensaje, incidentId, ex);
        }
    }

    private sealed class NpCabecera
    {
        public int Id { get; init; }
        public int IdComplemento { get; init; }
        public string Tc { get; init; } = string.Empty;
        public string IdComprobante { get; init; } = string.Empty;
        public string Cuenta { get; init; } = string.Empty;
        public string CuentaClave { get; init; } = string.Empty;
        public string Cliente { get; init; } = string.Empty;
        public string Telefono { get; init; } = string.Empty;
        public DateTime? Fecha { get; init; }
        public DateTime? FechaEntrega { get; init; }
        public DateTime? FechaPreparacion { get; init; }
        public string Observaciones { get; init; } = string.Empty;
        public decimal ImporteComercial { get; init; }
        public bool Anulada { get; init; }
        public bool Bloqueada { get; init; }
        public bool Finalizada { get; init; }
        public bool Facturada { get; init; }
        public bool Cerrada { get; init; }
    }

    private static string EstadoProduccion(NpCabecera cabecera, IReadOnlyList<PuntoVentaNpItemDto> items)
    {
        if (cabecera.Anulada || cabecera.Bloqueada || items.Count == 0)
            return "PENDIENTE";

        var cantidadTotal = items.Sum(x => x.Cantidad);
        var cantidadPreparada = items.Sum(x => Math.Max(x.CantidadPreparada, 0m));
        if (cabecera.Finalizada || cantidadTotal > 0m && cantidadPreparada >= cantidadTotal)
            return "LISTO";
        return cantidadPreparada > 0m ? "EN_PREPARACION" : "PENDIENTE";
    }

    private sealed class NpCobranza
    {
        public int Id { get; init; }
        public int IdComplemento { get; init; }
        public string Tc { get; init; } = string.Empty;
        public string IdComprobante { get; init; } = string.Empty;
        public string PrVenta { get; init; } = string.Empty;
        public string Observaciones { get; init; } = string.Empty;
        public string Cuenta { get; init; } = string.Empty;
        public DateTime? Fecha { get; init; }
        public decimal ImporteOriginal { get; init; }
        public string CodigoMedioPago { get; init; } = string.Empty;
        public string DescripcionMedioPago { get; init; } = string.Empty;
        public bool Anulada { get; init; }
    }

    private sealed class NpAplicacion
    {
        public string TcCobranza { get; init; } = string.Empty;
        public string IdCobranza { get; init; } = string.Empty;
        public string TcDestino { get; init; } = string.Empty;
        public string IdDestino { get; init; } = string.Empty;
        public decimal Importe { get; init; }
    }

    private sealed class StringTupleComparer : IEqualityComparer<(string Tc, string Id)>
    {
        public static StringTupleComparer Instance { get; } = new();
        public bool Equals((string Tc, string Id) x, (string Tc, string Id) y)
            => string.Equals(x.Tc, y.Tc, StringComparison.OrdinalIgnoreCase)
               && string.Equals(x.Id, y.Id, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string Tc, string Id) obj)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Tc), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Id));
    }
}
