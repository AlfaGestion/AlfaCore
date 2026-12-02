namespace AlfaCore.Services;

/// <summary>Una nota de pedido pendiente que ya superó los días de cierre configurados.</summary>
public sealed record NotaPedidoVencidaDto(
    int Id,
    string IdComprobante,
    string Cuenta,
    string Cliente,
    DateTime Fecha,
    DateTime? FechaEntrega,
    decimal Importe,
    bool TieneSena);

/// <summary>
/// Cierre de notas de pedido viejas. Una NP pendiente se cierra (FINALIZADA = 1, la misma marca que usa la
/// facturación) cuando pasaron más de N días desde su entrega (o desde su emisión si no tiene entrega).
/// Las NP con seña cobrada no se cierran solas: necesitan una decisión de una persona.
/// </summary>
public interface INotaPedidoCierreService
{
    /// <summary>Días de espera (TA_CONFIGURACION: NP_DIAS_CIERRE; 45 por defecto; 0 = no cerrar nunca).</summary>
    Task<int> GetDiasCierreAsync(CancellationToken ct = default);

    /// <summary>NP pendientes que ya vencieron, sin tocar nada (vista previa).</summary>
    Task<IReadOnlyList<NotaPedidoVencidaDto>> PreviewAsync(CancellationToken ct = default);

    /// <summary>Cierra las vencidas sin seña. Devuelve cuántas cerró.</summary>
    Task<int> CerrarVencidasAsync(string usuario, CancellationToken ct = default);
}
