using System.Globalization;
using System.Net;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Datos persistidos que necesita el recibo de anticipo (no dependen del estado de la pantalla).</summary>
public sealed record PuntoVentaAnticipoTicketDatos(
    string Empresa,
    string Pedido,
    string Cobranza,
    string Cliente,
    decimal TotalPedido,
    decimal AnticipoRecibo,
    decimal AnticipoTotalPedido,
    IReadOnlyList<(string Medio, decimal Importe)> Pagos,
    DateTime? FechaEntrega,
    string Usuario);

/// <summary>
/// Arma el HTML del recibo de anticipo (ticket de 80 mm o A4) a partir de datos ya grabados, de modo que
/// imprimir y reimprimir den el mismo resultado. Los bloques visibles dependen de la configuración del punto de venta.
/// </summary>
public static class PuntoVentaAnticipoTicketHtml
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-AR");

    public static string Build(PuntoVentaAnticipoTicketDatos d, PuntoVentaSettingsDto cfg)
    {
        var esA4 = string.Equals(cfg.FormatoReciboAnticipo, PuntoVentaReciboAnticipoFormatoKeys.A4, StringComparison.OrdinalIgnoreCase);
        var saldo = Math.Max(d.TotalPedido - d.AnticipoTotalPedido, 0m);
        var entrega = d.FechaEntrega?.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) ?? "-";
        var cliente = string.IsNullOrWhiteSpace(d.Cliente) ? "-" : H(d.Cliente);

        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang='es'><head><meta charset='utf-8'><style>");
        sb.AppendLine(esA4
            ? "@page{size:A4;margin:14mm}body{width:auto;font-size:12px}"
            : "@page{size:80mm auto;margin:0}body{width:80mm;font-size:10.5px}");
        sb.AppendLine("body{margin:0;padding:0;font-family:Arial,sans-serif;color:#111}.ticket{box-sizing:border-box;padding:4mm}.center{text-align:center}.brand{font-size:16px;font-weight:800}.title{margin:5mm 0 3mm;text-align:center;font-weight:800;font-size:14px}.line{border-top:1px dashed #555;margin:3mm 0}.row{display:flex;justify-content:space-between;gap:4mm;margin:2mm 0}.row span{color:#555}.row strong{text-align:right}.total{border-top:1px solid #111;margin-top:4mm;padding-top:3mm;font-size:13px;font-weight:800}.footer{text-align:center;border-top:1px dashed #555;margin-top:6mm;padding-top:3mm;color:#555;font-size:9px}");
        sb.AppendLine("</style></head><body><main class='ticket'>");

        if (cfg.ReciboAnticipoMuestraEmpresa && !string.IsNullOrWhiteSpace(d.Empresa))
            sb.AppendLine($"<div class='center'><div class='brand'>{H(d.Empresa)}</div><div>RECIBO DE ANTICIPO</div></div>");
        else
            sb.AppendLine("<div class='title'>RECIBO DE ANTICIPO</div>");
        sb.AppendLine("<div class='line'></div>");

        if (cfg.ReciboAnticipoMuestraPedido)
        {
            sb.AppendLine($"<div class='row'><span>Pedido</span><strong>{H(d.Pedido)}</strong></div>");
            sb.AppendLine($"<div class='row'><span>Cobranza</span><strong>{H(d.Cobranza)}</strong></div>");
        }
        if (cfg.ReciboAnticipoMuestraCliente)
            sb.AppendLine($"<div class='row'><span>Cliente</span><strong>{cliente}</strong></div>");
        if (cfg.ReciboAnticipoMuestraImportes)
        {
            sb.AppendLine($"<div class='row'><span>Total del pedido</span><strong>{H(Money(d.TotalPedido))}</strong></div>");
            sb.AppendLine($"<div class='row'><span>Anticipo recibido</span><strong>{H(Money(d.AnticipoRecibo))}</strong></div>");
            sb.AppendLine($"<div class='row total'><span>Saldo pendiente</span><strong>{H(Money(saldo))}</strong></div>");
        }
        if (cfg.ReciboAnticipoMuestraMediosPago)
            foreach (var (medio, importe) in d.Pagos)
                sb.AppendLine($"<div class='row'><span>{H(medio)}</span><strong>{H(Money(importe))}</strong></div>");
        if (cfg.ReciboAnticipoMuestraEntrega)
            sb.AppendLine($"<div class='row'><span>Entrega</span><strong>{H(entrega)}</strong></div>");
        if (cfg.ReciboAnticipoMuestraUsuario && !string.IsNullOrWhiteSpace(d.Usuario))
            sb.AppendLine($"<div class='row'><span>Usuario</span><strong>{H(d.Usuario)}</strong></div>");

        sb.AppendLine("<div class='footer'>No es un comprobante fiscal<br>Gracias por su compra</div></main></body></html>");
        return sb.ToString();
    }

    private static string Money(decimal value) => value.ToString("$ #,##0.00", Cultura);

    private static string H(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
}
