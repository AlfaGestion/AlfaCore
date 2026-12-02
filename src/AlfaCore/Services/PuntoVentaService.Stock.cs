using AlfaCore.Models;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class PuntoVentaService
{
    /// <summary>
    /// Registra el stock de la venta (V_MV_STOCK + PE de insumos) con <see cref="IStockComprobanteService"/>.
    /// La venta no se puede detener: si falla, queda en AUX_ERR para revisar y la operación sigue. Es idempotente,
    /// así que un reintento del comprobante no duplica el stock.
    /// </summary>
    private async Task RegistrarStockVentaAsync(SqlConnection cn, ComprobanteCreadoRow comprobante, string? tcOrigen, string? comprobanteOrigen, CancellationToken ct)
    {
        if (stockComprobante is null) return;
        try
        {
            var resultado = await stockComprobante.RegistrarAsync(cn, comprobante.Tc, comprobante.IdComprobanteTexto, PosUNegocio, ct, null, tcOrigen, comprobanteOrigen);
            if (resultado.Registrado)
                await appEvents.LogAuditAsync(
                    ModuleName, "RegistrarStock", "V_MV_STOCK", comprobante.IdComprobanteTexto,
                    $"Stock de {comprobante.Tc} {comprobante.IdComprobanteTexto}: {resultado.Filas} líneas"
                    + (resultado.FilasInsumos > 0 ? $" y {resultado.FilasInsumos} insumos en el PE {resultado.PeComprobante}." : "."),
                    new { comprobante.Tc, Comprobante = comprobante.IdComprobanteTexto, resultado.Filas, resultado.FilasInsumos, resultado.PeComprobante },
                    ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(
                ModuleName,
                "RegistrarStock",
                ex,
                "No se pudo registrar el stock de la venta; la venta quedó grabada.",
                new
                {
                    comprobante.Tc,
                    Comprobante = comprobante.IdComprobanteTexto,
                    Usuario = appUserSession.GetCurrentUserName(Environment.UserName)
                },
                AppEventSeverity.Warning,
                CancellationToken.None);
        }
    }
}
