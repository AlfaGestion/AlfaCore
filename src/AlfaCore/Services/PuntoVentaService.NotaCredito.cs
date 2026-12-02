using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class PuntoVentaService
{
    public Task<IReadOnlyList<PuntoVentaComprobanteOrigenDto>> BuscarComprobantesOrigenAsync(
        string tipoNotaCredito, string cuentaCliente, string texto, CancellationToken ct = default)
        => ExecuteLoggedAsync(ModuleName, "BuscarComprobantesOrigen", async token =>
        {
            var tipos = PuntoVentaNotaCredito.TiposOrigenPermitidos(tipoNotaCredito);
            if (tipos.Count == 0) return (IReadOnlyList<PuntoVentaComprobanteOrigenDto>)[];

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var filas = await cn.QueryAsync<PuntoVentaComprobanteOrigenDto>(new CommandDefinition("""
                SELECT TOP (30)
                       LTRIM(RTRIM(c.TC)) AS Tc,
                       c.IDCOMPROBANTE AS IdComprobante,
                       c.FECHA AS Fecha,
                       LTRIM(RTRIM(ISNULL(c.CUENTA, ''))) AS Cuenta,
                       ISNULL((SELECT TOP (1) LTRIM(RTRIM(m.DESCRIPCION)) FROM dbo.MA_CUENTAS m WHERE m.CODIGO = c.CUENTA), '') AS Cliente,
                       ISNULL(c.IMPORTE, 0) AS Importe
                FROM dbo.V_MV_CPTE c
                WHERE c.TC IN @Tipos
                  AND ISNULL(c.ANULADA, 0) = 0
                  AND (@Cuenta = '' OR LTRIM(RTRIM(c.CUENTA)) = @Cuenta)
                  AND (@Texto = '' OR c.IDCOMPROBANTE LIKE '%' + @Texto + '%')
                ORDER BY c.FECHA DESC, c.ID DESC;
                """,
                new
                {
                    Tipos = tipos.ToArray(),
                    Cuenta = (cuentaCliente ?? "").Trim(),
                    Texto = PuntoVentaNotaCredito.NormalizarBusqueda(texto)
                },
                commandTimeout: SaleCommandTimeoutSeconds, cancellationToken: token));
            return (IReadOnlyList<PuntoVentaComprobanteOrigenDto>)filas.ToList();
        }, "No se pudieron buscar los comprobantes origen.", ct);

    /// <summary>
    /// Una NC / NCFP no se graba sin el comprobante que corrige: tiene que venir informado, ser de un tipo permitido,
    /// existir y no estar anulado. Devuelve tipo e id tal como están en V_MV_CPTE.
    /// </summary>
    private static async Task<(string Tc, string Id)> ResolverComprobanteOrigenAsync(
        SqlConnection cn, string tcNotaCredito, PuntoVentaSaleRequestDto request, CancellationToken ct)
    {
        if (PuntoVentaNotaCredito.Validar(tcNotaCredito, request.TcOrigen, request.ComprobanteOrigen) is { } error)
            throw PuntoVentaNpValidacion.Rechazo(PuntoVentaNotaCredito.CampoOrigen, error);

        var tcOrigen = request.TcOrigen.Trim().ToUpperInvariant();
        var origen = await cn.QueryFirstOrDefaultAsync<(string Tc, string Id, bool Anulada)>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(TC)) AS Tc, IDCOMPROBANTE AS Id, CONVERT(bit, ISNULL(ANULADA, 0)) AS Anulada
            FROM dbo.V_MV_CPTE WHERE TC = @Tc AND IDCOMPROBANTE = @Id;
            """, new { Tc = tcOrigen, Id = request.ComprobanteOrigen.Trim() }, commandTimeout: SaleCommandTimeoutSeconds, cancellationToken: ct));

        if (origen.Id is null)
            throw PuntoVentaNpValidacion.Rechazo(PuntoVentaNotaCredito.CampoOrigen,
                $"No existe el comprobante origen {tcOrigen} {request.ComprobanteOrigen.Trim()}.");
        if (origen.Anulada)
            throw PuntoVentaNpValidacion.Rechazo(PuntoVentaNotaCredito.CampoOrigen,
                $"El comprobante origen {tcOrigen} {origen.Id} está anulado.");
        return (origen.Tc, origen.Id);
    }

    private static Task GrabarComprobanteOrigenAsync(SqlConnection cn, int idComprobante, string tcOrigen, string idOrigen, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.V_MV_CPTE SET TCORIGEN = @Tc, COMPROBANTEORIGEN = @Id WHERE ID = @IdComprobante;
            """, new { Tc = tcOrigen, Id = idOrigen, IdComprobante = idComprobante },
            commandTimeout: SaleCommandTimeoutSeconds, cancellationToken: ct));
}
