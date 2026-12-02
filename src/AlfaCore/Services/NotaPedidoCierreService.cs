using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class NotaPedidoCierreService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppEventService appEvents) : INotaPedidoCierreService
{
    public const string ClaveDias = "NP_DIAS_CIERRE";
    public const int DiasPorDefecto = 45;
    private const string ModuleName = "NotaPedidoCierre";

    /// <summary>Lee los días de cierre: vacío o inválido = 45; 0 = desactivado; nunca negativo.</summary>
    public static int ParseDias(string? valor)
        => int.TryParse(valor?.Trim(), out var dias) && dias >= 0 ? dias : DiasPorDefecto;

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public async Task<int> GetDiasCierreAsync(CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        return await LeerDiasAsync(cn, ct);
    }

    public async Task<IReadOnlyList<NotaPedidoVencidaDto>> PreviewAsync(CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        var dias = await LeerDiasAsync(cn, ct);
        return dias <= 0 ? [] : await BuscarVencidasAsync(cn, dias, null, ct);
    }

    public async Task<int> CerrarVencidasAsync(string usuario, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        var dias = await LeerDiasAsync(cn, ct);
        if (dias <= 0)
            return 0;

        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var vencidas = (await BuscarVencidasAsync(cn, dias, tx, ct)).Where(x => !x.TieneSena).ToList();
        if (vencidas.Count == 0)
            return 0;

        // Se vuelve a exigir "pendiente" en el UPDATE: si otra persona facturó o anuló en el medio, no se pisa.
        var cerradas = await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.V_MV_CPTE
               SET FINALIZADA = 1,
                   FECHAFINALIZACION = GETDATE()
             WHERE ID IN @Ids
               AND LTRIM(RTRIM(TC)) = 'NP'
               AND ISNULL(ANULADA, 0) = 0 AND ISNULL(BLOQUEADA, 0) = 0
               AND ISNULL(FINALIZADA, 0) = 0 AND ISNULL(CERRADA, 0) = 0;
            """, new { Ids = vencidas.Select(x => x.Id).ToArray() }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        await appEvents.LogAuditAsync(
            ModuleName, "CerrarVencidas", "V_MV_CPTE", "NP",
            $"Se cerraron {cerradas} notas de pedido con más de {dias} días.",
            new { Usuario = usuario, Dias = dias, Cerradas = vencidas.Select(x => x.IdComprobante).ToArray() },
            ct);
        return cerradas;
    }

    private static async Task<int> LeerDiasAsync(SqlConnection cn, CancellationToken ct)
        => ParseDias(await cn.QuerySingleOrDefaultAsync<string>(new CommandDefinition("""
            SELECT TOP (1) ISNULL(VALOR, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = ClaveDias }, cancellationToken: ct)));

    private static async Task<IReadOnlyList<NotaPedidoVencidaDto>> BuscarVencidasAsync(SqlConnection cn, int dias, SqlTransaction? tx, CancellationToken ct)
        => (await cn.QueryAsync<NotaPedidoVencidaDto>(new CommandDefinition("""
            SELECT c.ID AS Id,
                   LTRIM(RTRIM(c.IDCOMPROBANTE)) AS IdComprobante,
                   LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                   LTRIM(RTRIM(ISNULL(c.NOMBRE, ''))) AS Cliente,
                   c.FECHA AS Fecha,
                   c.FECHAENTREGA AS FechaEntrega,
                   CONVERT(decimal(18, 2), ISNULL(c.IMPORTE, 0)) AS Importe,
                   CONVERT(bit, CASE WHEN EXISTS (
                       SELECT 1 FROM dbo.V_MV_CPTE cb
                       WHERE LTRIM(RTRIM(cb.TC)) IN ('CB', 'CBCT', 'CBFP')
                         AND ISNULL(cb.ANULADA, 0) = 0
                         AND (LTRIM(RTRIM(ISNULL(cb.PRVENTA, ''))) = LTRIM(RTRIM(c.IDCOMPROBANTE))
                              OR LTRIM(RTRIM(CONVERT(nvarchar(max), ISNULL(cb.OBSERVACIONES, N'')))) = N'Cob.NP ' + LTRIM(RTRIM(c.IDCOMPROBANTE)))
                   ) THEN 1 ELSE 0 END) AS TieneSena
            FROM dbo.V_MV_CPTE c
            WHERE LTRIM(RTRIM(c.TC)) = 'NP'
              AND ISNULL(c.IDCOMPLEMENTO, 0) = 0
              AND ISNULL(c.ANULADA, 0) = 0 AND ISNULL(c.BLOQUEADA, 0) = 0
              AND ISNULL(c.FINALIZADA, 0) = 0 AND ISNULL(c.CERRADA, 0) = 0
              AND COALESCE(c.FECHAENTREGA, c.FECHA) < DATEADD(day, -@Dias, CONVERT(date, GETDATE()))
            ORDER BY COALESCE(c.FECHAENTREGA, c.FECHA), c.ID;
            """, new { Dias = dias }, tx, cancellationToken: ct))).AsList();
}
