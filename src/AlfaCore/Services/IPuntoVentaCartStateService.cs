using AlfaCore.Models;

namespace AlfaCore.Services;

public interface IPuntoVentaCartStateService
{
    List<PuntoVentaCartItemDto> CartItems { get; }
    List<PuntoVentaPaymentLineDto> PaymentLines { get; }
    string? SelectedCartItemId { get; set; }
    int? OrigenId { get; set; }
    string OrigenTc { get; set; }
    string OrigenComprobante { get; set; }
    void Clear();
    void ClearPayments();
}

public sealed class PuntoVentaCartStateService : IPuntoVentaCartStateService
{
    public List<PuntoVentaCartItemDto> CartItems { get; } = [];
    public List<PuntoVentaPaymentLineDto> PaymentLines { get; } = [];
    public string? SelectedCartItemId { get; set; }
    /// <summary>Pedido (NP) o remito (RM) que se está facturando. Viaja con el carrito: si se perdiera, la
    /// factura quedaría suelta y, con un remito, volvería a descontar stock.</summary>
    public int? OrigenId { get; set; }
    public string OrigenTc { get; set; } = "NP";
    public string OrigenComprobante { get; set; } = string.Empty;

    public void Clear()
    {
        CartItems.Clear();
        PaymentLines.Clear();
        SelectedCartItemId = null;
        OrigenId = null;
        OrigenTc = "NP";
        OrigenComprobante = string.Empty;
    }

    public void ClearPayments() => PaymentLines.Clear();
}
