using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Un pedido que pasó de estado por el avance de sus órdenes.</summary>
internal sealed record PedidoAvanzado(int IdCpte, string IdComprobante, string Cliente, string Telefono, DateTime? FechaEntrega, PedidoEstado Estado);

/// <summary>
/// Acceso a datos del vínculo órdenes ↔ pedidos (PROD_OP_PEDIDO). Lo usan las órdenes de producción y el tablero.
/// Las reglas están en <see cref="ProduccionVinculoCalculo"/>.
/// </summary>
internal static class ProduccionVinculos
{
    public static async Task<bool> DisponibleAsync(SqlConnection cn, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT CASE WHEN OBJECT_ID(N'dbo.PROD_OP_PEDIDO', N'U') IS NULL OR OBJECT_ID(N'dbo.PROD_OP', N'U') IS NULL
                          OR OBJECT_ID(N'dbo.PROD_PEDIDO_ESTADO', N'U') IS NULL THEN 0 ELSE 1 END;
            """, cancellationToken: ct)) == 1;

    /// <summary>
    /// Reparte las órdenes abiertas y el stock libre entre los pedidos pendientes que entregan alrededor de la fecha
    /// (mismo rango que usa el plan) y adelanta sus estados. La cobertura con stock se recalcula cada vez.
    /// </summary>
    public static async Task<List<PedidoAvanzado>> VincularAsync(SqlConnection cn, DateTime fecha, int diasAnticipo, int diasAtrasados, string usuario, CancellationToken ct)
    {
        var demanda = await DemandaAsync(cn, null, fecha.Date.AddDays(-diasAtrasados), fecha.Date.AddDays(diasAnticipo + 1), ct);
        if (demanda.Count == 0) return [];
        var idsPedidos = demanda.Select(x => x.IdCpte).Distinct().ToArray();
        var articulos = demanda.Select(x => x.Articulo).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        await using (var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct))
        {
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.PROD_OP_PEDIDO WHERE IdOp = 0 AND IdCpte IN @Ids;",
                new { Ids = idsPedidos }, tx, cancellationToken: ct));

            var vinculado = (await VinculosAsync(cn, tx, idsPedidos, ct)).Where(x => x.Estado != OpEstado.Anulada).Select(x => x.Vinculo).ToList();

            // Lo ya producido o apartado para pedidos que todavía no se entregaron está en el stock, pero reservado.
            var reservado = (await cn.QueryAsync<(string Articulo, decimal Cantidad)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(v.Articulo)), SUM(v.Cantidad) FROM dbo.PROD_OP_PEDIDO v
                LEFT JOIN dbo.PROD_OP o ON o.IdOp = v.IdOp
                JOIN dbo.V_MV_CPTE c ON c.ID = v.IdCpte AND ISNULL(c.FINALIZADA, 0) = 0 AND ISNULL(c.ANULADA, 0) = 0
                WHERE (v.IdOp = 0 OR o.Estado = 2) AND v.Articulo IN @Articulos GROUP BY LTRIM(RTRIM(v.Articulo));
                """, new { Articulos = articulos }, tx, cancellationToken: ct))).ToDictionary(x => x.Articulo, x => x.Cantidad, StringComparer.OrdinalIgnoreCase);
            var stock = (await cn.QueryAsync<(string Articulo, decimal Saldo)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IDArticulo)), CONVERT(decimal(18,4), SUM(ISNULL(CantidadUD, 0))) FROM dbo.V_MV_STOCK
                WHERE ISNULL(Anulado, 0) = 0 AND LTRIM(RTRIM(IDArticulo)) IN @Articulos GROUP BY LTRIM(RTRIM(IDArticulo));
                """, new { Articulos = articulos }, tx, commandTimeout: 90, cancellationToken: ct)))
                .ToDictionary(x => x.Articulo, x => x.Saldo - reservado.GetValueOrDefault(x.Articulo), StringComparer.OrdinalIgnoreCase);

            var libres = (await cn.QueryAsync<(int IdOp, string Articulo, decimal Cantidad)>(new CommandDefinition("""
                SELECT o.IdOp, LTRIM(RTRIM(l.Articulo)),
                       CONVERT(decimal(18,4), l.CantidadPlan - ISNULL((SELECT SUM(v.Cantidad) FROM dbo.PROD_OP_PEDIDO v WHERE v.IdOp = o.IdOp AND v.Articulo = l.Articulo), 0))
                FROM dbo.PROD_OP o JOIN dbo.PROD_OP_LINEA l ON l.IdOp = o.IdOp
                WHERE o.Estado IN (0, 1) AND l.Articulo IN @Articulos;
                """, new { Articulos = articulos }, tx, cancellationToken: ct))).Select(x => new OrdenDisponible(x.IdOp, x.Articulo, x.Cantidad)).ToList();

            foreach (var v in ProduccionVinculoCalculo.Asignar(demanda, vinculado, stock, libres))
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.PROD_OP_PEDIDO (IdOp, IdCpte, IdComprobante, Articulo, Cantidad, FechaHora)
                    VALUES (@IdOp, @IdCpte, @IdComprobante, @Articulo, @Cantidad, GETDATE());
                    """, v, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
        }
        return await SincronizarAsync(cn, idsPedidos, permitirRetroceso: false, usuario, "Según las órdenes de producción", ct);
    }

    /// <summary>Pedidos que tienen algo asignado de una orden.</summary>
    public static async Task<int[]> PedidosDeOrdenAsync(SqlConnection cn, int idOp, CancellationToken ct)
        => (await cn.QueryAsync<int>(new CommandDefinition("SELECT DISTINCT IdCpte FROM dbo.PROD_OP_PEDIDO WHERE IdOp = @Id;",
            new { Id = idOp }, cancellationToken: ct))).ToArray();

    /// <summary>Si la orden confirmada produjo menos de lo repartido, se le saca a los pedidos de entrega más lejana.</summary>
    public static async Task RecortarAsync(SqlConnection cn, int idOp, CancellationToken ct)
    {
        var filas = (await cn.QueryAsync<(int Id, string Articulo, decimal Cantidad, decimal Producido)>(new CommandDefinition("""
            SELECT v.IdOpPedido, LTRIM(RTRIM(v.Articulo)), v.Cantidad,
                   CONVERT(decimal(18,4), ISNULL((SELECT SUM(ISNULL(l.CantidadReal, l.CantidadPlan)) FROM dbo.PROD_OP_LINEA l WHERE l.IdOp = v.IdOp AND l.Articulo = v.Articulo), 0))
            FROM dbo.PROD_OP_PEDIDO v LEFT JOIN dbo.V_MV_CPTE c ON c.ID = v.IdCpte
            WHERE v.IdOp = @Id
            ORDER BY v.Articulo, ISNULL(c.FECHAENTREGA, c.FECHA), v.IdCpte;
            """, new { Id = idOp }, cancellationToken: ct))).AsList();
        foreach (var g in filas.GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase))
        {
            var lista = g.ToList();
            var nuevas = ProduccionVinculoCalculo.Recortar(lista.Select(x => x.Cantidad).ToList(), lista[0].Producido);
            for (var i = 0; i < lista.Count; i++)
                if (nuevas[i] != lista[i].Cantidad)
                    await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.PROD_OP_PEDIDO SET Cantidad = @Cantidad WHERE IdOpPedido = @Id;",
                        new { Cantidad = nuevas[i], lista[i].Id }, cancellationToken: ct));
        }
    }

    /// <summary>
    /// Ajusta el estado de los pedidos a lo que dicen sus órdenes. Normalmente solo adelanta (no pisa un cambio hecho a
    /// mano); al anular una orden puede retroceder lo que todavía no está Listo.
    /// </summary>
    public static async Task<List<PedidoAvanzado>> SincronizarAsync(
        SqlConnection cn, int[] idsPedidos, bool permitirRetroceso, string usuario, string nota, CancellationToken ct)
    {
        var cambios = new List<PedidoAvanzado>();
        if (idsPedidos.Length == 0) return cambios;
        var demanda = (await DemandaPorPedidoAsync(cn, idsPedidos, ct)).ToLookup(x => x.IdCpte);
        var vinculos = (await VinculosAsync(cn, null, idsPedidos, ct)).ToList();
        var porPedido = vinculos.ToLookup(x => x.Vinculo.IdCpte);
        var ordenes = vinculos.Where(x => x.Vinculo.IdOp > 0).GroupBy(x => x.Vinculo.IdOp).ToDictionary(g => g.Key, g => g.First().Estado);
        var pedidos = await cn.QueryAsync<(int Id, string IdComprobante, string Cliente, string Telefono, DateTime? FechaEntrega, int Estado)>(new CommandDefinition("""
            SELECT c.ID, LTRIM(RTRIM(c.IDCOMPROBANTE)), LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))), LTRIM(RTRIM(ISNULL(c.TELEFONO, ''))), c.FECHAENTREGA,
                   CONVERT(int, ISNULL((SELECT TOP (1) e.Estado FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = c.ID ORDER BY e.FechaHora DESC, e.IdEstado DESC), 0))
            FROM dbo.V_MV_CPTE c
            WHERE c.ID IN @Ids AND ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.FINALIZADA, 0) = 0;
            """, new { Ids = idsPedidos }, cancellationToken: ct));

        foreach (var p in pedidos)
        {
            var actual = (PedidoEstado)p.Estado;
            var nuevo = ProduccionVinculoCalculo.Estado(demanda[p.Id], porPedido[p.Id].Select(x => x.Vinculo), ordenes);
            var aplica = permitirRetroceso ? actual != PedidoEstado.Listo && nuevo != actual : nuevo > actual;
            if (!aplica) continue;
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.PROD_PEDIDO_ESTADO (IdCpte, IdComprobante, Estado, FechaHora, Usuario, Nota)
                VALUES (@IdCpte, @IdComprobante, @Estado, GETDATE(), @Usuario, @Nota);
                """, new { IdCpte = p.Id, p.IdComprobante, Estado = (byte)nuevo, Usuario = usuario, Nota = nota }, cancellationToken: ct));
            cambios.Add(new PedidoAvanzado(p.Id, p.IdComprobante, p.Cliente, p.Telefono, p.FechaEntrega, nuevo));
        }
        return cambios;
    }

    /// <summary>Órdenes y avance de cada pedido, para mostrar en el tablero.</summary>
    public static async Task<Dictionary<int, (List<int> Ordenes, int Avance)>> ResumenAsync(SqlConnection cn, int[] idsPedidos, CancellationToken ct)
    {
        if (idsPedidos.Length == 0 || !await DisponibleAsync(cn, ct)) return [];
        var vinculos = (await VinculosAsync(cn, null, idsPedidos, ct)).Where(x => x.Estado != OpEstado.Anulada).ToList();
        if (vinculos.Count == 0) return [];
        var ordenes = vinculos.Where(x => x.Vinculo.IdOp > 0).GroupBy(x => x.Vinculo.IdOp).ToDictionary(g => g.Key, g => g.First().Estado);
        var demanda = (await DemandaPorPedidoAsync(cn, vinculos.Select(x => x.Vinculo.IdCpte).Distinct().ToArray(), ct)).ToLookup(x => x.IdCpte);
        return vinculos.GroupBy(x => x.Vinculo.IdCpte).ToDictionary(g => g.Key, g => (
            g.Where(x => x.Vinculo.IdOp > 0 && x.Vinculo.Cantidad > 0).Select(x => x.Vinculo.IdOp).Distinct().Order().ToList(),
            ProduccionVinculoCalculo.Avance(demanda[g.Key], g.Select(x => x.Vinculo), ordenes)));
    }

    /// <summary>Para qué pedidos se produce una orden.</summary>
    public static async Task<List<OpDestino>> DestinosAsync(SqlConnection cn, int idOp, CancellationToken ct)
    {
        if (!await DisponibleAsync(cn, ct)) return [];
        return (await cn.QueryAsync<OpDestino>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(v.IdComprobante)) AS IdComprobante, LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente, c.FECHAENTREGA AS Entrega,
                   LTRIM(RTRIM(v.Articulo)) AS Articulo, v.Cantidad
            FROM dbo.PROD_OP_PEDIDO v LEFT JOIN dbo.V_MV_CPTE c ON c.ID = v.IdCpte
            WHERE v.IdOp = @Id AND v.Cantidad > 0
            ORDER BY ISNULL(c.FECHAENTREGA, c.FECHA), v.IdCpte, v.Articulo;
            """, new { Id = idOp }, cancellationToken: ct))).AsList();
    }

    private static async Task<List<(PedidoVinculo Vinculo, OpEstado Estado)>> VinculosAsync(SqlConnection cn, SqlTransaction? tx, int[] idsPedidos, CancellationToken ct)
        => (await cn.QueryAsync<(int IdOp, int IdCpte, string IdComprobante, string Articulo, decimal Cantidad, int Estado)>(new CommandDefinition("""
            SELECT v.IdOp, v.IdCpte, LTRIM(RTRIM(v.IdComprobante)), LTRIM(RTRIM(v.Articulo)), v.Cantidad,
                   CONVERT(int, CASE WHEN v.IdOp = 0 THEN 2 ELSE ISNULL(o.Estado, 3) END)
            FROM dbo.PROD_OP_PEDIDO v LEFT JOIN dbo.PROD_OP o ON o.IdOp = v.IdOp
            WHERE v.IdCpte IN @Ids;
            """, new { Ids = idsPedidos }, tx, cancellationToken: ct)))
            .Select(x => (new PedidoVinculo(x.IdOp, x.IdCpte, x.IdComprobante, x.Articulo, x.Cantidad), (OpEstado)x.Estado)).ToList();

    private static Task<List<PedidoDemanda>> DemandaPorPedidoAsync(SqlConnection cn, int[] ids, CancellationToken ct)
        => DemandaAsync(cn, ids, null, null, ct);

    /// <summary>
    /// Lo que piden las notas de pedido pendientes de artículos con marca de producción; un combo se abre en sus
    /// componentes. Por IDs, o por rango de fecha de entrega.
    /// </summary>
    private static async Task<List<PedidoDemanda>> DemandaAsync(SqlConnection cn, int[]? ids, DateTime? desde, DateTime? hasta, CancellationToken ct)
    {
        var combos = ProduccionSectorCalculo.Parse(await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(nvarchar(max), ValorAux), N''), VALOR))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = StockComprobanteReglas.ClaveCombosRubros.ToUpperInvariant() }, cancellationToken: ct)));
        var filas = await cn.QueryAsync<(int IdCpte, string IdComprobante, DateTime? Entrega, string Articulo, decimal Cantidad, int Estado)>(new CommandDefinition($"""
            WITH lin AS (
                SELECT c.ID AS IdCpte, LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante, c.FECHAENTREGA AS Entrega,
                       LTRIM(RTRIM(i.IDARTICULO)) AS Origen, ISNULL(i.CANTIDAD, 0) AS Cantidad
                FROM dbo.V_MV_CPTE c
                JOIN dbo.V_MV_CPTEINSUMOS i ON i.TC = c.TC AND i.IDCOMPROBANTE = c.IDCOMPROBANTE AND ISNULL(i.IDCOMPLEMENTO, 0) = 0
                WHERE c.TC = 'NP' AND ISNULL(c.IDCOMPLEMENTO, 0) = 0 AND ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.BLOQUEADA, 0) = 0
                  AND ISNULL(c.FINALIZADA, 0) = 0 AND ISNULL(c.CERRADA, 0) = 0
                  AND {(ids is null ? "c.FECHAENTREGA >= @Desde AND c.FECHAENTREGA < @Hasta" : "c.ID IN @Ids")}
            ), abierto AS (
                SELECT IdCpte, IdComprobante, Entrega, Origen AS Articulo, Cantidad FROM lin
                UNION ALL
                SELECT l.IdCpte, l.IdComprobante, l.Entrega, LTRIM(RTRIM(ins.IdArticuloInsumo)), l.Cantidad * ISNULL(ins.Cantidad, 0)
                FROM lin l
                JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = l.Origen
                JOIN dbo.V_MA_INSUMOS ins ON LTRIM(RTRIM(ins.IdArticulo)) = l.Origen
                WHERE LTRIM(RTRIM(ISNULL(a.IDRUBRO, ''))) IN @Combos
            )
            SELECT x.IdCpte, x.IdComprobante, x.Entrega, x.Articulo, CONVERT(decimal(18,4), SUM(x.Cantidad)),
                   CONVERT(int, ISNULL((SELECT TOP (1) e.Estado FROM dbo.PROD_PEDIDO_ESTADO e WHERE e.IdCpte = x.IdCpte ORDER BY e.FechaHora DESC, e.IdEstado DESC), 0))
            FROM abierto x
            JOIN dbo.V_MA_ARTICULOS p ON LTRIM(RTRIM(p.IDARTICULO)) = x.Articulo AND UPPER(LTRIM(RTRIM(ISNULL(p.PROCEDENCIA, '')))) = 'PRODUCCION'
            GROUP BY x.IdCpte, x.IdComprobante, x.Entrega, x.Articulo
            HAVING SUM(x.Cantidad) > 0;
            """, new { Ids = ids, Desde = desde, Hasta = hasta, Combos = combos.Count == 0 ? ["\u0001"] : combos.ToArray() }, commandTimeout: 90, cancellationToken: ct));
        return filas.Select(x => new PedidoDemanda(x.IdCpte, x.IdComprobante, x.Entrega, x.Articulo, x.Cantidad, x.Estado == (int)PedidoEstado.Listo)).ToList();
    }
}
