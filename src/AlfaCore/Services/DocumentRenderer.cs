using System.Globalization;
using System.Net;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services;

public sealed class DocumentRenderer : IDocumentRenderer
{
    private static readonly CultureInfo CulturaAr = CultureInfo.GetCultureInfo("es-AR");

    public string RenderCotizacion(DocumentTemplateDefinition template, CotizacionDocumentData data, string? cssCustom = null, string? themeKey = null, string? tituloDocumento = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(data);
        var paper = template.Paper;
        var theme = DocumentThemePresets.Resolve(themeKey);
        var tipoTitulo = string.IsNullOrWhiteSpace(tituloDocumento) ? "COTIZACIÓN" : tituloDocumento.Trim().ToUpperInvariant();
        var sb = new StringBuilder();
        var hasFooter = template.Blocks.Any(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Pie, StringComparison.OrdinalIgnoreCase));
        // Márgenes reales de página, no padding: el padding de un contenedor que se fragmenta en
        // varias hojas impresas SOLO se aplica en el primer/último fragmento (no antes de cada
        // salto de página intermedio) -- por eso la versión anterior de este fix dejaba el texto
        // pegado al borde justo en los saltos de página del medio del documento. El margen real de
        // @page sí se repite en cada hoja. Se usan dos páginas CSS con nombre: "cover" (margen 0,
        // para que la portada ocupe la hoja completa) y "content" (el margen de papel configurado,
        // más espacio extra abajo si hay pie de página) -- nunca una @page sin nombre, para no
        // depender de cómo Chromium propaga el nombre de página entre hermanos sin "page" propio.
        AppendDocumentHead(sb, (string.IsNullOrWhiteSpace(tituloDocumento) ? "Cotización" : tituloDocumento.Trim()) + " " + data.Comprobante.Numero, paper, theme, hasFooter, cssCustom, string.Empty, template.MostrarRenglonesDetalle);

