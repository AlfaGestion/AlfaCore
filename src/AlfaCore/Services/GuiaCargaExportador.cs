using System.Globalization;
using AlfaCore.Models;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using QRCoder;

namespace AlfaCore.Services;

/// <summary>
/// Reportes de la guía de carga, en PDF o Excel: guía de carga (V_MV_VIAJE), consolidado de artículos (V_MV_VIAJE_CONSOLIDADO) y cuenta
/// corriente de los clientes del reparto (V_MV_VIAJE_MODCTACTE), y la hoja de recorrido para el chofer. Cada uno empieza en su página u hoja.
/// </summary>
internal static class GuiaCargaExportador
{
    internal sealed record Datos(string Empresa, GuiaDetalle Guia, IReadOnlyList<GuiaArticulo> Articulos, IReadOnlyList<GuiaCuentaCorriente> Cuentas,
        GuiaReporte Reportes, bool SinFechaDeGuia, bool BultosPorCantidad, GuiaRecorrido? Recorrido = null);

    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");
    private static string N(decimal v) => v.ToString("N2", Ar);
    private static string C(decimal v) => v.ToString("#,##0.###", Ar);
    private static string F(DateTime? v) => v?.ToString("dd/MM/yyyy") ?? "";
    private static string Cpte(GuiaComprobante c) => $"{c.Tc} {GuiaCargaCalculo.Numero(c.Comprobante)}{(c.Parcial ? $" / {c.Complemento}" : "")}";
    private static decimal Bultos(Datos d, GuiaComprobante c) => d.BultosPorCantidad ? c.Cantidad : c.Bultos;

    /// <summary>Los artículos de la guía sumados, que es lo que hay que cargar en el vehículo.</summary>
    internal static IReadOnlyList<GuiaArticulo> Consolidar(IEnumerable<GuiaArticulo> articulos) => articulos.GroupBy(a => (a.Articulo, a.Unidad))
        .Select(g => new GuiaArticulo
        {
            Articulo = g.Key.Articulo, Unidad = g.Key.Unidad, Descripcion = g.First().Descripcion, Cantidad = g.Sum(a => a.Cantidad), Bultos = g.Sum(a => a.Bultos),
            Kilos = g.Sum(a => a.Kilos), M3 = g.Sum(a => a.M3)
        }).OrderBy(a => a.Descripcion, StringComparer.CurrentCultureIgnoreCase).ToList();

    private static string Titulo(GuiaReporte r) => r switch
    {
        GuiaReporte.Guia => "Guía de carga", GuiaReporte.Consolidado => "Consolidado de artículos", GuiaReporte.Recorrido => "Hoja de recorrido", _ => "Cuenta corriente de clientes"
    };
    private static IEnumerable<GuiaReporte> Elegidos(Datos d) => new[] { GuiaReporte.Recorrido, GuiaReporte.Guia, GuiaReporte.Consolidado, GuiaReporte.CuentaCorriente }.Where(r => d.Reportes.HasFlag(r));

    // ── PDF ─────────────────────────────────────────────────────────────────────────────────────

