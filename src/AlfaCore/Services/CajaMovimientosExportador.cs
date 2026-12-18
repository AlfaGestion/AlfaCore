using System.Globalization;
using AlfaCore.Models;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AlfaCore.Services;

/// <summary>Datos de una exportación del listado de Movimientos de caja y bancos.</summary>
internal sealed record CajaMovimientosExportacion(CajaMovimientoPagina Pagina, string Filtros, bool ConImputacion,
    IReadOnlyDictionary<string, string> Cajas, bool Truncado);

/// <summary>
/// Excel y PDF del listado de Movimientos de caja y bancos: las mismas columnas que la pantalla (Fecha, Comprobante, Concepto, Medios,
/// Caja, Ingresos, Egresos, Usuario) y, si se pidió, un renglón por cuenta de imputación debajo de cada comprobante. La imputación va
/// del lado opuesto al medio: el debe (lo que se pagó: un gasto) en la columna Egresos y el haber (de dónde vino lo cobrado) en Ingresos.
/// </summary>
internal static class CajaMovimientosExportador
{
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");
    internal const string Titulo = "Movimientos de caja y bancos";

    internal static string Medios(CajaMovimientoResumen m)
    {
        var claves = m.MediosClaves.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(", ", CajaMovimientosCalculo.GruposMedio.Where(g => claves.Contains(g.Clave)).Select(g => g.Nombre));
    }

    private static string Caja(CajaMovimientosExportacion d, string codigo)
        => codigo.Length == 0 ? "" : d.Cajas.TryGetValue(codigo, out var n) && n.Length > 0 ? $"{codigo} · {n}" : codigo;

    private static string Pie(CajaMovimientosExportacion d)
        => $"{d.Pagina.Total} comprobantes" + (d.Truncado ? $" (se exportaron los primeros {d.Pagina.Filas.Count}; achicá el período para ver el resto)" : "");

    internal static byte[] Excel(CajaMovimientosExportacion d)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Movimientos");
        ws.Cell(1, 1).Value = Titulo;
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        ws.Cell(2, 1).Value = d.Filtros;
        ws.Cell(3, 1).Value = $"{Pie(d)} · generado el {DateTime.Now:dd/MM/yyyy HH:mm}";
        ws.Range(2, 1, 3, 1).Style.Font.SetFontColor(XLColor.Gray);

