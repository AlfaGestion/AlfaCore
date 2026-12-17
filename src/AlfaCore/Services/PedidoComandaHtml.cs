using System.Globalization;
using System.Net;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Tickets de 80 mm de producción por sector: la comanda de cada sector (con QR para cerrarla) y la hoja de reunión de
/// bultos (F9). Todo sale de los datos ya guardados, así imprimir y reimprimir dan lo mismo.
/// </summary>
public static class PedidoComandaHtml
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-AR");

    /// <summary>Documento listo para imprimir con un ticket por página.</summary>
    public static string Documento(IEnumerable<string> tickets)
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang='es'><head><meta charset='utf-8'><style>")
          .Append("@page{size:80mm auto;margin:0}body{margin:0;width:80mm;font-family:Arial,sans-serif;font-size:10.5px;color:#111}")
          .Append(".t{box-sizing:border-box;padding:4mm;page-break-after:always}.t:last-child{page-break-after:auto}")
          .Append(".c{text-align:center}.b{font-size:15px;font-weight:800}.k{font-size:9px;letter-spacing:.06em;text-transform:uppercase;color:#555}")
          .Append(".n{font-size:20px;font-weight:800}.l{border-top:1px dashed #555;margin:3mm 0}.top{display:flex;justify-content:space-between;align-items:flex-start;gap:3mm}")
          .Append(".qr{width:24mm;height:24mm}.ln{margin:2mm 0;padding-bottom:1.5mm;border-bottom:1px dotted #aaa}.ln strong{font-size:12px}.m{color:#444}")
          .Append(".box{border:1.5px solid #111;padding:2mm;margin:3mm 0;font-weight:700}.f{text-align:center;color:#555;font-size:9px;margin-top:4mm}")
          .Append("</style></head><body>");
        foreach (var t in tickets) sb.Append("<main class='t'>").Append(t).Append("</main>");
        return sb.Append("</body></html>").ToString();
    }

    /// <summary>Lo que un sector tiene que preparar de un pedido. El QR trae pedido y sector para cerrarlo desde la pantalla.</summary>
    public static string Comanda(PedidoSectorPedido p, PedidoSectorParte parte, string empresa)
    {
        var sb = new StringBuilder();
        Encabezado(sb, empresa, $"Comanda · {parte.Sector}");
        sb.Append("<div class='top'><div><div class='n'>").Append(H(p.IdComprobante)).Append("</div>")
          .Append("<div class='m'>Retiro ").Append(H(Entrega(p))).Append("</div>")
          .Append(p.Turno.Length > 0 && p.Turno != PedidoSectorCalculo.TurnoSinHora ? $"<div class='m'>Turno {H(p.Turno)}</div>" : "")
          .Append("</div><img class='qr' alt='QR' src='").Append(Qr(PedidoSectorCalculo.TextoQr(p.IdComprobante, parte.Sector))).Append("'></div>")
          .Append("<div class='l'></div><div><span class='k'>Cliente</span><br><strong>").Append(H(p.Cliente)).Append("</strong></div>");
        if (p.Observaciones.Length > 0) sb.Append("<div class='box'>").Append(H(p.Observaciones)).Append("</div>");
        sb.Append("<div class='l'></div>");
        foreach (var l in parte.Lineas)
            sb.Append("<div class='ln'><strong>").Append(H(Num(l.Cantidad))).Append(' ').Append(H(Unidad(l.Unidad))).Append(" · ").Append(H(l.Descripcion)).Append("</strong></div>");
        var entrantes = p.Entrantes(parte.Sector).ToList();
        if (entrantes.Count > 0)
        {
            sb.Append("<div class='k'>Recibís de otros sectores</div>");
            foreach (var i in entrantes)
                sb.Append("<div class='ln'>").Append(H(Num(i.Cantidad))).Append(' ').Append(H(Unidad(i.Unidad))).Append(" · ").Append(H(i.Descripcion)).Append(" <span class='m'>de ").Append(H(i.Origen)).Append("</span></div>");
        }
        var salientes = p.Salientes(parte.Sector).ToList();
        if (salientes.Count > 0)
        {
            sb.Append("<div class='k'>Preparás para otros sectores</div>");
            foreach (var i in salientes)
                sb.Append("<div class='ln'>").Append(H(Num(i.Cantidad))).Append(' ').Append(H(Unidad(i.Unidad))).Append(" · ").Append(H(i.Descripcion)).Append(" <span class='m'>para ").Append(H(i.Destino)).Append("</span></div>");
        }
        sb.Append("<div class='box'>AL TERMINAR: escaneá este QR o ingresá el N° de pedido para registrar bultos y ubicación.</div>");
        sb.Append("<div class='f'>Impreso ").Append(DateTime.Now.ToString("dd/MM HH:mm", Cultura)).Append("</div>");
        return sb.ToString();
    }

    /// <summary>Pedido interno: todo lo que un sector le pasa a otro, con el total por producto y el detalle por pedido.</summary>
    public static string PedidoInterno(PedidoInternoRuta ruta, string empresa)
    {
        var sb = new StringBuilder();
        Encabezado(sb, empresa, "Pedido interno");
        sb.Append("<div class='n'>").Append(H(ruta.Origen)).Append(" → ").Append(H(ruta.Destino)).Append("</div>")
          .Append("<div class='m'>Destinatario: ").Append(H(ruta.Destino)).Append("</div><div class='l'></div>");
        foreach (var g in ruta.Lineas.GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase))
        {
            var primera = g.First();
            sb.Append("<div class='ln'><strong>").Append(H(Num(g.Sum(x => x.Cantidad)))).Append(' ').Append(H(Unidad(primera.Unidad))).Append(" · ").Append(H(primera.Descripcion)).Append("</strong>");
            foreach (var x in g)
                sb.Append("<br><span class='m'>").Append(H(x.IdComprobante)).Append(" · ").Append(H(x.Cliente)).Append(" · ").Append(H(x.FechaEntrega?.ToString("HH:mm", Cultura) ?? "—"))
                  .Append(" · ").Append(H(Num(x.Cantidad))).Append(x.Estado == PedidoInternoEstado.Recibido ? " ☑" : x.Estado == PedidoInternoEstado.Enviado ? " (enviado)" : "").Append("</span>");
            sb.Append("</div>");
        }
        sb.Append("<div class='box'>Entrega: ______________ &nbsp; Recibe: ______________</div>");
        sb.Append("<div class='f'>Impreso ").Append(DateTime.Now.ToString("dd/MM HH:mm", Cultura)).Append("</div>");
        return sb.ToString();
    }

    /// <summary>Hoja de reunión de bultos: dónde está cada parte del pedido y una casilla por sector.</summary>
    public static string ReunionBultos(PedidoSectorPedido p, string empresa)
    {
        var sb = new StringBuilder();
        Encabezado(sb, empresa, "Reunión de bultos (F9)");
        sb.Append("<div class='n'>").Append(H(p.IdComprobante)).Append("</div><div class='m'>Retiro ").Append(H(Entrega(p))).Append("</div>")
          .Append("<div class='l'></div><div><strong>").Append(H(p.Cliente)).Append("</strong>")
          .Append(p.Telefono.Length > 0 ? " · " + H(p.Telefono) : "").Append("</div><div class='l'></div>");
        foreach (var s in p.Partes)
        {
            var c = s.Cierre;
            sb.Append("<div class='ln'><strong>").Append(s.Reunido ? "☑ " : "☐ ").Append(H(s.Sector)).Append("</strong><br>")
              .Append(c is null ? "<span class='m'>Todavía no terminó</span>"
                      : $"{c.Bultos} {(c.Bultos == 1 ? "bulto" : "bultos")} · {H(c.Ubicacion)}<br><span class='m'>{H(c.Operario)} · {c.FechaHora:HH:mm}</span>")
              .Append("</div>");
        }
        sb.Append("<div class='box'>").Append(p.Bultos).Append(" bultos previstos · Reunidos ____ / ").Append(p.Bultos).Append("<br>Operador __________</div>");
        sb.Append("<div class='f'>Impreso ").Append(DateTime.Now.ToString("dd/MM HH:mm", Cultura)).Append("</div>");
        return sb.ToString();
    }

    private static void Encabezado(StringBuilder sb, string empresa, string titulo)
    {
        sb.Append("<div class='c'>");
        if (!string.IsNullOrWhiteSpace(empresa)) sb.Append("<div class='b'>").Append(H(empresa)).Append("</div>");
        sb.Append("<div class='k'>").Append(H(titulo)).Append("</div></div><div class='l'></div>");
    }

    private static string Entrega(PedidoSectorPedido p)
        => p.FechaEntrega is not { } f ? "—" : f.TimeOfDay == TimeSpan.Zero ? f.ToString("dd/MM/yyyy", Cultura) : f.ToString("dd/MM/yyyy HH:mm", Cultura);

    private static string Qr(string texto)
    {
        using var generador = new QRCoder.QRCodeGenerator();
        using var datos = generador.CreateQrCode(texto, QRCoder.QRCodeGenerator.ECCLevel.Q);
        var svg = new QRCoder.SvgQRCode(datos).GetGraphic(6);
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }

    private static string Num(decimal v) => v.ToString("#,##0.##", Cultura);
    private static string Unidad(string u) => u.Trim() is "" or "1" ? "un." : u.Trim().ToLowerInvariant();
    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
}