    internal static byte[] Pdf(Datos d) => Document.Create(doc =>
    {
        foreach (var r in Elegidos(d))
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8));
                page.Header().Element(x => Encabezado(x, d, r));
                page.Content().PaddingTop(6).Element(x => { switch (r) { case GuiaReporte.Guia: Guia(x, d); break; case GuiaReporte.Consolidado: Consolidado(x, d); break; case GuiaReporte.Recorrido: Recorrido(x, d, d.Recorrido!); break; default: CuentaCorriente(x, d); break; } });
                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text($"Emitido el {DateTime.Now:dd/MM/yyyy HH:mm}").FontColor(Colors.Grey.Darken1);
                    row.RelativeItem().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
                });
            });
    }).GeneratePdf();

    private static void Encabezado(IContainer x, Datos d, GuiaReporte r) => x.BorderBottom(1).BorderColor(Colors.Grey.Darken1).PaddingBottom(5).Column(c =>
    {
        var g = d.Guia;
        c.Item().Row(row =>
        {
            row.RelativeItem().Column(i => { i.Item().Text(d.Empresa).FontSize(10); i.Item().Text(Titulo(r)).FontSize(14).Bold(); });
            row.ConstantItem(190).AlignRight().Column(i =>
            {
                i.Item().AlignRight().Text($"N° {GuiaCargaCalculo.Numero(g.Comprobante)}").FontSize(12).Bold();
                i.Item().AlignRight().Text($"Fecha de reparto: {F(g.Fecha)}");
                if (g.Anulada) i.Item().AlignRight().Text("ANULADA").Bold().FontColor(Colors.Red.Darken2);
            });
        });
        c.Item().PaddingTop(3).Text(t =>
        {
            t.Span("Chofer: ").Bold(); t.Span(g.Chofer.Length > 0 ? $"{g.Chofer} · {g.NombreChofer}" : g.NombreChofer.Length > 0 ? g.NombreChofer : "—");
            t.Span("     Vehículo: ").Bold(); t.Span(g.Vehiculo.Length > 0 ? g.Vehiculo : "—");
            t.Span("     Precinto: ").Bold(); t.Span(g.Precinto.Length > 0 ? g.Precinto : "—");
        });
        if (g.Observaciones.Length > 0) c.Item().Text(t => { t.Span("Observaciones: ").Bold(); t.Span(g.Observaciones); });
    });

    private static void Cabeza(TableDescriptor t, params (string Texto, bool Derecha)[] columnas) => t.Header(h =>
    {
        foreach (var (texto, derecha) in columnas)
        {
            var celda = h.Cell().Background(Colors.Grey.Lighten2).PaddingVertical(3).PaddingHorizontal(3);
            (derecha ? celda.AlignRight() : celda).Text(texto).Bold();
        }
    });
    private static IContainer Celda(IContainer x) => x.BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingVertical(2).PaddingHorizontal(3);
    private static IContainer Pie(IContainer x) => x.BorderTop(1).BorderColor(Colors.Grey.Darken2).PaddingVertical(3).PaddingHorizontal(3);

    private static void Guia(IContainer x, Datos d) => x.Column(col =>
    {
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(cd =>
            {
                cd.ConstantColumn(104); cd.RelativeColumn(2.2f); cd.RelativeColumn(2.2f); cd.RelativeColumn(1.1f); cd.ConstantColumn(42); cd.ConstantColumn(46); cd.ConstantColumn(66);
            });
            Cabeza(t, ("Comprobante", false), ("Cliente", false), ("Domicilio", false), ("Cond. / estado", false), ("Bultos", true), ("Kilos", true), ("Importe", true));
            foreach (var c in d.Guia.Comprobantes)
            {
                var estado = GuiaCargaCalculo.EstadoPago(c.Tc, c.Saldo, c.SaldoImporte);
                t.Cell().Element(Celda).Column(i => { i.Item().Text((c.Parada > 0 ? $"{c.Parada}. " : "") + Cpte(c)).Bold(); i.Item().Text(F(c.Fecha)).FontColor(Colors.Grey.Darken1); });
                t.Cell().Element(Celda).Text($"{c.Cuenta} · {c.Nombre}");
                t.Cell().Element(Celda).Text(string.Join(" · ", new[] { c.Domicilio, c.Localidad, c.Zona.Length > 0 ? $"Zona {c.Zona}" : "" }.Where(v => v.Length > 0)));
                t.Cell().Element(Celda).Text(string.Join(" · ", new[] { c.Condicion, estado }.Where(v => v.Length > 0)));
                t.Cell().Element(Celda).AlignRight().Text(C(Bultos(d, c)));
                t.Cell().Element(Celda).AlignRight().Text(C(c.Kilos));
                t.Cell().Element(Celda).AlignRight().Text(N(GuiaCargaCalculo.EsCredito(c.Tc) ? -c.Importe : c.Importe));
                foreach (var a in d.Articulos.Where(a => a.Tc == c.Tc && a.Comprobante == c.Comprobante && a.Complemento == c.Complemento))
                    t.Cell().ColumnSpan(7).PaddingLeft(14).PaddingBottom(1).Text($"{C(a.Cantidad)}{(a.Unidad.All(char.IsDigit) ? "" : " " + a.Unidad)} × {a.Descripcion} ({a.Articulo})").FontSize(7.5f).FontColor(Colors.Grey.Darken3);
            }
            var tot = GuiaCargaCalculo.Totales(d.Guia.Comprobantes, d.BultosPorCantidad);
            t.Cell().ColumnSpan(4).Element(Pie).AlignRight().Text($"Totales · {(tot.Comprobantes == 1 ? "1 comprobante" : $"{tot.Comprobantes} comprobantes")} · {C(tot.M3)} m³").Bold();
            t.Cell().Element(Pie).AlignRight().Text(C(tot.Bultos)).Bold();
            t.Cell().Element(Pie).AlignRight().Text(C(tot.Kilos)).Bold();
            t.Cell().Element(Pie).AlignRight().Text(N(tot.Importe)).Bold();
        });
        col.Item().PaddingTop(46).Row(row =>
        {
            foreach (var firma in new[] { "Preparó", "Chofer", "Controló" })
                row.RelativeItem().PaddingHorizontal(18).BorderTop(0.7f).PaddingTop(3).AlignCenter().Text(firma);
        });
    });

    private static string Recibe(GuiaParada p, DateTime fecha)
        => string.Join(" y ", p.Horarios.Where(h => h.Dia == GuiaRecorridoOptimizador.Dia(fecha)).Select(h => $"{GuiaRecorridoOptimizador.Hora(h.Desde)} a {GuiaRecorridoOptimizador.Hora(h.Hasta)}")) is { Length: > 0 } x ? x : p.Horarios.Count > 0 ? "no recibe ese día" : "";

    /// <summary>Paradas en orden de entrega, con lugar para la firma y los QR que abren el recorrido en el teléfono del chofer.</summary>
    private static void Recorrido(IContainer x, Datos d, GuiaRecorrido r) => x.Column(col =>
    {
        var plan = GuiaRecorridoOptimizador.Planificar(r);
        var salida = string.Join(" · ", new[] { r.Salida.Domicilio, r.Salida.Localidad }.Where(v => v.Length > 0));
        col.Item().PaddingBottom(4).Text(t =>
        {
            t.Span("Salida: ").Bold(); t.Span($"{GuiaRecorridoOptimizador.Hora(r.Salida.Hora)} · {(salida.Length > 0 ? salida : "—")}"); if (r.Salida.Vuelve) t.Span(" (con vuelta)");
            t.Span("     Carga: ").Bold(); t.Span("al revés del recorrido, primero lo de la última parada.");
        });
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.ConstantColumn(24); cd.ConstantColumn(38); cd.RelativeColumn(2.2f); cd.RelativeColumn(2.4f); cd.RelativeColumn(1.6f); cd.ConstantColumn(40); cd.ConstantColumn(44); cd.ConstantColumn(90); });
            Cabeza(t, ("N°", false), ("Llega", false), ("Cliente", false), ("Domicilio", false), ("Comprobantes", false), ("Bultos", true), ("Kilos", true), ("Recibió / hora", false));
            for (var n = 0; n < r.Paradas.Count; n++)
            {
                var p = r.Paradas[n];
                t.Cell().Element(Celda).MinHeight(26).Text($"{n + 1}").FontSize(11).Bold();
                t.Cell().Element(Celda).Text(plan.Llegadas[n].Hora is { } h ? GuiaRecorridoOptimizador.Hora(h) : "—");
                t.Cell().Element(Celda).Text($"{p.Cuenta} · {p.Nombre}");
                t.Cell().Element(Celda).Column(i =>
                {
                    i.Item().Text(string.Join(" · ", new[] { p.Domicilio, p.Localidad }.Where(v => v.Length > 0)));
                    if (p.LugarEntrega.Length > 0) i.Item().Text($"Entrega: {p.LugarEntrega}").Italic();
                    if (p.Horarios.Count > 0) i.Item().Text($"Recibe: {Recibe(p, d.Guia.Fecha)}");
                    if (p.Indicaciones.Length > 0) i.Item().Text(p.Indicaciones).Bold();
                });
                t.Cell().Element(Celda).Text(string.Join("\n", p.Comprobantes.Select(Cpte)));
                t.Cell().Element(Celda).AlignRight().Text(C(p.Comprobantes.Sum(c => Bultos(d, c))));
                t.Cell().Element(Celda).AlignRight().Text(C(p.Comprobantes.Sum(c => c.Kilos)));
                t.Cell().Element(Celda).Text("");
            }
        });
        var tramos = GuiaRecorridoCalculo.Tramos(GuiaRecorridoCalculo.Lugar(r.Salida.Punto, r.Salida.Domicilio, r.Salida.Localidad), r.Paradas, r.Salida.Vuelve, GuiaRecorridoCalculo.ParadasPorQr, desdeElTelefono: true);
        if (tramos.Count == 0) return;
        col.Item().PaddingTop(12).PaddingBottom(4).Text("Abrir en Google Maps con la cámara del teléfono").Bold();
        using var qr = new QRCodeGenerator();
        foreach (var fila in tramos.Chunk(5))
            col.Item().ShowEntire().PaddingBottom(8).Row(row =>
            {
                foreach (var tramo in fila)
                {
                    using var codigo = qr.CreateQrCode(tramo.Url, QRCodeGenerator.ECCLevel.L);
                    using var png = new PngByteQRCode(codigo);
                    var imagen = png.GetGraphic(6);
                    row.ConstantItem(108).Column(i => { i.Item().Width(96).Image(imagen); i.Item().Width(96).AlignCenter().Text(tramo.Texto); });
                }
            });
    });

    private static void Consolidado(IContainer x, Datos d) => x.Table(t =>
    {
        t.ColumnsDefinition(cd => { cd.ConstantColumn(90); cd.RelativeColumn(); cd.ConstantColumn(40); cd.ConstantColumn(62); cd.ConstantColumn(56); cd.ConstantColumn(60); cd.ConstantColumn(50); });
        Cabeza(t, ("Artículo", false), ("Descripción", false), ("Unidad", false), ("Cantidad", true), ("Bultos", true), ("Kilos", true), ("m³", true));
        var filas = Consolidar(d.Articulos);
        foreach (var a in filas)
        {
            t.Cell().Element(Celda).Text(a.Articulo); t.Cell().Element(Celda).Text(a.Descripcion); t.Cell().Element(Celda).Text(a.Unidad);
            foreach (var v in new[] { a.Cantidad, a.Bultos, a.Kilos, a.M3 }) t.Cell().Element(Celda).AlignRight().Text(C(v));
        }
        t.Cell().ColumnSpan(3).Element(Pie).AlignRight().Text($"Totales · {(filas.Count == 1 ? "1 artículo" : $"{filas.Count} artículos")}").Bold();
        foreach (var v in new[] { filas.Sum(a => a.Cantidad), filas.Sum(a => a.Bultos), filas.Sum(a => a.Kilos), filas.Sum(a => a.M3) }) t.Cell().Element(Pie).AlignRight().Text(C(v)).Bold();
    });

    private static void CuentaCorriente(IContainer x, Datos d) => x.Column(col =>
    {
        if (d.SinFechaDeGuia) col.Item().PaddingBottom(4).Text($"No incluye los comprobantes del {F(d.Guia.Fecha)}.").Italic();
        if (d.Cuentas.Count == 0) { col.Item().Text("Los clientes de la guía no tienen saldo pendiente."); return; }
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(cd => { cd.ConstantColumn(60); cd.ConstantColumn(66); cd.RelativeColumn(); cd.ConstantColumn(90); cd.ConstantColumn(90); });
            Cabeza(t, ("Fecha", false), ("Vencimiento", false), ("Comprobante", false), ("Importe", true), ("Saldo", true));
            foreach (var g in d.Cuentas.GroupBy(c => c.Cuenta))
            {
                t.Cell().ColumnSpan(5).PaddingTop(6).PaddingHorizontal(3).Text($"{g.Key} · {g.First().Nombre}").Bold();
                foreach (var c in g)
                {
                    t.Cell().Element(Celda).Text(F(c.Fecha)); t.Cell().Element(Celda).Text(F(c.Vencimiento)); t.Cell().Element(Celda).Text($"{c.Tc} {GuiaCargaCalculo.Numero(c.Comprobante)}");
                    t.Cell().Element(Celda).AlignRight().Text(N(c.Importe)); t.Cell().Element(Celda).AlignRight().Text(N(c.Saldo));
                }
                t.Cell().ColumnSpan(4).Element(Pie).AlignRight().Text("Saldo del cliente").Bold(); t.Cell().Element(Pie).AlignRight().Text(N(g.Sum(c => c.Saldo))).Bold();
            }
            t.Cell().ColumnSpan(4).Element(Pie).AlignRight().Text("Saldo total").Bold(); t.Cell().Element(Pie).AlignRight().Text(N(d.Cuentas.Sum(c => c.Saldo))).Bold();
        });
    });

    // ── Excel ───────────────────────────────────────────────────────────────────────────────────

    internal static byte[] Excel(Datos d)
    {
        using var wb = new XLWorkbook();
        foreach (var r in Elegidos(d))
        {
            var ws = wb.Worksheets.Add(r switch { GuiaReporte.Guia => "Guía", GuiaReporte.Consolidado => "Consolidado", GuiaReporte.Recorrido => "Recorrido", _ => "Cuenta corriente" });
            ws.Cell(1, 1).Value = $"{Titulo(r)} N° {GuiaCargaCalculo.Numero(d.Guia.Comprobante)}{(d.Guia.Anulada ? " (ANULADA)" : "")}";
            ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
            ws.Cell(2, 1).Value = $"{d.Empresa} · Reparto {F(d.Guia.Fecha)} · Chofer {d.Guia.NombreChofer} · Vehículo {d.Guia.Vehiculo} · Precinto {d.Guia.Precinto}";
            ws.Cell(3, 1).Value = d.Guia.Observaciones;
            switch (r)
            {
                case GuiaReporte.Guia:
                    Hoja(ws, ["Comprobante", "Fecha", "Cuenta", "Cliente", "Domicilio", "Localidad", "Zona", "Cond. Vta.", "Estado", "Bultos", "Kilos", "m³", "Importe"], 10,
                        d.Guia.Comprobantes.Select(c => new object[]
                        {
                            Cpte(c), c.Fecha, c.Cuenta, c.Nombre, c.Domicilio, c.Localidad, c.Zona, c.Condicion, GuiaCargaCalculo.EstadoPago(c.Tc, c.Saldo, c.SaldoImporte),
                            Bultos(d, c), c.Kilos, c.M3, GuiaCargaCalculo.EsCredito(c.Tc) ? -c.Importe : c.Importe
                        }));
                    break;
                case GuiaReporte.Recorrido:
                    var llegadas = GuiaRecorridoOptimizador.Planificar(d.Recorrido!).Llegadas;
                    Hoja(ws, ["Parada", "Llega (estimado)", "Cuenta", "Cliente", "Domicilio", "Localidad", "Entrega", "Recibe", "Indicaciones", "Comprobantes", "Bultos", "Kilos"], 11,
                        d.Recorrido!.Paradas.Select((p, i) => new object[]
                        {
                            (i + 1).ToString(Ar), llegadas[i].Hora is { } h ? GuiaRecorridoOptimizador.Hora(h) : "", p.Cuenta, p.Nombre, p.Domicilio, p.Localidad, p.LugarEntrega, Recibe(p, d.Guia.Fecha), p.Indicaciones, string.Join(", ", p.Comprobantes.Select(Cpte)),
                            p.Comprobantes.Sum(c => Bultos(d, c)), p.Comprobantes.Sum(c => c.Kilos)
                        }));
                    break;
                case GuiaReporte.Consolidado:
                    Hoja(ws, ["Artículo", "Descripción", "Unidad", "Cantidad", "Bultos", "Kilos", "m³"], 4,
                        Consolidar(d.Articulos).Select(a => new object[] { a.Articulo, a.Descripcion, a.Unidad, a.Cantidad, a.Bultos, a.Kilos, a.M3 }));
                    break;
                default:
                    Hoja(ws, ["Cuenta", "Cliente", "Fecha", "Vencimiento", "Comprobante", "Importe", "Saldo"], 6,
                        d.Cuentas.Select(c => new object[] { c.Cuenta, c.Nombre, c.Fecha, (object?)c.Vencimiento ?? "", $"{c.Tc} {GuiaCargaCalculo.Numero(c.Comprobante)}", c.Importe, c.Saldo }));
                    break;
            }
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Hoja(IXLWorksheet ws, string[] columnas, int primeraSuma, IEnumerable<object[]> filas)
    {
        const int cabeza = 5;
        for (var i = 0; i < columnas.Length; i++) ws.Cell(cabeza, i + 1).Value = columnas[i];
        ws.Range(cabeza, 1, cabeza, columnas.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#1F3A5F")).Font.SetFontColor(XLColor.White);
        var row = cabeza + 1;
        foreach (var f in filas)
        {
            for (var i = 0; i < f.Length; i++)
            {
                var celda = ws.Cell(row, i + 1);
                celda.Value = f[i] switch { decimal n => n, DateTime t => t, var o => o.ToString() };
                if (f[i] is DateTime) celda.Style.DateFormat.Format = "dd/MM/yyyy";
                else if (f[i] is decimal) celda.Style.NumberFormat.Format = "#,##0.00";
            }
            row++;
        }
        if (row > cabeza + 1)
        {
            for (var i = primeraSuma; i <= columnas.Length; i++)
            {
                var letra = ws.Column(i).ColumnLetter();
                ws.Cell(row, i).FormulaA1 = $"SUM({letra}{cabeza + 1}:{letra}{row - 1})";
                ws.Cell(row, i).Style.NumberFormat.Format = "#,##0.00";
            }
            ws.Cell(row, 1).Value = "Totales";
            ws.Range(row, 1, row, columnas.Length).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        }
        ws.SheetView.FreezeRows(cabeza);
        ws.Columns().AdjustToContents(cabeza, 8, 60);
    }
}