        string[] headers = ["Fecha", "Comprobante", "Concepto", "Medios", "Caja", "Ingresos", "Egresos", "Usuario"];
        var row = 5;
        for (var i = 0; i < headers.Length; i++) ws.Cell(row, i + 1).Value = headers[i];
        var h = ws.Range(row, 1, row, headers.Length);
        h.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#1F3A5F")).Font.SetFontColor(XLColor.White);
        row++;
        const string formato = "#,##0.00";
        foreach (var m in d.Pagina.Filas)
        {
            ws.Cell(row, 1).Value = m.Fecha; ws.Cell(row, 1).Style.DateFormat.Format = "dd/MM/yyyy";
            ws.Cell(row, 2).Value = $"{m.Tc} {m.Comprobante}";
            ws.Cell(row, 3).Value = m.Detalle;
            ws.Cell(row, 4).Value = Medios(m);
            ws.Cell(row, 5).Value = Caja(d, m.Caja);
            if (m.Ingresos != 0) ws.Cell(row, 6).Value = m.Ingresos;
            if (m.Egresos != 0) ws.Cell(row, 7).Value = m.Egresos;
            ws.Cell(row, 8).Value = m.Usuario;
            ws.Range(row, 6, row, 7).Style.NumberFormat.Format = formato;
            if (d.ConImputacion) ws.Range(row, 1, row, 8).Style.Font.SetBold();
            row++;
            if (!d.ConImputacion) continue;
            foreach (var l in m.Imputacion)
            {
                ws.Cell(row, 3).Value = $"   {l.Cuenta} · {l.Nombre}";
                ws.Cell(row, 4).Value = "Imputación";
                if (l.Haber != 0) ws.Cell(row, 6).Value = l.Haber;
                if (l.Debe != 0) ws.Cell(row, 7).Value = l.Debe;
                ws.Range(row, 6, row, 7).Style.NumberFormat.Format = formato;
                ws.Range(row, 1, row, 8).Style.Font.SetItalic().Font.SetFontColor(XLColor.FromHtml("#555555"));
                row++;
            }
        }
        ws.Cell(row, 5).Value = "Totales";
        ws.Cell(row, 6).Value = d.Pagina.TotalIngresos;
        ws.Cell(row, 7).Value = d.Pagina.TotalEgresos;
        ws.Range(row, 5, row, 7).Style.Font.SetBold().NumberFormat.Format = formato;
        ws.Range(row, 1, row, 8).Style.Border.SetTopBorder(XLBorderStyleValues.Thin);
        ws.SheetView.FreezeRows(5);
        ws.Range(5, 1, row - 1, 8).SetAutoFilter();
        ws.Columns().AdjustToContents(8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    internal static byte[] Pdf(CajaMovimientosExportacion d)
    {
        string N(decimal v) => v == 0 ? "" : v.ToString("N2", Ar);
        var generado = DateTime.Now;
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(24);
            page.DefaultTextStyle(x => x.FontSize(8));
            page.Header().PaddingBottom(8).Column(c =>
            {
                c.Item().Text(Titulo).FontSize(14).Bold();
                c.Item().Text(d.Filtros).FontColor(Colors.Grey.Darken2);
                c.Item().Text($"{Pie(d)} · generado el {generado:dd/MM/yyyy HH:mm}").FontColor(Colors.Grey.Darken1);
            });
            page.Content().Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(52); cd.ConstantColumn(98); cd.RelativeColumn(3); cd.RelativeColumn(1.4f); cd.RelativeColumn(1.2f);
                    cd.ConstantColumn(72); cd.ConstantColumn(72); cd.RelativeColumn(0.9f);
                });
                t.Header(hd =>
                {
                    foreach (var (texto, derecha) in new[] { ("Fecha", false), ("Comprobante", false), ("Concepto", false), ("Medios", false), ("Caja", false), ("Ingresos", true), ("Egresos", true), ("Usuario", false) })
                    {
                        var cell = hd.Cell().Background(Colors.Blue.Darken4).PaddingVertical(3).PaddingHorizontal(3);
                        (derecha ? cell.AlignRight() : cell).Text(texto).FontColor(Colors.White).Bold();
                    }
                });
                foreach (var m in d.Pagina.Filas)
                {
                    IContainer Celda(IContainer x) => x.BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).PaddingHorizontal(3);
                    t.Cell().Element(Celda).Text(m.Fecha.ToString("dd/MM/yyyy"));
                    t.Cell().Element(Celda).Text($"{m.Tc} {m.Comprobante}");
                    t.Cell().Element(Celda).Text(m.Detalle);
                    t.Cell().Element(Celda).Text(Medios(m));
                    t.Cell().Element(Celda).Text(Caja(d, m.Caja));
                    t.Cell().Element(Celda).AlignRight().Text(N(m.Ingresos));
                    t.Cell().Element(Celda).AlignRight().Text(N(m.Egresos));
                    t.Cell().Element(Celda).Text(m.Usuario);
                    if (!d.ConImputacion) continue;
                    foreach (var l in m.Imputacion)
                    {
                        IContainer Sub(IContainer x) => x.PaddingVertical(1).PaddingHorizontal(3);
                        t.Cell().ColumnSpan(2).Element(Sub).Text("");
                        t.Cell().ColumnSpan(2).Element(Sub).PaddingLeft(10).Text($"↳ {l.Cuenta} · {l.Nombre}").Italic().FontColor(Colors.Grey.Darken2);
                        t.Cell().Element(Sub).Text("");
                        t.Cell().Element(Sub).AlignRight().Text(N(l.Haber)).Italic().FontColor(Colors.Grey.Darken2);
                        t.Cell().Element(Sub).AlignRight().Text(N(l.Debe)).Italic().FontColor(Colors.Grey.Darken2);
                        t.Cell().Element(Sub).Text("");
                    }
                }
                IContainer Total(IContainer x) => x.BorderTop(1).BorderColor(Colors.Grey.Darken2).PaddingVertical(3).PaddingHorizontal(3);
                t.Cell().ColumnSpan(5).Element(Total).AlignRight().Text("Totales").Bold();
                t.Cell().Element(Total).AlignRight().Text(d.Pagina.TotalIngresos.ToString("N2", Ar)).Bold();
                t.Cell().Element(Total).AlignRight().Text(d.Pagina.TotalEgresos.ToString("N2", Ar)).Bold();
                t.Cell().Element(Total).Text("");
            });
            page.Footer().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
        })).GeneratePdf();
    }
}