        var hasCompanyBlock = template.Blocks.Any(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Empresa, StringComparison.OrdinalIgnoreCase));
        var logoBlock = template.Blocks.FirstOrDefault(x => x.Type.Equals(TiposBloqueDocumento.Logo, StringComparison.OrdinalIgnoreCase));
        var combinedLogo = logoBlock is { Visible: true, CombineWithCompany: true } ? logoBlock : null;

        var coverBlock = template.Blocks.FirstOrDefault(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Portada, StringComparison.OrdinalIgnoreCase));
        if (coverBlock is not null)
            AppendBlock(sb, coverBlock, data, hasCompanyBlock, combinedLogo, theme, tipoTitulo, template);

        sb.Append("<div class=\"doc-content\">");
        var closing = false;
        var anticipoAgregado = data.AnticipoPedido is null;
        foreach (var block in template.Blocks.Where(x => x.Visible && !x.Type.Equals(TiposBloqueDocumento.Portada, StringComparison.OrdinalIgnoreCase)))
        {
            if (template.TotalesAlPiePagina && !closing && block.Type.Equals(TiposBloqueDocumento.Totales, StringComparison.OrdinalIgnoreCase))
            { sb.Append("<div class=\"document-closing\">"); closing = true; }
            AppendBlock(sb, block, data, hasCompanyBlock, combinedLogo, theme, tipoTitulo, template);
            if (!anticipoAgregado && block.Type.Equals(TiposBloqueDocumento.Totales, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(NotaPedidoAnticipo.Html(data.AnticipoPedido!));
                anticipoAgregado = true;
            }
        }
        if (!anticipoAgregado) sb.Append(NotaPedidoAnticipo.Html(data.AnticipoPedido!));
        if (closing) sb.Append("</div>");
        sb.Append("</div>");

        sb.Append("</main></body></html>");
        return paper.Size == "Ticket80" ? DocumentTicketLayout.Apply(sb.ToString(), template, data.Empresa.Nombre)
            : closing ? DocumentPagination.Apply(sb.ToString(), paper, hasFooter) : sb.ToString();
    }

    public string RenderFactura(DocumentTemplateDefinition template, FacturaDocumentData data, string? cssCustom = null, string? themeKey = null, string? tituloDocumento = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(data);
        var paper = template.Paper;
        var theme = DocumentThemePresets.Resolve(themeKey);
        var sb = new StringBuilder();
        var hasFooter = template.Blocks.Any(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Pie, StringComparison.OrdinalIgnoreCase));
        var nombre = string.IsNullOrWhiteSpace(tituloDocumento) ? data.Comprobante.Denominacion : tituloDocumento.Trim();
        var titulo = $"{data.Comprobante.Denominacion} {data.Comprobante.Letra} {data.Comprobante.PuntoVenta}-{data.Comprobante.Numero}";
        AppendDocumentHead(sb, titulo, paper, theme, hasFooter, cssCustom, FacturaExtraCss(theme), template.MostrarRenglonesDetalle);

        var hasCompanyBlock = template.Blocks.Any(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Empresa, StringComparison.OrdinalIgnoreCase));
        var logoBlock = template.Blocks.FirstOrDefault(x => x.Type.Equals(TiposBloqueDocumento.Logo, StringComparison.OrdinalIgnoreCase));
        var combinedLogo = logoBlock is { Visible: true, CombineWithCompany: true } ? logoBlock : null;
        var recuadroBlock = template.Blocks.FirstOrDefault(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.RecuadroTipo, StringComparison.OrdinalIgnoreCase));
        var comprobanteBlock = template.Blocks.FirstOrDefault(x => x.Visible && x.Type.Equals(TiposBloqueDocumento.Comprobante, StringComparison.OrdinalIgnoreCase));

        if (data.Cae is { Resultado.Length: > 0 } cae && !string.Equals(cae.Resultado, "A", StringComparison.OrdinalIgnoreCase))
            sb.Append("<div class=\"afip-warning\">Comprobante con observaciones de AFIP")
              .Append(string.IsNullOrWhiteSpace(cae.Motivo) ? string.Empty : ": " + E(cae.Motivo))
              .Append("</div>");

        sb.Append("<div class=\"doc-content\">");
        if (data.Cae is { Cae.Length: > 0 } && data.QrBytes is not { Length: > 0 })
            sb.Append("<div class=\"afip-warning\">QR fiscal no disponible. Revisá el comprobante en el sistema de facturación electrónica antes de entregarlo.</div>");
        var closing = false;
        var transparenciaFiscalAgregada = false;
        var datosTicketAgregados = false;
        var anticipoAgregado = data.AnticipoPedido is null;
        var esFacturaB = string.Equals(
            TiposDocumentoCore.NormalizarFiscal(data.Comprobante.TipoDocumento),
            TiposDocumentoCore.FacturaB,
            StringComparison.OrdinalIgnoreCase);
        var esFactura = TiposDocumentoCore.EsFactura(data.Comprobante.TipoDocumento);
        foreach (var block in template.Blocks.Where(x => x.Visible))
        {
            if (template.TotalesAlPiePagina && !closing && block.Type.Equals(TiposBloqueDocumento.Totales, StringComparison.OrdinalIgnoreCase))
            { sb.Append("<div class=\"document-closing\">"); closing = true; }
            AppendBlockFactura(sb, block, data, hasCompanyBlock, combinedLogo, recuadroBlock, comprobanteBlock, nombre, template);
            if (!anticipoAgregado && block.Type.Equals(TiposBloqueDocumento.Totales, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(NotaPedidoAnticipo.Html(data.AnticipoPedido!));
                anticipoAgregado = true;
            }
            if (esFacturaB && block.Type.Equals(TiposBloqueDocumento.Totales, StringComparison.OrdinalIgnoreCase))
            {
                AppendTransparenciaFiscal(sb, data.Totales, template.FormatoImportes);
                transparenciaFiscalAgregada = true;
            }
            if (esFactura && block.Type.Equals(TiposBloqueDocumento.Items, StringComparison.OrdinalIgnoreCase))
            {
                AppendDatosTicket(sb, template.DatosTicket, data.DatosTicket, data.Totales.Moneda, template.FormatoImportes);
                datosTicketAgregados = true;
            }
        }
        if (esFacturaB && !transparenciaFiscalAgregada)
            AppendTransparenciaFiscal(sb, data.Totales, template.FormatoImportes);
        if (esFactura && !datosTicketAgregados)
            AppendDatosTicket(sb, template.DatosTicket, data.DatosTicket, data.Totales.Moneda, template.FormatoImportes);
        if (!anticipoAgregado) sb.Append(NotaPedidoAnticipo.Html(data.AnticipoPedido!));
        if (closing) sb.Append("</div>");
        if (esFactura && template.DatosTicket.MostrarLeyendaFinal)
            AppendLeyendaFinal(sb, template.DatosTicket.LeyendaFinal);
        sb.Append("</div>");

        sb.Append("</main></body></html>");
        return paper.Size == "Ticket80" ? DocumentTicketLayout.Apply(sb.ToString(), template, data.Empresa.Nombre)
            : closing ? DocumentPagination.Apply(sb.ToString(), paper, hasFooter) : sb.ToString();
    }

    /// <summary>CSS base compartida entre Cotización y Factura (@page, header, card, items, totals).
    /// Cada Render* agrega su propio título y CSS extra (extraCss) antes de cssCustom.</summary>
    private static void AppendDocumentHead(StringBuilder sb, string titulo, DocumentPaperDefinition paper, DocumentThemePreset theme, bool hasFooter, string? cssCustom, string extraCss, bool mostrarRenglonesDetalle)
    {
        var (coverWidthMm, coverHeightMm) = PageDimensionsMm(paper);
        var bottomContentMm = hasFooter ? Math.Max(paper.MarginBottomMm, 14m) : paper.MarginBottomMm;
        sb.Append("<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><title>")
            .Append(E(titulo)).Append("</title><style>")
            .Append("@page cover{size:").Append(paper.Size).Append(' ').Append(paper.Orientation.ToLowerInvariant()).Append(";margin:0}")
            .Append("@page content{size:").Append(paper.Size).Append(' ').Append(paper.Orientation.ToLowerInvariant()).Append(";margin:")
            .Append(Mm(paper.MarginTopMm)).Append(' ').Append(Mm(paper.MarginRightMm)).Append(' ').Append(Mm(bottomContentMm)).Append(' ').Append(Mm(paper.MarginLeftMm)).Append('}')
            .Append('*').Append("{box-sizing:border-box}html,body{margin:0;padding:0}body{font-family:Arial,sans-serif;color:").Append(theme.ColorTexto).Append(";font-size:10pt}.doc{width:100%}")
            .Append(".doc-content{page:content}")
            .Append(".header{border-bottom:2px solid ").Append(theme.ColorSecundario).Append(";padding-bottom:5mm;margin-bottom:5mm;display:flex;gap:8mm;align-items:flex-start}")
            .Append(".header--split{border:1px solid #d5dde5;border-bottom:2px solid ").Append(theme.ColorSecundario).Append(";border-radius:2mm;padding:5mm 6mm}")
            .Append(".cover-page{page:cover;break-after:page;width:").Append(Mm(coverWidthMm)).Append(";height:").Append(Mm(coverHeightMm)).Append(";overflow:hidden}.cover-page img{width:100%;height:100%;object-fit:cover;display:block}")
            .Append(".logo{max-height:35mm;object-fit:contain;max-width:100%}.company{flex:1;min-width:0}.company h1{font-size:18pt;margin:0 0 2mm;overflow-wrap:anywhere}.doc-meta{text-align:right;min-width:45mm;overflow-wrap:anywhere}")
            .Append(".header--split .doc-meta{text-align:right}.header--split .logo-side{display:flex;align-items:center}")
            .Append(".card{border:1px solid #d5dde5;background:").Append(theme.ColorFondoSuave).Append(";padding:4mm;margin:0 0 5mm}")
            .Append(".items{width:100%;border-collapse:collapse;margin:4mm 0}.items th{background:").Append(theme.ColorPrimario).Append(";color:white;padding:2.5mm;text-align:left}")
            .Append(".items td{padding:2.3mm;vertical-align:top}.doc-lines .items td{border-bottom:1px solid #dce3e9}.right{text-align:right}.totals{margin-left:auto;width:65mm;margin-top:5mm}")
            .Append(".totals td{padding:1.4mm 0}.total-final{font-size:14pt;font-weight:700;border-top:2px solid ").Append(theme.ColorPrimario).Append("}")
            .Append(".transparencia-fiscal{margin-top:5mm;padding:2mm 0 3mm;border-bottom:1px dashed #444;break-inside:avoid;font-size:9pt}.transparencia-fiscal__title{font-weight:700;margin-bottom:1.5mm}.transparencia-fiscal__row{display:flex;gap:4mm}.transparencia-fiscal__row span:last-child{margin-left:auto;text-align:right;white-space:nowrap}")
            .Append(".ticket-extras{margin-top:4mm;padding:2mm 0;border-top:1px dashed #444;border-bottom:1px dashed #444;break-inside:avoid;font-size:9pt}.ticket-extras__row{display:flex;gap:4mm;margin:1mm 0}.ticket-extras__row span:last-child{margin-left:auto;text-align:right;white-space:nowrap}.ticket-legend{margin:5mm 0 0;text-align:center;font-weight:700;letter-spacing:.08em;break-inside:avoid}")
            .Append(".muted{color:#596579;font-size:9pt}.proposal{margin-top:6mm}.proposal img{max-width:100%}.section-title{font-size:11pt;font-weight:700;margin:5mm 0 2mm;color:").Append(theme.ColorPrimario).Append("}")
            // La imagen va en un <div> propio, NUNCA <img style="display:block"> directamente: es
            // un bug real de Chromium confirmado con pruebas aisladas -- un <img> con display:block
            // dentro de un contenedor con página CSS con nombre (page:content, ver .doc-content
            // arriba) que tiene al menos un hermano ANTERIOR se manda entero a la hoja siguiente en
            // blanco, sin importar cuánto espacio sobre en la hoja actual (reproducido con 0mm, 10mm,
            // 100mm y 200mm de contenido previo: siempre salta). Envolviendo la imagen en un div de
            // bloque y dejando el <img> en su display inline por defecto, el bug no se dispara.
            .Append(".signature{margin-top:10mm;break-inside:avoid}.signature-image{margin:3mm 0}.signature-image img{height:20mm;width:55mm;object-fit:contain;object-position:left center}")
            .Append("@media screen and (max-width:640px){body{font-size:8pt;overflow-x:hidden}.header,.header--split{gap:3mm;flex-wrap:wrap;padding:3mm}.header .logo{max-height:24mm}.company{flex:1 1 45%}.company h1{font-size:12pt}.doc-meta{flex:1 1 45%;min-width:0;text-align:right;font-size:8pt}.card{padding:2.5mm;margin-bottom:3mm}.items{font-size:7pt;table-layout:fixed}.items th,.items td{padding:1.5mm;overflow-wrap:anywhere;word-break:break-word}.totals{width:100%;font-size:8pt}.proposal{overflow-wrap:anywhere}.proposal img{height:auto!important;max-width:100%!important}}")
            .Append(extraCss)
            .Append(SafeCss(cssCustom)).Append("</style></head><body><main class=\"doc ")
            .Append(mostrarRenglonesDetalle ? "doc-lines" : "doc-no-lines")
            .Append("\">");
    }

    private static string FacturaExtraCss(DocumentThemePreset theme)
        => ".afip-warning{background:#fef3c7;color:#92400e;border:1px solid #f59e0b;border-radius:2mm;padding:2.5mm 4mm;margin-bottom:4mm;font-size:9pt;font-weight:700}"
         + ".afip-box{border:1.5pt solid #172033;text-align:center;width:22mm;margin:0 4mm}"
         + ".afip-box .letra{font-size:22pt;font-weight:700;line-height:1.1;padding:1mm 0}"
         + ".afip-box .codigo{border-top:1pt solid #172033;font-size:8pt;padding:0.8mm 0}"
         + ".header--afip{align-items:flex-start}"
         + ".fiscal-emisor--empresa{display:none}.fiscal-emisor--meta{margin-top:2mm}"
         + ".cae-box{border:1px solid #d5dde5;background:" + theme.ColorFondoSuave + ";padding:3mm 4mm;margin-top:4mm;font-size:9pt}"
         + ".cae-barcode{margin-top:2mm;text-align:center;letter-spacing:.08em;font-family:monospace;font-size:8pt;overflow-wrap:anywhere}.cae-status{margin-top:2mm;text-align:center;font-weight:700}"
         + ".qr-box{margin-top:3mm;break-inside:avoid}.qr-box img{object-fit:contain}"
         + ".totals td.iva-label{color:#596579}"
         + ".forma-pago{break-inside:avoid;font-size:9pt;margin-top:4mm}.forma-pago__titulo{font-weight:700;margin-bottom:1.5mm}.forma-pago__texto{line-height:1.35;overflow-wrap:anywhere}";

    private static void AppendBlock(StringBuilder sb, DocumentBlockDefinition block, CotizacionDocumentData data, bool hasCompanyBlock, DocumentBlockDefinition? combinedLogo, DocumentThemePreset theme, string tipoTitulo, DocumentTemplateDefinition template)
    {
        var fields = block.VisibleFields;
        var style = FontStyle(block.FontSizePt, block.Bold, block.FontFamily);
        switch (block.Type.ToUpperInvariant())
        {
            case "PORTADA":
                // Requiere las dos cosas: que la plantilla tenga portada configurada Y que ESTA
                // versión puntual la quiera incluir (COT_VERSION.IncluyePortada).
                if (data.IncluyePortada && data.PortadaBytes is { Length: > 0 })
                    sb.Append("<div class=\"cover-page\"><img src=\"data:image/png;base64,").Append(Convert.ToBase64String(data.PortadaBytes)).Append("\" alt=\"Portada\"></div>");
                break;
            case "LOGO":
                // Si está combinado con Empresa, esta misma imagen se dibuja adentro de esa
                // cabecera -- evita duplicar el logo en dos lugares del documento.
                if (block.CombineWithCompany) break;
                if (data.Empresa.Logo is { Length: > 0 })
                    sb.Append("<div style=\"text-align:").Append(Align(block.Align)).Append(";margin-bottom:4mm\"><img class=\"logo\" style=\"max-width:").Append(block.Width is > 0 ? block.Width.Value.ToString("0", CultureInfo.InvariantCulture) : "120").Append("px\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(data.Empresa.Logo)).Append("\" alt=\"Logo\"></div>");
                break;
            case "EMPRESA":
                var logoOnRight = combinedLogo is not null && Align(combinedLogo.Align) == "right";
                sb.Append("<section class=\"header").Append(combinedLogo is not null ? " header--split" : string.Empty).Append('"').Append(style).Append('>');
                if (combinedLogo is not null && !logoOnRight) AppendLogoSide(sb, combinedLogo, data.Empresa.Logo);
                sb.Append("<div class=\"company\">");
                if (Shows(fields, "Nombre")) sb.Append("<h1>").Append(E(data.Empresa.Nombre)).Append("</h1>");
                var empresaValues = new List<string>();
                if (Shows(fields, "Cuit")) AddIf(empresaValues, data.Empresa.Cuit);
                if (Shows(fields, "Domicilio")) AddIf(empresaValues, data.Empresa.Domicilio);
                if (Shows(fields, "Telefono")) AddIf(empresaValues, data.Empresa.Telefono);
                if (Shows(fields, "Email")) AddIf(empresaValues, data.Empresa.Email);
                AppendMuted(sb, empresaValues);
                sb.Append("</div>");
                AppendDocumentMeta(sb, data.Comprobante, hasCompanyBlock ? fields : null, block, tipoTitulo);
                if (combinedLogo is not null && logoOnRight) AppendLogoSide(sb, combinedLogo, data.Empresa.Logo);
                sb.Append("</section>");
                break;
            case "COMPROBANTE":
                // Ya forma parte del encabezado para evitar duplicar información en el formato estándar.
                if (!hasCompanyBlock) AppendDocumentMeta(sb, data.Comprobante, fields, block, tipoTitulo);
                break;
            case "CLIENTE":
                sb.Append("<section class=\"card\"").Append(style).Append("><strong>Cliente</strong><br>");
                if (Shows(fields, "RazonSocial")) sb.Append("<b>").Append(E(data.Cliente.RazonSocial)).Append("</b>");
                if (Shows(fields, "Codigo") && !string.IsNullOrWhiteSpace(data.Cliente.Codigo)) sb.Append(" <span class=\"muted\">(").Append(E(data.Cliente.Codigo)).Append(")</span>");
                var clienteValues = new List<string>();
                if (Shows(fields, "Cuit")) AddIf(clienteValues, data.Cliente.Cuit);
                if (Shows(fields, "Domicilio")) AddIf(clienteValues, data.Cliente.Domicilio);
                if (Shows(fields, "Email")) AddIf(clienteValues, data.Cliente.Email);
                AppendMuted(sb, clienteValues);
                if (Shows(fields, "Telefono") && !string.IsNullOrWhiteSpace(data.Cliente.Telefono))
                    sb.Append("<div class=\"muted\"><span").Append(FieldFontSize(block, "Telefono")).Append(">Teléfono: ")
                        .Append(E(data.Cliente.Telefono)).Append("</span></div>");
                if (Shows(fields, "FechaEntrega"))
                {
                    var entrega = data.Comprobante.FechaEntrega is { } fecha
                        ? fecha.ToString("dd/MM/yyyy HH:mm", CulturaAr)
                        : "Sin informar";
                    sb.Append("<div class=\"muted\"><span").Append(FieldFontSize(block, "FechaEntrega")).Append(">Fecha entrega: ")
                        .Append(E(entrega)).Append("</span></div>");
                }
                sb.Append("</section>");
                break;
            case "ITEMS": AppendItems(sb, block, data.Items, template.FormatoCantidades, template.FormatoImportes); break;
            case "TOTALES": AppendTotals(sb, data.Totales, data.Comprobante.Moneda, fields, style, template.FormatoImportes); break;
            case "PROPUESTA":
                if (!string.IsNullOrWhiteSpace(data.PropuestaHtml))
                    sb.Append("<section class=\"proposal\"").Append(style).Append('>').Append(SafeInnerHtml(data.PropuestaHtml)).Append("</section>");
                break;
            case "FIRMA":
                sb.Append("<section class=\"signature\">Atentamente,");
                if (data.FirmaBytes is { Length: > 0 })
                    sb.Append("<div class=\"signature-image\"><img src=\"data:image/png;base64,").Append(Convert.ToBase64String(data.FirmaBytes)).Append("\" alt=\"Firma\"></div>");
                if (!string.IsNullOrWhiteSpace(data.FirmanteNombre))
                    sb.Append("<strong>").Append(E(data.FirmanteNombre)).Append("</strong>");
                sb.Append("</section>");
                break;
        }
    }

    private static void AppendLogoSide(StringBuilder sb, DocumentBlockDefinition logoBlock, byte[]? logo)
    {
        if (logo is not { Length: > 0 }) return;
        sb.Append("<div class=\"logo-side\"><img class=\"logo\" style=\"max-width:").Append(logoBlock.Width is > 0 ? logoBlock.Width.Value.ToString("0", CultureInfo.InvariantCulture) : "120").Append("px\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(logo)).Append("\" alt=\"Logo\"></div>");
    }

    private static void AppendDocumentMeta(StringBuilder sb, ComprobanteDocumentData document, List<string>? fields, DocumentBlockDefinition block, string tipoTitulo)
    {
        sb.Append("<div class=\"doc-meta\">");
        if (Shows(fields, "Numero")) sb.Append("<b>").Append(E(tipoTitulo)).Append(' ').Append(E(document.Numero)).Append("</b><br>");
        if (Shows(fields, "Fecha")) sb.Append("<span class=\"muted\">Fecha: ").Append(document.Fecha.ToString("dd/MM/yyyy", CulturaAr)).Append("</span>");
        if (Shows(fields, "Vencimiento") && document.FechaVencimiento is { } due) sb.Append("<br><span class=\"muted\">Vence: ").Append(due.ToString("dd/MM/yyyy", CulturaAr)).Append("</span>");
        if (Shows(fields, "Moneda") && !string.IsNullOrWhiteSpace(document.Moneda)) sb.Append("<br><span class=\"muted\">Moneda: ").Append(E(document.Moneda)).Append("</span>");
        sb.Append("</div>");
    }

    private static string FieldFontSize(DocumentBlockDefinition? block, string field)
    {
        if (block?.FieldStyles is null || !block.FieldStyles.TryGetValue(field, out var style)) return string.Empty;
        return style.FontSizePt is { } size ? FontStyle(size) : string.Empty;
    }

    private static void AppendMuted(StringBuilder sb, List<string> values)
    {
        if (values.Count > 0) sb.Append("<div class=\"muted\">").Append(string.Join("<br>", values.Select(E))).Append("</div>");
    }

    private static void AddIf(List<string> values, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) values.Add(value);
    }

    private static void AppendItems(StringBuilder sb, DocumentBlockDefinition block, IReadOnlyList<CotizacionDocumentItemData> items, DocumentNumericFormatDefinition quantityFormat, DocumentNumericFormatDefinition amountFormat)
    {
        var columns = block.Columns.Where(x => x.Visible).ToList();
        if (columns.Count == 0) return;
        sb.Append("<table class=\"items\"").Append(FontStyle(block.FontSizePt, block.Bold)).Append("><colgroup>");
        foreach (var column in columns) sb.Append("<col style=\"width:").Append(column.WidthPercent.ToString("0.##", CultureInfo.InvariantCulture)).Append("%\">");
        sb.Append("</colgroup><thead><tr>");
        foreach (var column in columns) sb.Append("<th data-field=\"").Append(E(column.Field)).Append("\" class=\"").Append(AlignClass(column.Align)).Append("\">").Append(E(column.Title)).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var item in items)
        {
            sb.Append("<tr>");
            foreach (var column in columns) sb.Append("<td data-label=\"").Append(E(column.Title)).Append("\" data-field=\"").Append(E(column.Field)).Append("\" class=\"").Append(AlignClass(column.Align)).Append('"').Append(FontStyle(column.FontSizePt, column.Bold)).Append('>').Append(ItemValue(item, column.Field, quantityFormat, amountFormat)).Append("</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
    }

    private static void AppendTotals(StringBuilder sb, TotalesDocumentData totals, string currency, List<string>? fields, string style, DocumentNumericFormatDefinition amountFormat)
    {
        sb.Append("<table class=\"totals\"").Append(style).Append("><tbody>");
        if (Shows(fields, "Neto")) sb.Append("<tr><td>Neto</td><td class=\"right\">").Append(Money(totals.Neto, currency, amountFormat)).Append("</td></tr>");
        if (ShowsAny(fields, "Descuento", "Descuento1", "Descuento2", "Descuento3", "Descuento4") && totals.Descuento != 0) sb.Append("<tr><td>Descuento</td><td class=\"right\">-").Append(Money(totals.Descuento, currency, amountFormat)).Append("</td></tr>");
        if (Shows(fields, "Impuestos") && totals.Impuestos != 0) sb.Append("<tr><td>Impuestos</td><td class=\"right\">").Append(Money(totals.Impuestos, currency, amountFormat)).Append("</td></tr>");
        if (Shows(fields, "Total")) sb.Append("<tr class=\"total-final\"><td>Total</td><td class=\"right\">").Append(Money(totals.Total, currency, amountFormat)).Append("</td></tr>");
        sb.Append("</tbody></table>");
    }

    private static string ItemValue(CotizacionDocumentItemData item, string field, DocumentNumericFormatDefinition quantityFormat, DocumentNumericFormatDefinition amountFormat) => field.ToUpperInvariant() switch
    {
        "CODIGO" => E(item.Codigo), "DESCRIPCION" => E(item.Descripcion), "CANTIDAD" => item.ImpactaTotal ? Number(item.Cantidad, quantityFormat) : string.Empty,
        "PRECIO" => item.ImpactaTotal ? Number(item.Precio, amountFormat) : string.Empty,
        "DESCUENTO" => item.ImpactaTotal ? Number(item.Descuento, amountFormat) : string.Empty,
        "TOTAL" => item.ImpactaTotal ? Number(item.Total, amountFormat) : string.Empty, _ => string.Empty
    };

    /// <summary>True cuando el campo no está restringido (VisibleFields null = "todos") o está
    /// explícitamente incluido -- backward-compatible con plantillas guardadas antes de este campo.</summary>
    private static bool Shows(List<string>? fields, string field)
        => fields is null || fields.Contains(field, StringComparer.OrdinalIgnoreCase);

    private static bool ShowsAny(List<string>? fields, params string[] names)
        => fields is null || names.Any(name => fields.Contains(name, StringComparer.OrdinalIgnoreCase));

    private static string FontStyle(decimal? fontSizePt, bool bold = false, string? fontFamily = null)
    {
        var css = (fontSizePt is > 0 ? $"font-size:{fontSizePt.Value.ToString("0.#", CultureInfo.InvariantCulture)}pt;" : string.Empty)
            + (bold ? "font-weight:700;" : string.Empty)
            + (AllowedFontFamilies.TryGetValue(fontFamily ?? string.Empty, out var family) ? $"font-family:{family};" : string.Empty);
        return css.Length == 0 ? string.Empty : $" style=\"{css}\"";
    }

    private static readonly IReadOnlyDictionary<string, string> AllowedFontFamilies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Arial"] = "Arial, sans-serif",
        ["Calibri"] = "Calibri, Arial, sans-serif",
        ["Courier New"] = "'Courier New', monospace",
        ["Georgia"] = "Georgia, serif",
        ["Times New Roman"] = "'Times New Roman', serif",
        ["Verdana"] = "Verdana, sans-serif"
    };

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    private static string Align(string? value) => value?.ToLowerInvariant() is "center" or "right" ? value.ToLowerInvariant() : "left";
    private static string AlignClass(string? value) => Align(value) == "right" ? "right" : string.Empty;
    private static string Mm(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "mm";

    private static (decimal Width, decimal Height) PageDimensionsMm(DocumentPaperDefinition paper)
    {
        var (w, h) = paper.Size.Equals("A5", StringComparison.OrdinalIgnoreCase) ? (148m, 210m) : (210m, 297m);
        return paper.Orientation.Equals("Landscape", StringComparison.OrdinalIgnoreCase) ? (h, w) : (w, h);
    }
    private static string Money(decimal value, string currency, DocumentNumericFormatDefinition? format = null) => E((format?.MostrarSignoPesos == true ? "$ " : string.Empty) + Number(value, format) + (string.IsNullOrWhiteSpace(currency) ? string.Empty : " " + currency));

    private static string Number(decimal value, DocumentNumericFormatDefinition? format)
    {
        var decimals = Math.Clamp(format?.Decimales ?? 2, 0, 4);
        var pattern = (format?.SeparadorMiles ?? true ? "#,##0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : string.Empty);
        return value.ToString(pattern, CulturaAr);
    }
    private static string SafeCss(string? css) => string.IsNullOrWhiteSpace(css) ? string.Empty : css.Replace("</style", string.Empty, StringComparison.OrdinalIgnoreCase);

    /// <summary>El HTML de Propuesta ya pasó por el editor de bloques (tickets-rich-editor.js), que
    /// sanea tags/atributos al guardar -- acá solo se corta cualquier intento de cerrar prematuramente
    /// el contenedor, igual criterio que SafeCss.</summary>
    private static string SafeInnerHtml(string html) => html.Replace("</main", string.Empty, StringComparison.OrdinalIgnoreCase);

    // ---- Factura A/B/C -----------------------------------------------------------------------

    private static void AppendBlockFactura(StringBuilder sb, DocumentBlockDefinition block, FacturaDocumentData data, bool hasCompanyBlock, DocumentBlockDefinition? combinedLogo, DocumentBlockDefinition? recuadroBlock, DocumentBlockDefinition? comprobanteBlock, string nombreDocumento, DocumentTemplateDefinition template)
    {
        var fields = block.VisibleFields;
        var style = FontStyle(block.FontSizePt, block.Bold, block.FontFamily);
        switch (block.Type.ToUpperInvariant())
        {
            case "RECUADROTIPO":
                // Se dibuja adentro de EMPRESA (ver más abajo), junto al resto del encabezado --
                // igual criterio que el Logo combinado de Cotización.
                break;
            case "LOGO":
                if (block.CombineWithCompany) break;
                if (data.Empresa.Logo is { Length: > 0 })
                    sb.Append("<div style=\"text-align:").Append(Align(block.Align)).Append(";margin-bottom:4mm\"><img class=\"logo\" style=\"max-width:").Append(block.Width is > 0 ? block.Width.Value.ToString("0", CultureInfo.InvariantCulture) : "120").Append("px\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(data.Empresa.Logo)).Append("\" alt=\"Logo\"></div>");
                break;
            case "EMPRESA":
                var logoOnRight = combinedLogo is not null && Align(combinedLogo.Align) == "right";
                sb.Append("<section class=\"header header--afip").Append(combinedLogo is not null ? " header--split" : string.Empty).Append('"').Append(style).Append('>');
                if (combinedLogo is not null && !logoOnRight) AppendLogoSide(sb, combinedLogo, data.Empresa.Logo);
                sb.Append("<div class=\"company\">");
                if (Shows(fields, "Nombre")) sb.Append("<h1>").Append(E(data.Empresa.Nombre)).Append("</h1>");
                var empresaValues = new List<string>();
                if (Shows(fields, "Domicilio")) AddIf(empresaValues, data.Empresa.Domicilio);
                if (Shows(fields, "Telefono")) AddIf(empresaValues, data.Empresa.Telefono);
                if (!string.IsNullOrWhiteSpace(data.CondicionIvaEmisor)) AddIf(empresaValues, data.CondicionIvaEmisor);
                // CUIT, Ingresos Brutos e Inicio de Actividades van a la derecha, bajo el número (formato
                // habitual de ARCA en A4/Carta/A5). En el ticket de 80 mm se muestran en la columna única,
                // debajo de la empresa: los dos lugares se escriben y el CSS de cada formato oculta uno.
                var fiscales = new List<string>();
                if (Shows(fields, "Cuit") && !string.IsNullOrWhiteSpace(data.Empresa.Cuit)) fiscales.Add("CUIT: " + data.Empresa.Cuit);
                if (!string.IsNullOrWhiteSpace(data.IngresosBrutosEmisor)) fiscales.Add("Ingresos Brutos: " + data.IngresosBrutosEmisor);
                if (data.InicioActividadesEmisor is { } inicio) fiscales.Add("Inicio de Actividades: " + inicio.ToString("dd/MM/yyyy", CulturaAr));
                AppendMuted(sb, empresaValues);
                if (fiscales.Count > 0)
                {
                    sb.Append("<div class=\"fiscal-emisor fiscal-emisor--empresa\">");
                    AppendMuted(sb, fiscales);
                    sb.Append("</div>");
                }
                sb.Append("</div>");
                if (recuadroBlock is not null) AppendRecuadroTipo(sb, recuadroBlock, data.Comprobante);
                AppendDocumentMetaFactura(sb, data.Comprobante, comprobanteBlock?.VisibleFields, FontStyle(comprobanteBlock?.FontSizePt, comprobanteBlock?.Bold ?? false, comprobanteBlock?.FontFamily), nombreDocumento, data.Totales.Moneda, fiscales);
                if (combinedLogo is not null && logoOnRight) AppendLogoSide(sb, combinedLogo, data.Empresa.Logo);
                sb.Append("</section>");
                break;
            case "COMPROBANTE":
                if (!hasCompanyBlock) AppendDocumentMetaFactura(sb, data.Comprobante, fields, style, nombreDocumento, data.Totales.Moneda);
                break;
            case "CLIENTE":
                sb.Append("<section class=\"card\"").Append(style).Append("><strong>").Append(E(string.IsNullOrWhiteSpace(data.EtiquetaTercero) ? "Cliente" : data.EtiquetaTercero)).Append("</strong><br>");
                if (Shows(fields, "RazonSocial")) sb.Append("<b>").Append(E(data.Cliente.RazonSocial)).Append("</b>");
                if (Shows(fields, "Codigo") && !string.IsNullOrWhiteSpace(data.Cliente.Codigo)) sb.Append(" <span class=\"muted\">(").Append(E(data.Cliente.Codigo)).Append(")</span>");
                var clienteValues = new List<string>();
                if (Shows(fields, "Cuit") && !string.IsNullOrWhiteSpace(data.Cliente.DocumentoNumero))
                    clienteValues.Add((string.IsNullOrWhiteSpace(data.Cliente.DocumentoTipoDescripcion) ? "Documento" : data.Cliente.DocumentoTipoDescripcion) + ": " + data.Cliente.DocumentoNumero);
                if (Shows(fields, "CondicionIva")) AddIf(clienteValues, data.Cliente.CondicionIvaDescripcion);
                if (Shows(fields, "Domicilio")) AddIf(clienteValues, string.Join(", ", new[] { data.Cliente.Domicilio, data.Cliente.Localidad }.Where(x => !string.IsNullOrWhiteSpace(x))));
                if (Shows(fields, "Email")) AddIf(clienteValues, data.Cliente.Email);
                AppendMuted(sb, clienteValues);
                if (Shows(fields, "Telefono") && !string.IsNullOrWhiteSpace(data.Cliente.Telefono))
                    sb.Append("<div class=\"muted\"><span").Append(FieldFontSize(block, "Telefono")).Append(">Teléfono: ")
                        .Append(E(data.Cliente.Telefono)).Append("</span></div>");
                if (string.Equals(data.Comprobante.Tc, "NP", StringComparison.OrdinalIgnoreCase)
                    && Shows(fields, "FechaEntrega"))
                {
                    var entrega = data.Comprobante.FechaEntrega is { } fecha
                        ? fecha.ToString("dd/MM/yyyy HH:mm", CulturaAr)
                        : "Sin informar";
                    sb.Append("<div class=\"muted\"><span").Append(FieldFontSize(block, "FechaEntrega"))
                        .Append(">Fecha entrega: ").Append(E(entrega)).Append("</span></div>");
                }
                sb.Append("</section>");
                break;
            case "ITEMS": AppendItemsFactura(sb, block, data.Items, template.FormatoCantidades, template.FormatoImportes); break;
            case "TOTALES": AppendTotalsFactura(sb, data.Totales, data.Comprobante.Letra, fields, style, template.FormatoImportes); break;
            case "MEDIOSPAGO": AppendMediosPagoOrden(sb, data, fields, style, template.FormatoImportes); break;
            case "FORMAPAGO":
                // Como el legacy: los datos para pagar (transferencia, alias, CBU) de la unidad de negocio, tal cual se cargaron.
                if (!string.IsNullOrWhiteSpace(data.FormaPago))
                    sb.Append("<section class=\"card forma-pago\"").Append(style).Append("><div class=\"forma-pago__titulo\">Forma de pago</div><div class=\"forma-pago__texto\">")
                      .Append(E(data.FormaPago.Trim()).Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "<br>")).Append("</div></section>");
                break;
            case "CAE": AppendCaeBlock(sb, data.Cae, fields, style); break;
            case "QRAFIP": AppendQrAfipBlock(sb, data.QrBytes, block); break;
        }
    }

    /// <summary>Orden de pago: con qué se pagó (efectivo, banco, cheques), lo cancelado con créditos aplicados y el total pagado.</summary>
    private static void AppendMediosPagoOrden(StringBuilder sb, FacturaDocumentData data, List<string>? fields, string style, DocumentNumericFormatDefinition amountFormat)
    {
        if (Shows(fields, "Medios")) AppendMediosPagoTabla(sb, data, style, amountFormat);
        if (Shows(fields, "EnLetras")) sb.Append("<p").Append(style).Append("><strong>Total:</strong> ").Append(E(AlfaCore.Common.NumeroALetras.Pesos(data.Totales.Total))).Append("</p>");
        if (Shows(fields, "Concepto"))
        {
            if (!string.IsNullOrWhiteSpace(data.Concepto)) sb.Append("<p").Append(style).Append("><strong>En concepto de:</strong> ").Append(E(data.Concepto.Trim())).Append("</p>");
            if (data.AnticipoGenerado > 0) sb.Append("<p").Append(style).Append("><strong>Anticipo generado:</strong> ").Append(Money(data.AnticipoGenerado, data.Totales.Moneda, amountFormat)).Append("</p>");
        }
        var autorizado = Shows(fields, "Autorizado"); var recibi = Shows(fields, "Recibi");
        if (autorizado || recibi)
            AppendFirmas(sb, style, autorizado ? "Autorizado por" : null, recibi ? "Recibí de " + data.Empresa.Nombre + " el importe de la presente liquidación" : null);
    }

    /// <summary>Recuadros de firma como el comprobante de pagos del legacy: «Autorizado por» y «Recibí de … el importe de la presente liquidación».</summary>
    private static void AppendFirmas(StringBuilder sb, string style, params string?[] titulos)
    {
        sb.Append("<table").Append(style).Append(" style=\"width:100%;margin-top:26px;border-collapse:separate;border-spacing:10px 0;page-break-inside:avoid\"><tr>");
        foreach (var titulo in titulos.Where(t => t is not null))
        {
            sb.Append("<td style=\"width:50%;border:1px solid #444;padding:8px 10px;vertical-align:top\"><strong>").Append(E(titulo!)).Append("</strong>")
                .Append("<table style=\"width:100%;margin-top:38px;border-collapse:collapse\"><tr>");
            foreach (var rotulo in new[] { "Firma", "Aclaración" })
                sb.Append("<td style=\"width:50%;padding:0 8px;text-align:center\"><div style=\"border-top:1px solid #444;padding-top:3px\" class=\"muted\">").Append(rotulo).Append("</div></td>");
            sb.Append("</tr></table></td>");
        }
        sb.Append("</tr></table>");
    }

    private static void AppendMediosPagoTabla(StringBuilder sb, FacturaDocumentData data, string style, DocumentNumericFormatDefinition amountFormat)
    {
        if (data.MediosPago.Count == 0 && data.CreditosAplicados.Count == 0) return;
        var moneda = data.Totales.Moneda;
        sb.Append("<table class=\"items\"").Append(style).Append("><colgroup><col style=\"width:78%\"><col style=\"width:22%\"></colgroup>")
            .Append("<thead><tr><th>Medio de pago</th><th class=\"right\">Importe</th></tr></thead><tbody>");
        foreach (var medio in data.MediosPago)
            sb.Append("<tr><td>").Append(E(medio.MedioPago)).Append("</td><td class=\"right\">").Append(Money(medio.Importe, moneda, amountFormat)).Append("</td></tr>");
        foreach (var credito in data.CreditosAplicados)
            sb.Append("<tr><td>Aplicado: ").Append(E(credito.MedioPago)).Append("</td><td class=\"right\">").Append(Money(credito.Importe, moneda, amountFormat)).Append("</td></tr>");
        sb.Append("</tbody></table>");
        sb.Append("<table class=\"totals\"").Append(style).Append("><tbody><tr class=\"total-final\"><td>Total pagado</td><td class=\"right\">")
            .Append(Money(data.Totales.Total, moneda, amountFormat)).Append("</td></tr></tbody></table>");
    }

    private static void AppendRecuadroTipo(StringBuilder sb, DocumentBlockDefinition block, FacturaComprobanteDocumentData comprobante)
    {
        var fields = block.VisibleFields;
        sb.Append("<div class=\"afip-box\">");
        if (Shows(fields, "Letra")) sb.Append("<div class=\"letra\">").Append(E(comprobante.Letra)).Append("</div>");
        if (Shows(fields, "CodigoAfip") && !string.IsNullOrWhiteSpace(comprobante.CodigoAfip)) sb.Append("<div class=\"codigo\">COD. ").Append(E(comprobante.CodigoAfip)).Append("</div>");
        sb.Append("</div>");
    }

    private static void AppendDocumentMetaFactura(StringBuilder sb, FacturaComprobanteDocumentData comprobante, List<string>? fields, string style, string nombreDocumento, string moneda,
        IReadOnlyList<string>? fiscales = null)
    {
        sb.Append("<div class=\"doc-meta\"").Append(style).Append(">");
        if (Shows(fields, "PuntoVenta") || Shows(fields, "Numero"))
        {
            sb.Append("<b>").Append(E(nombreDocumento.ToUpperInvariant()));
            if (Shows(fields, "PuntoVenta") && !string.IsNullOrWhiteSpace(comprobante.PuntoVenta)) sb.Append(' ').Append(E(comprobante.PuntoVenta));
            if (Shows(fields, "PuntoVenta") && Shows(fields, "Numero")) sb.Append('-');
            if (Shows(fields, "Numero")) sb.Append(E(comprobante.Numero));
            sb.Append("</b>");
        }
        if (Shows(fields, "Fecha")) sb.Append("<br><span class=\"muted\">Fecha: ").Append(comprobante.Fecha.ToString("dd/MM/yyyy", CulturaAr)).Append("</span>");
        if (Shows(fields, "CondicionVenta") && !string.IsNullOrWhiteSpace(comprobante.CondicionVenta)) sb.Append("<br><span class=\"muted\">Cond. venta: ").Append(E(comprobante.CondicionVenta)).Append("</span>");
        if (Shows(fields, "Moneda") && !string.IsNullOrWhiteSpace(moneda)) sb.Append("<br><span class=\"muted\">Moneda: ").Append(E(moneda)).Append("</span>");
        if (fiscales is { Count: > 0 })
        {
            sb.Append("<div class=\"fiscal-emisor fiscal-emisor--meta\">");
            foreach (var linea in fiscales) sb.Append("<span class=\"muted\">").Append(E(linea)).Append("</span><br>");
            sb.Append("</div>");
        }
        sb.Append("</div>");
    }

    private static void AppendItemsFactura(StringBuilder sb, DocumentBlockDefinition block, IReadOnlyList<FacturaDocumentItemData> items, DocumentNumericFormatDefinition quantityFormat, DocumentNumericFormatDefinition amountFormat)
    {
        var columns = block.Columns.Where(x => x.Visible).ToList();
        if (columns.Count == 0) return;
        sb.Append("<table class=\"items\"").Append(FontStyle(block.FontSizePt, block.Bold)).Append("><colgroup>");
        foreach (var column in columns) sb.Append("<col style=\"width:").Append(column.WidthPercent.ToString("0.##", CultureInfo.InvariantCulture)).Append("%\">");
        sb.Append("</colgroup><thead><tr>");
        foreach (var column in columns) sb.Append("<th data-field=\"").Append(E(column.Field)).Append("\" class=\"").Append(AlignClass(column.Align)).Append("\">").Append(E(column.Title)).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var item in items)
        {
            sb.Append("<tr>");
            foreach (var column in columns) sb.Append("<td data-label=\"").Append(E(column.Title)).Append("\" data-field=\"").Append(E(column.Field)).Append("\" class=\"").Append(AlignClass(column.Align)).Append('"').Append(FontStyle(column.FontSizePt, column.Bold)).Append('>').Append(ItemValueFactura(item, column.Field, quantityFormat, amountFormat)).Append("</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
    }

    private static string ItemValueFactura(FacturaDocumentItemData item, string field, DocumentNumericFormatDefinition quantityFormat, DocumentNumericFormatDefinition amountFormat) => field.ToUpperInvariant() switch
    {
        "CODIGO" => E(item.Codigo),
        "DESCRIPCION" => E(item.Descripcion),
        "UNIDAD" => E(item.Unidad),
        "CANTIDAD" => Number(item.Cantidad, quantityFormat),
        "PRECIO" => Number(item.PrecioUnitario, amountFormat),
        "DESCUENTO" => item.Bonificacion != 0 ? Number(item.Bonificacion, amountFormat) : string.Empty,
        "IVA" => item.AlicuotaIva != 0 ? item.AlicuotaIva.ToString("0.##", CulturaAr) + "%" : string.Empty,
        "TOTAL" => Number(item.Subtotal, amountFormat),
        _ => string.Empty
    };

    /// <summary>El bloque de totales permite elegir por separado subtotal, descuentos,
    /// impuestos, IVA, IVA del recargo de tarjeta y total. Los nombres antiguos de campos
    /// se mantienen como alias para no romper plantillas ya guardadas.</summary>
    private static void AppendTotalsFactura(StringBuilder sb, FacturaTotalesDocumentData totals, string letra, List<string>? fields, string style, DocumentNumericFormatDefinition amountFormat)
    {
        var usaCamposAntiguos = fields is not null
            && !fields.Any(x => string.Equals(x, "Iva", StringComparison.OrdinalIgnoreCase)
                || string.Equals(x, "IvaRecargo", StringComparison.OrdinalIgnoreCase)
                || (x.StartsWith("Descuento", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(x, "Descuento", StringComparison.OrdinalIgnoreCase)));
        var mostrarIva = fields is null || Shows(fields, "Iva") || (usaCamposAntiguos && Shows(fields, "Impuestos"));
        var mostrarIvaRecargo = fields is null || Shows(fields, "IvaRecargo") || (usaCamposAntiguos && Shows(fields, "Impuestos"));
        sb.Append("<table class=\"totals\"").Append(style).Append("><tbody>");
        if (Shows(fields, "Neto"))
        {
            var neto = totals.NetoGravado + totals.NetoNoGravado + totals.ImporteExento;
            sb.Append("<tr><td>Subtotal</td><td class=\"right\">").Append(Money(neto, totals.Moneda, amountFormat)).Append("</td></tr>");
        }
        foreach (var descuento in totals.LineasDescuento.Where(x => x.Numero is >= 1 and <= 4))
        {
            var mostrar = fields is null || (usaCamposAntiguos && Shows(fields, "Descuento")) || Shows(fields, $"Descuento{descuento.Numero}");
            if (mostrar)
                sb.Append("<tr><td class=\"iva-label\">Descuento ").Append(descuento.Numero).Append(" (").Append(descuento.Porcentaje.ToString("0.##", CulturaAr)).Append("%)</td><td class=\"right\">-").Append(Money(descuento.Importe, totals.Moneda, amountFormat)).Append("</td></tr>");
        }
        if (mostrarIva)
            foreach (var iva in totals.LineasIva.Where(x => !x.EsRecargo && x.Importe != 0))
                sb.Append("<tr><td class=\"iva-label\">IVA ").Append(iva.Alicuota.ToString("0.##", CulturaAr)).Append("%</td><td class=\"right\">").Append(Money(iva.Importe, totals.Moneda, amountFormat)).Append("</td></tr>");
        if (mostrarIvaRecargo)
            foreach (var iva in totals.LineasIva.Where(x => x.EsRecargo && x.Importe != 0))
                sb.Append("<tr><td class=\"iva-label\">IVA recargo ").Append(iva.Alicuota.ToString("0.##", CulturaAr)).Append("%</td><td class=\"right\">").Append(Money(iva.Importe, totals.Moneda, amountFormat)).Append("</td></tr>");
        if (Shows(fields, "Impuestos") && totals.ImporteImpuestosInternos != 0)
            sb.Append("<tr><td class=\"iva-label\">Impuestos internos</td><td class=\"right\">").Append(Money(totals.ImporteImpuestosInternos, totals.Moneda, amountFormat)).Append("</td></tr>");
        if (Shows(fields, "Impuestos"))
            foreach (var percepcion in totals.LineasPercepcion.Where(x => x.Importe != 0))
                sb.Append("<tr><td class=\"iva-label\">").Append(E(percepcion.Descripcion)).Append("</td><td class=\"right\">").Append(Money(percepcion.Importe, totals.Moneda, amountFormat)).Append("</td></tr>");
        if (Shows(fields, "Total")) sb.Append("<tr class=\"total-final\"><td>Total</td><td class=\"right\">").Append(Money(totals.Total, totals.Moneda, amountFormat)).Append("</td></tr>");
        sb.Append("</tbody></table>");
    }

    /// <summary>Bloque obligatorio para Factura B según el Régimen de Transparencia Fiscal al
    /// Consumidor: el IVA incluido en el precio y los demás impuestos nacionales indirectos.</summary>
    private static void AppendTransparenciaFiscal(StringBuilder sb, FacturaTotalesDocumentData totals, DocumentNumericFormatDefinition amountFormat)
    {
        var ivaContenido = totals.LineasIva.Sum(x => x.Importe);
        sb.Append("<section class=\"transparencia-fiscal\">")
            .Append("<div class=\"transparencia-fiscal__title\">Régimen de Transparencia Fiscal al Consumidor (Ley 27.743)</div>")
            .Append("<div class=\"transparencia-fiscal__row\"><span>IVA Contenido:</span><span>")
            .Append(Money(ivaContenido, totals.Moneda, amountFormat))
            .Append("</span></div>")
            .Append("<div class=\"transparencia-fiscal__row\"><span>Otros Impuestos Nacionales Indirectos:</span><span>")
            .Append(Money(totals.ImporteImpuestosInternos, totals.Moneda, amountFormat))
            .Append("</span></div></section>");
    }

    private static void AppendDatosTicket(StringBuilder sb, DocumentTicketExtrasDefinition settings, FacturaTicketExtrasData data, string currency, DocumentNumericFormatDefinition amountFormat)
    {
        var tienePagos = settings.MostrarMediosPago && data.Pagos.Count > 0;
        var tieneResumen = (settings.MostrarTotalUnidades || settings.MostrarCantidadProductos
            || settings.MostrarCajero || settings.MostrarVendedor)
            && (settings.MostrarTotalUnidades || settings.MostrarCantidadProductos
                || (settings.MostrarCajero && !string.IsNullOrWhiteSpace(data.Cajero))
                || (settings.MostrarVendedor && !string.IsNullOrWhiteSpace(data.Vendedor)));
        if (!tienePagos && !tieneResumen) return;

        sb.Append("<section class=\"ticket-extras\">");
        if (tienePagos)
        {
            foreach (var pago in data.Pagos.Where(x => !string.IsNullOrWhiteSpace(x.MedioPago) || x.Importe != 0))
                sb.Append("<div class=\"ticket-extras__row\"><span>Su pago: ").Append(E(pago.MedioPago)).Append("</span><span>")
                    .Append(Money(pago.Importe, currency, amountFormat)).Append("</span></div>");
        }
        if (settings.MostrarTotalUnidades)
            sb.Append("<div class=\"ticket-extras__row\"><span>Total unidades:</span><span>")
                .Append(data.TotalUnidades.ToString("N2", CulturaAr)).Append("</span></div>");
        if (settings.MostrarCantidadProductos)
            sb.Append("<div class=\"ticket-extras__row\"><span>Productos:</span><span>")
                .Append(data.CantidadProductos.ToString(CulturaAr)).Append("</span></div>");
        if (settings.MostrarCajero && !string.IsNullOrWhiteSpace(data.Cajero))
            sb.Append("<div class=\"ticket-extras__row\"><span>Cajero:</span><span>").Append(E(data.Cajero)).Append("</span></div>");
        if (settings.MostrarVendedor && !string.IsNullOrWhiteSpace(data.Vendedor))
            sb.Append("<div class=\"ticket-extras__row\"><span>Vdor:</span><span>").Append(E(data.Vendedor)).Append("</span></div>");
        sb.Append("</section>");
    }

    private static void AppendLeyendaFinal(StringBuilder sb, string? leyenda)
    {
        if (string.IsNullOrWhiteSpace(leyenda)) return;
        sb.Append("<div class=\"ticket-legend\">").Append(E(leyenda.Trim())).Append("</div>");
    }

    private static void AppendCaeBlock(StringBuilder sb, FacturaCaeDocumentData? cae, List<string>? fields, string style)
    {
        if (cae is null || string.IsNullOrWhiteSpace(cae.Cae)) return;
        var mostrarCae = Shows(fields, "Cae");
        var mostrarVencimiento = Shows(fields, "Vencimiento");
        var mostrarCodigoBarra = Shows(fields, "CodigoBarra") && !string.IsNullOrWhiteSpace(cae.CodigoBarra);
        var mostrarEstado = Shows(fields, "Estado") && string.Equals(cae.Resultado?.Trim(), "A", StringComparison.OrdinalIgnoreCase);
        if (!mostrarCae && !mostrarVencimiento && !mostrarCodigoBarra && !mostrarEstado) return;
        sb.Append("<div class=\"cae-box\"").Append(style).Append('>');
        if (mostrarCae) sb.Append("<b>CAE:</b> ").Append(E(cae.Cae));
        if (mostrarVencimiento) sb.Append(" &nbsp; <b>Vto. CAE:</b> ").Append(cae.VencimientoCae.ToString("dd/MM/yyyy", CulturaAr));
        if (mostrarCodigoBarra)
            sb.Append("<div class=\"cae-barcode\">").Append(E(cae.CodigoBarra)).Append("</div>");
        if (mostrarEstado)
            sb.Append("<div class=\"cae-status\">Comprobante autorizado</div>");
        sb.Append("</div>");
    }

    private static void AppendQrAfipBlock(StringBuilder sb, byte[]? qrBytes, DocumentBlockDefinition block)
    {
        if (qrBytes is not { Length: > 0 }) return;
        var size = Mm(Math.Clamp(block.Width ?? 30m, 20m, 60m));
        sb.Append("<div class=\"qr-box\" style=\"text-align:").Append(Align(block.Align))
            .Append("\"><img style=\"width:").Append(size).Append(";height:").Append(size)
            .Append("\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(qrBytes))
            .Append("\" alt=\"QR fiscal ARCA\"></div>");
    }
}
