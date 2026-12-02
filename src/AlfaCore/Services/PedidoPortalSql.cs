using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

internal static class PedidoPortalSql
{
    // El alias p identifica la nota de pedido. En una escritura el llamador mantiene la transacción.
    internal const string TieneFactura = """
        EXISTS (
            SELECT 1
            FROM dbo.MV_APLICACION a
            JOIN dbo.V_MV_CPTE d ON LTRIM(RTRIM(d.CUENTA))=LTRIM(RTRIM(a.CUENTA))
                AND LTRIM(RTRIM(d.TC))=LTRIM(RTRIM(a.TC))
                AND d.SUCURSAL=a.SUCURSAL AND d.NUMERO=a.NUMERO AND d.LETRA=a.LETRA
                AND ISNULL(d.ANULADA,0)=0
            WHERE LTRIM(RTRIM(a.CUENTA))=LTRIM(RTRIM(p.CUENTA))
                AND LTRIM(RTRIM(a.TCO_ORIGEN))='NP'
                AND a.SUCURSAL_ORIGEN=p.SUCURSAL AND a.NUMERO_ORIGEN=p.NUMERO AND a.LETRA_ORIGEN=p.LETRA
                AND (LTRIM(RTRIM(d.TC)) IN ('FC','FP','TKFC','EFC','EEFC') OR (LTRIM(RTRIM(d.TC))='RM' AND EXISTS (
                    SELECT 1 FROM dbo.MV_APLICACION r
                    JOIN dbo.V_MV_CPTE f ON LTRIM(RTRIM(f.CUENTA))=LTRIM(RTRIM(r.CUENTA))
                        AND LTRIM(RTRIM(f.TC))=LTRIM(RTRIM(r.TC))
                        AND f.SUCURSAL=r.SUCURSAL AND f.NUMERO=r.NUMERO AND f.LETRA=r.LETRA
                        AND ISNULL(f.ANULADA,0)=0
                    WHERE LTRIM(RTRIM(r.CUENTA))=LTRIM(RTRIM(d.CUENTA)) AND LTRIM(RTRIM(r.TCO_ORIGEN))='RM'
                        AND r.SUCURSAL_ORIGEN=d.SUCURSAL AND r.NUMERO_ORIGEN=d.NUMERO AND r.LETRA_ORIGEN=d.LETRA
                        AND LTRIM(RTRIM(f.TC)) IN ('FC','FP','TKFC','EFC','EEFC')
                )))
        )
        """;

    private const string Editable = """
        p.ID=@IdPedido AND LTRIM(RTRIM(p.TC))='NP' AND LTRIM(RTRIM(p.SUCURSAL))='9999'
            AND UPPER(LTRIM(RTRIM(p.CUENTA)))=UPPER(@CodigoCliente) AND ISNULL(p.ANULADA,0)=0
            AND NOT
        """ + " " + TieneFactura;

    private const string PedidoNoEditable = "El pedido no está disponible para cambiarlo. Puede estar facturado o anulado.";

    internal static async Task VerificarEditableAsync(SqlConnection cn, SqlTransaction? tx, string codigoCliente, int idPedido, CancellationToken ct)
    {
        var editable = await cn.ExecuteScalarAsync<bool>(new CommandDefinition($"""
            SELECT CONVERT(bit,CASE WHEN EXISTS (SELECT 1 FROM dbo.V_MV_CPTE p WHERE {Editable}) THEN 1 ELSE 0 END);
            """, new { IdPedido = idPedido, CodigoCliente = codigoCliente.Trim() }, tx, cancellationToken: ct));

        if (!editable)
            throw new InvalidOperationException(PedidoNoEditable);
    }

    internal static async Task AnularEditableAsync(SqlConnection cn, SqlTransaction tx, string codigoCliente, int idPedido, CancellationToken ct)
    {
        var afectados = await cn.ExecuteAsync(new CommandDefinition($"""
            UPDATE p SET ANULADA=1
            FROM dbo.V_MV_CPTE p WITH (UPDLOCK,HOLDLOCK)
            WHERE {Editable};
            """, new { IdPedido = idPedido, CodigoCliente = codigoCliente.Trim() }, tx, cancellationToken: ct));

        if (afectados <= 0)
            throw new InvalidOperationException(PedidoNoEditable);
    }
}
