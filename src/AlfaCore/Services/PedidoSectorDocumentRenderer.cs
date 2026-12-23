using System.Globalization;
using System.Net;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Renderiza las tres salidas de Producción usando las plantillas del Diseñador de comprobantes.</summary>
public static class PedidoSectorDocumentRenderer
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-AR");

    public static string Documento(IEnumerable<string> tickets, DocumentTemplateDefinition template, string empresa)
    {
        var paper = template.Paper;
        var size = paper.Size == "Ticket80" ? "80mm auto" : paper.Size;
        var margin = $"{Mm(paper.MarginTopMm)} {Mm(paper.MarginRightMm)} {Mm(paper.MarginBottomMm)} {Mm(paper.MarginLeftMm)}";
        var sb = new StringBuilder("<!doctype html><html lang='es'><head><meta charset='utf-8'><style>")
            .Append(Estilos(template, size, margin))
            .Append("</style></head><body>");
        foreach (var ticket in tickets)
            sb.Append("<main class='t'>").Append(ticket).Append("</main>");
        return sb.Append("</body></html>").ToString();
    }

    /// <summary>Fragmento visible dentro del diseñador, sin depender del srcdoc del iframe.</summary>
    public static string VistaPrevia(string ticket, DocumentTemplateDefinition template)
    {
        var size = template.Paper.Size == "Ticket80" ? "80mm auto" : template.Paper.Size;
        var margin = $"{Mm(template.Paper.MarginTopMm)} {Mm(template.Paper.MarginRightMm)} {Mm(template.Paper.MarginBottomMm)} {Mm(template.Paper.MarginLeftMm)}";
        return "<style>" + Estilos(template, size, margin) + ".preview-surface{padding:12px;background:#e5e7eb;min-height:100%;}.preview-surface .t{width:min(100%,80mm);min-height:110mm;margin:0 auto;padding:3mm;background:#fff;color:#111;box-shadow:0 2px 10px rgba(0,0,0,.18);}</style>"
            + "<div class='preview-surface'><main class='t'>" + ticket + "</main></div>";
    }

    public static string Comanda(DocumentTemplateDefinition template, PedidoSectorPedido pedido, PedidoSectorParte parte, string empresa)
    {
        var sb = new StringBuilder();
        foreach (var block in VisibleBlocks(template))
        {
            switch (block.Type.Trim())
            {
                case TiposBloqueDocumento.Empresa:
                    sb.Append("<div class='c company'").Append(Style(block)).Append('>').Append(H(empresa)).Append("</div>");
                    break;
                case TiposBloqueDocumento.Comprobante:
                    sb.Append("<div class='c title'").Append(Style(block)).Append(">Comanda · ").Append(H(parte.Sector)).Append("</div>")
                        .Append("<div class='meta'").Append(Style(block)).Append("><div><div class='number'>").Append(H(pedido.IdComprobante)).Append("</div>")
                        .Append("<div class='muted'>Retiro ").Append(H(Entrega(pedido))).Append("</div>")
                        .Append(pedido.Turno.Length > 0 && pedido.Turno != PedidoSectorCalculo.TurnoSinHora ? "<div class='muted'>Turno " + H(pedido.Turno) + "</div>" : string.Empty)
                        .Append("</div><img class='qr' alt='QR' src='").Append(Qr(PedidoSectorCalculo.TextoQr(pedido.IdComprobante, parte.Sector))).Append("'></div>");
                    break;
                case TiposBloqueDocumento.Cliente:
                    sb.Append("<div").Append(Style(block)).Append("><span class='muted'>Cliente</span><br><strong>").Append(H(pedido.Cliente)).Append("</strong></div>");
                    break;
                case TiposBloqueDocumento.Items:
                    AppendComandaItems(sb, block, parte.Lineas);
                    break;
                case TiposBloqueDocumento.Propuesta:
                    if (pedido.Observaciones.Length > 0)
                        sb.Append("<div class='box'").Append(Style(block)).Append('>').Append(H(pedido.Observaciones)).Append("</div>");
                    break;
                case TiposBloqueDocumento.Firma:
                    sb.Append("<div class='box'").Append(Style(block)).Append(">AL TERMINAR: escaneá este QR o ingresá el N° de pedido para registrar bultos y ubicación.</div>");
                    break;
                case TiposBloqueDocumento.Pie:
                    sb.Append(Footer(block));
                    break;
            }
            if (block.Type.Equals(TiposBloqueDocumento.Comprobante, StringComparison.OrdinalIgnoreCase)) sb.Append("<div class='line'></div>");
        }
        return sb.ToString();
    }

    public static string PedidoInterno(DocumentTemplateDefinition template, PedidoInternoRuta ruta, string empresa)
    {
        var sb = new StringBuilder();
        foreach (var block in VisibleBlocks(template))
        {
            switch (block.Type.Trim())
            {
                case TiposBloqueDocumento.Empresa: sb.Append("<div class='c company'").Append(Style(block)).Append('>').Append(H(empresa)).Append("</div>"); break;
                case TiposBloqueDocumento.Comprobante:
                    sb.Append("<div class='c title'").Append(Style(block)).Append(">Pedido interno</div><div class='number c'").Append(Style(block)).Append('>')
                        .Append(H(ruta.Origen)).Append(" → ").Append(H(ruta.Destino)).Append("</div>");
                    break;
                case TiposBloqueDocumento.Items: AppendInternoItems(sb, block, ruta.Lineas); break;
                case TiposBloqueDocumento.Firma: sb.Append("<div class='box'").Append(Style(block)).Append(">Entrega: ______________ &nbsp; Recibe: ______________</div>"); break;
                case TiposBloqueDocumento.Pie: sb.Append(Footer(block)); break;
            }
        }
        return sb.ToString();
    }

    public static string ReunionBultos(DocumentTemplateDefinition template, PedidoSectorPedido pedido, string empresa)
    {
        var sb = new StringBuilder();
        foreach (var block in VisibleBlocks(template))
        {
            switch (block.Type.Trim())
            {
                case TiposBloqueDocumento.Empresa: sb.Append("<div class='c company'").Append(Style(block)).Append('>').Append(H(empresa)).Append("</div>"); break;
                case TiposBloqueDocumento.Comprobante:
                    sb.Append("<div class='c title'").Append(Style(block)).Append(">Reunión de bultos (F9)</div><div class='number c'").Append(Style(block)).Append('>')
                        .Append(H(pedido.IdComprobante)).Append("</div><div class='muted c'>Retiro ").Append(H(Entrega(pedido))).Append("</div>");
                    break;
                case TiposBloqueDocumento.Cliente:
                    sb.Append("<div").Append(Style(block)).Append("><strong>").Append(H(pedido.Cliente)).Append("</strong>")
                        .Append(pedido.Telefono.Length > 0 ? " · " + H(pedido.Telefono) : string.Empty).Append("</div>");
                    break;
                case TiposBloqueDocumento.Items: AppendReunionItems(sb, block, pedido.Partes); break;
                case TiposBloqueDocumento.Firma:
                    sb.Append("<div class='box'").Append(Style(block)).Append('>').Append(pedido.Bultos).Append(" bultos previstos · Reunidos ____ /")
                        .Append(pedido.Bultos).Append("<br>Operador __________</div>");
                    break;
                case TiposBloqueDocumento.Pie: sb.Append(Footer(block)); break;
            }
        }
        return sb.ToString();
    }

    private static void AppendComandaItems(StringBuilder sb, DocumentBlockDefinition block, IReadOnlyList<PedidoSectorLinea> lines)
    {
        var columns = block.Columns.Where(x => x.Visible).ToList();
        sb.Append("<table class='items'").Append(Style(block)).Append("><thead><tr>");
        foreach (var c in columns) sb.Append("<th class='").Append(c.Align.Equals("right", StringComparison.OrdinalIgnoreCase) ? "right" : string.Empty).Append("'").Append(CellStyle(c)).Append('>').Append(H(c.Title)).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var line in lines)
        {
            sb.Append("<tr>");
            foreach (var c in columns)
            {
                var value = c.Field.ToUpperInvariant() switch { "CANTIDAD" => Num(line.Cantidad) + " " + Unidad(line.Unidad), "UNIDAD" => Unidad(line.Unidad), "CODIGO" => line.Articulo, _ => line.Descripcion };
                sb.Append("<td class='").Append(c.Align.Equals("right", StringComparison.OrdinalIgnoreCase) ? "right" : string.Empty).Append("'").Append(CellStyle(c)).Append('>').Append(H(value)).Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
    }

    private static void AppendInternoItems(StringBuilder sb, DocumentBlockDefinition block, IReadOnlyList<PedidoInternoLinea> lines)
        => AppendComandaItems(sb, block, lines.Select(x => new PedidoSectorLinea { Articulo = x.Articulo, Descripcion = x.Descripcion, Cantidad = x.Cantidad, Unidad = x.Unidad }).ToList());

    private static void AppendReunionItems(StringBuilder sb, DocumentBlockDefinition block, IReadOnlyList<PedidoSectorParte> partes)
    {
        var lines = partes.Select(x => new PedidoSectorLinea { Descripcion = (x.Reunido ? "☑ " : "☐ ") + x.Sector + (x.Cierre is null ? " · Todavía no terminó" : $" · {x.Cierre.Bultos} bulto(s) · {x.Cierre.Ubicacion}"), Cantidad = 1, Unidad = "" }).ToList();
        AppendComandaItems(sb, block, lines);
    }

    private static IEnumerable<DocumentBlockDefinition> VisibleBlocks(DocumentTemplateDefinition template)
        => template.Blocks.Where(x => x.Visible);
    private static string Footer(DocumentBlockDefinition block) => "<div class='footer'" + Style(block) + ">Impreso " + DateTime.Now.ToString("dd/MM HH:mm", Cultura) + "</div>";
    private static string Style(DocumentBlockDefinition block)
    {
        var css = new StringBuilder();
        if (block.FontSizePt is { } size && size > 0) css.Append("font-size:").Append(size.ToString(CultureInfo.InvariantCulture)).Append("pt;");
        if (block.Bold) css.Append("font-weight:700;");
        if (!string.IsNullOrWhiteSpace(block.Align)) css.Append("text-align:").Append(block.Align).Append(';');
        return css.Length == 0 ? string.Empty : " style=\"" + css + "\"";
    }
    private static string CellStyle(DocumentItemColumnDefinition column)
    {
        var css = new StringBuilder();
        if (column.WidthPercent > 0) css.Append("width:").Append(column.WidthPercent.ToString(CultureInfo.InvariantCulture)).Append("%;");
        css.Append(column.Align.Equals("right", StringComparison.OrdinalIgnoreCase) ? "padding-right:2mm;" : "padding-left:2mm;");
        if (column.FontSizePt is { } size && size > 0) css.Append("font-size:").Append(size.ToString(CultureInfo.InvariantCulture)).Append("pt;");
        if (column.Bold) css.Append("font-weight:700;");
        return css.Length == 0 ? string.Empty : " style=\"" + css + "\"";
    }
    private static string Entrega(PedidoSectorPedido p) => p.FechaEntrega is not { } f ? "—" : f.TimeOfDay == TimeSpan.Zero ? f.ToString("dd/MM/yyyy", Cultura) : f.ToString("dd/MM/yyyy HH:mm", Cultura);
    private static string Num(decimal value) => value.ToString("#,##0.##", Cultura);
    private static string Unidad(string value) => value.Trim() is "" or "1" ? "un." : value.Trim().ToLowerInvariant();
    private static string Mm(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "mm";
    private static string Estilos(DocumentTemplateDefinition template, string size, string margin)
        => "@page{size:" + size + ";margin:" + margin + "}"
            + "*{box-sizing:border-box}body{margin:0;font-family:Arial,sans-serif;color:#111;font-size:10.5px}"
            + ".t{width:100%;page-break-after:always}.t:last-child{page-break-after:auto}.c{text-align:center}"
            + ".company{font-size:15px;font-weight:800;margin-bottom:2mm}.title{font-size:12px;font-weight:800;text-transform:uppercase}"
            + ".meta{display:flex;justify-content:space-between;align-items:flex-start;gap:3mm;margin:2mm 0}.number{font-size:20px;font-weight:800}"
            + ".muted{color:#555}.line{border-top:1px dashed #555;margin:3mm 0}.qr{width:24mm;height:24mm}"
            + ".card{border:1px solid #111;padding:2mm;margin:3mm 0}.items{width:100%;table-layout:fixed;border-collapse:collapse;margin:3mm 0}"
            + ".items th{border-bottom:1px solid #111;text-align:left;padding:1mm}.items td{padding:1.5mm 0;vertical-align:top;border-bottom:1px dotted #aaa}"
            + ".right{text-align:right}.box{border:1.5px solid #111;padding:2mm;margin:3mm 0;font-weight:700}.footer{text-align:center;color:#555;font-size:9px;margin-top:4mm}";
    private static string H(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    private static string Qr(string text)
    {
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.Q);
        var svg = new QRCoder.SvgQRCode(data).GetGraphic(6);
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }
}
