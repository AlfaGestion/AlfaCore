using System.Globalization;
using AlfaCore.Models;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AlfaCore.Services;

/// <summary>
/// Informe de horas por cliente o por técnico, agrupado por día, semana, mes o año, en Excel y PDF.
/// <see cref="Armar"/> es puro (recibe los partes ya leídos) para poder probarlo sin base de datos.
/// </summary>
internal static class PartesHorasInformeExportador
{
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    internal static string FormatoMinutos(int minutos) => $"{minutos / 60}h {minutos % 60:00}m";
    private static decimal Horas(int minutos) => Math.Round(minutos / 60m, 2);

    internal static DateTime InicioSemana(DateTime fecha)
    {
        var dias = ((int)fecha.DayOfWeek + 6) % 7; // lunes = 0
        return fecha.Date.AddDays(-dias);
    }

    internal static (DateTime Orden, string Etiqueta) Periodo(DateTime fecha, ParteHoraInformeAgrupacion agrupacion)
    {
        switch (agrupacion)
        {
            case ParteHoraInformeAgrupacion.Dia:
                return (fecha.Date, fecha.ToString("ddd dd/MM/yyyy", Ar));
            case ParteHoraInformeAgrupacion.Semana:
                var lunes = InicioSemana(fecha);
                return (lunes, $"Semana del {lunes:dd/MM} al {lunes.AddDays(6):dd/MM/yyyy}");
            case ParteHoraInformeAgrupacion.Mes:
                var mes = new DateTime(fecha.Year, fecha.Month, 1);
                var texto = mes.ToString("MMMM yyyy", Ar);
                return (mes, char.ToUpper(texto[0], Ar) + texto[1..]);
            default:
                return (new DateTime(fecha.Year, 1, 1), fecha.Year.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string Tecnico(ParteHoraGridItemDto p)
        => !string.IsNullOrWhiteSpace(p.TecnicoNombre) ? p.TecnicoNombre.Trim() : (string.IsNullOrWhiteSpace(p.Usuario) ? "(sin técnico)" : p.Usuario.Trim());

    private static string Cliente(ParteHoraGridItemDto p)
        => string.IsNullOrWhiteSpace(p.ClienteCodigo) ? "(interno)" : $"{p.ClienteCodigo.Trim()} · {p.ClienteNombre.Trim()}";

    internal static bool Entra(string estado, ParteHoraInformeEstados filtro)
    {
        var e = (estado ?? string.Empty).Trim().ToUpperInvariant();
        return filtro switch
        {
            ParteHoraInformeEstados.Aprobados => e == ParteHoraEstadoKeys.Aprobado,
            ParteHoraInformeEstados.SinRechazados => e != ParteHoraEstadoKeys.Rechazado,
            _ => true
        };
    }

    internal static string TextoEstados(ParteHoraInformeEstados e) => e switch
    {
        ParteHoraInformeEstados.Aprobados => "Solo partes aprobados",
        ParteHoraInformeEstados.SinRechazados => "Aprobados, presentados y borradores (sin rechazados)",
        _ => "Todos los estados"
    };

    internal static string TextoAgrupacion(ParteHoraInformeAgrupacion a) => a switch
    {
        ParteHoraInformeAgrupacion.Dia => "por día",
        ParteHoraInformeAgrupacion.Semana => "por semana",
        ParteHoraInformeAgrupacion.Mes => "por mes",
        _ => "por año"
    };

    internal static ParteHoraInforme Armar(ParteHoraInformeRequest r, string sujeto, IEnumerable<ParteHoraGridItemDto> partes, bool truncado = false)
    {
        var lista = partes.Where(p => Entra(p.Estado, r.Estados)).OrderBy(p => p.Fecha).ThenBy(p => p.IdParteHora).ToList();

        var periodos = lista
            .GroupBy(p => Periodo(p.Fecha, r.Agrupacion))
            .OrderBy(g => g.Key.Orden)
            .Select(g => new ParteHoraInformePeriodo(g.Key.Etiqueta, g.ToList(),
                g.Sum(x => x.Minutos), g.Where(x => x.Facturable).Sum(x => x.Minutos), g.Where(x => x.Excedente).Sum(x => x.Minutos)))
            .ToList();

        var porCliente = r.Tipo == ParteHoraInformeTipo.Tecnico;
        var desglose = lista
            .GroupBy(p => porCliente ? Cliente(p) : Tecnico(p))
            .Select(g => new ParteHoraInformeResumen(g.Key, g.Key, g.Count(), g.Sum(x => x.Minutos),
                g.Where(x => x.Facturable).Sum(x => x.Minutos), g.Where(x => x.Excedente).Sum(x => x.Minutos)))
            .OrderByDescending(x => x.Minutos)
            .ToList();

        return new ParteHoraInforme
        {
            Titulo = porCliente ? "Informe de horas por técnico" : "Informe de horas por cliente",
            Sujeto = sujeto,
            Periodo = $"Del {r.Desde:dd/MM/yyyy} al {r.Hasta:dd/MM/yyyy}",
            EstadosTexto = TextoEstados(r.Estados),
            AgrupacionTexto = TextoAgrupacion(r.Agrupacion),
            Tipo = r.Tipo,
            Periodos = periodos,
            DesgloseTitulo = porCliente ? "Por cliente" : "Por técnico",
            Desglose = desglose,
            Partes = lista.Count,
            Minutos = lista.Sum(p => p.Minutos),
            MinutosFacturables = lista.Where(p => p.Facturable).Sum(p => p.Minutos),
            MinutosExcedentes = lista.Where(p => p.Excedente).Sum(p => p.Minutos),
            Truncado = truncado
        };
    }

    internal static string Quien(ParteHoraInforme i, ParteHoraGridItemDto p) => i.Tipo == ParteHoraInformeTipo.Tecnico ? Cliente(p) : Tecnico(p);
    internal static string QuienTitulo(ParteHoraInforme i) => i.Tipo == ParteHoraInformeTipo.Tecnico ? "Cliente" : "Técnico";
    private static string Tarea(ParteHoraGridItemDto p) => (p.Descripcion ?? string.Empty).Trim();
    private static string Ticket(ParteHoraGridItemDto p) => string.IsNullOrWhiteSpace(p.TicketCodigo) ? "" : p.TicketCodigo.Trim();

    private static string Tipo(string t) => (t ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        ParteHoraTipoTrabajoKeys.Soporte => "Soporte",
        ParteHoraTipoTrabajoKeys.Desarrollo => "Desarrollo",
        ParteHoraTipoTrabajoKeys.Implementacion => "Implementación",
        ParteHoraTipoTrabajoKeys.Capacitacion => "Capacitación",
        ParteHoraTipoTrabajoKeys.Reunion => "Reunión",
        ParteHoraTipoTrabajoKeys.Viaje => "Viaje",
        ParteHoraTipoTrabajoKeys.Interno => "Interno",
        _ => t ?? string.Empty
    };

    private static string Estado(string e) => (e ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        ParteHoraEstadoKeys.Borrador => "Borrador",
        ParteHoraEstadoKeys.Presentado => "Presentado",
        ParteHoraEstadoKeys.Aprobado => "Aprobado",
        ParteHoraEstadoKeys.Rechazado => "Rechazado",
        _ => e ?? string.Empty
    };

    private static string Pie(ParteHoraInforme i)
        => i.Truncado ? "El informe se cortó en el máximo de partes; achicá el período para ver el resto." : "";

    internal static byte[] Excel(ParteHoraInforme i)
    {
        using var wb = new XLWorkbook();
        var azul = XLColor.FromHtml("#1F3A5F");
        const string fHoras = "#,##0.00";

        // ── Hoja Resumen
        var rs = wb.Worksheets.Add("Resumen");
        rs.Cell(1, 1).Value = i.Titulo;
        rs.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        rs.Cell(2, 1).Value = i.Sujeto;
        rs.Cell(2, 1).Style.Font.SetBold();
        rs.Cell(3, 1).Value = $"{i.Periodo} · {i.AgrupacionTexto}";
        rs.Cell(4, 1).Value = $"{i.EstadosTexto} · generado el {DateTime.Now:dd/MM/yyyy HH:mm}";
        rs.Range(3, 1, 4, 1).Style.Font.SetFontColor(XLColor.Gray);

        var row = 6;
        void Encabezado(IXLWorksheet ws, int fila, params string[] cols)
        {
            for (var c = 0; c < cols.Length; c++) ws.Cell(fila, c + 1).Value = cols[c];
            ws.Range(fila, 1, fila, cols.Length).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(azul);
        }

        void Resumen(string titulo, IEnumerable<ParteHoraInformeResumen> filas, string colClave)
        {
            rs.Cell(row, 1).Value = titulo;
            rs.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(11);
            row++;
            Encabezado(rs, row, colClave, "Partes", "Horas", "Facturables", "Excedente");
            row++;
            foreach (var f in filas)
            {
                rs.Cell(row, 1).Value = f.Etiqueta;
                rs.Cell(row, 2).Value = f.Partes;
                rs.Cell(row, 3).Value = Horas(f.Minutos);
                rs.Cell(row, 4).Value = Horas(f.MinutosFacturables);
                rs.Cell(row, 5).Value = Horas(f.MinutosExcedentes);
                rs.Range(row, 3, row, 5).Style.NumberFormat.Format = fHoras;
                row++;
            }
            rs.Cell(row, 1).Value = "Total";
            rs.Cell(row, 2).Value = i.Partes;
            rs.Cell(row, 3).Value = Horas(i.Minutos);
            rs.Cell(row, 4).Value = Horas(i.MinutosFacturables);
            rs.Cell(row, 5).Value = Horas(i.MinutosExcedentes);
            rs.Range(row, 3, row, 5).Style.NumberFormat.Format = fHoras;
            rs.Range(row, 1, row, 5).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
            row += 2;
        }

        Resumen($"Horas {i.AgrupacionTexto}",
            i.Periodos.Select(p => new ParteHoraInformeResumen(p.Etiqueta, p.Etiqueta, p.Partes.Count, p.Minutos, p.MinutosFacturables, p.MinutosExcedentes)),
            "Período");
        if (i.Desglose.Count > 0) Resumen(i.DesgloseTitulo, i.Desglose, QuienTitulo(i));
        if (Pie(i).Length > 0) { rs.Cell(row, 1).Value = Pie(i); rs.Cell(row, 1).Style.Font.SetFontColor(XLColor.Red); }
        rs.Column(1).Width = 46;
        rs.Columns(2, 5).Width = 13;

        // ── Hoja Detalle (plana, con filtro)
        var ds = wb.Worksheets.Add("Detalle");
        string[] cab = ["Período", "Fecha", QuienTitulo(i), "Ticket", "Tipo", "Tarea", "Horas", "Facturable", "Excedente", "Estado"];
        Encabezado(ds, 1, cab);
        var f2 = 2;
        foreach (var per in i.Periodos)
            foreach (var p in per.Partes)
            {
                ds.Cell(f2, 1).Value = per.Etiqueta;
                ds.Cell(f2, 2).Value = p.Fecha; ds.Cell(f2, 2).Style.DateFormat.Format = "dd/MM/yyyy";
                ds.Cell(f2, 3).Value = Quien(i, p);
                ds.Cell(f2, 4).Value = Ticket(p);
                ds.Cell(f2, 5).Value = Tipo(p.TipoTrabajo);
                ds.Cell(f2, 6).Value = Tarea(p);
                ds.Cell(f2, 7).Value = Horas(p.Minutos); ds.Cell(f2, 7).Style.NumberFormat.Format = fHoras;
                ds.Cell(f2, 8).Value = p.Facturable ? "Sí" : "No";
                ds.Cell(f2, 9).Value = p.Excedente ? "Sí" : "No";
                ds.Cell(f2, 10).Value = Estado(p.Estado);
                f2++;
            }
        if (f2 > 2)
        {
            ds.Cell(f2, 6).Value = "Total";
            ds.Cell(f2, 7).Value = Horas(i.Minutos);
            ds.Cell(f2, 7).Style.NumberFormat.Format = fHoras;
            ds.Range(f2, 6, f2, 7).Style.Font.SetBold();
            ds.Range(f2, 1, f2, cab.Length).Style.Border.SetTopBorder(XLBorderStyleValues.Thin);
            ds.Range(1, 1, f2 - 1, cab.Length).SetAutoFilter();
        }
        ds.SheetView.FreezeRows(1);
        ds.Columns().AdjustToContents(8, 50);
        ds.Column(6).Width = 70;
        ds.Column(6).Style.Alignment.SetWrapText(true);
        ds.Column(6).Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    internal static byte[] Pdf(ParteHoraInforme i)
    {
        var generado = DateTime.Now;
        IContainer Celda(IContainer x) => x.BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).PaddingHorizontal(3);
        IContainer Total(IContainer x) => x.BorderTop(1).BorderColor(Colors.Grey.Darken2).PaddingVertical(3).PaddingHorizontal(3);
        static IContainer Cab(IContainer x) => x.Background(Colors.Blue.Darken4).PaddingVertical(3).PaddingHorizontal(3);

        void TablaResumen(ColumnDescriptor c, string titulo, string colClave, IEnumerable<ParteHoraInformeResumen> filas)
        {
            c.Item().PaddingTop(10).Text(titulo).FontSize(10).Bold();
            c.Item().Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.ConstantColumn(50); cd.ConstantColumn(70); cd.ConstantColumn(70); cd.ConstantColumn(70); });
                t.Header(h =>
                {
                    h.Cell().Element(Cab).Text(colClave).FontColor(Colors.White).Bold();
                    foreach (var tx in new[] { "Partes", "Horas", "Facturables", "Excedente" })
                        h.Cell().Element(Cab).AlignRight().Text(tx).FontColor(Colors.White).Bold();
                });
                foreach (var f in filas)
                {
                    t.Cell().Element(Celda).Text(f.Etiqueta);
                    t.Cell().Element(Celda).AlignRight().Text(f.Partes.ToString(Ar));
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(f.Minutos));
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(f.MinutosFacturables));
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(f.MinutosExcedentes));
                }
                t.Cell().Element(Total).Text("Total").Bold();
                t.Cell().Element(Total).AlignRight().Text(i.Partes.ToString(Ar)).Bold();
                t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(i.Minutos)).Bold();
                t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(i.MinutosFacturables)).Bold();
                t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(i.MinutosExcedentes)).Bold();
            });
        }

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(28);
            page.DefaultTextStyle(x => x.FontSize(8.5f));
            page.Header().PaddingBottom(8).Column(c =>
            {
                c.Item().Text(i.Titulo).FontSize(15).Bold();
                c.Item().Text(i.Sujeto).FontSize(11).Bold();
                c.Item().Text($"{i.Periodo} · {i.AgrupacionTexto}").FontColor(Colors.Grey.Darken2);
                c.Item().Text($"{i.EstadosTexto} · generado el {generado:dd/MM/yyyy HH:mm}").FontColor(Colors.Grey.Darken1);
            });
            page.Content().Column(c =>
            {
                if (i.Partes == 0)
                {
                    c.Item().PaddingTop(12).Text("No hay partes de horas para ese período y esos filtros.");
                    return;
                }

                TablaResumen(c, $"Horas {i.AgrupacionTexto}", "Período",
                    i.Periodos.Select(p => new ParteHoraInformeResumen(p.Etiqueta, p.Etiqueta, p.Partes.Count, p.Minutos, p.MinutosFacturables, p.MinutosExcedentes)));
                if (i.Desglose.Count > 1) TablaResumen(c, i.DesgloseTitulo, QuienTitulo(i), i.Desglose);

                c.Item().PaddingTop(14).Text("Detalle").FontSize(10).Bold();
                foreach (var per in i.Periodos)
                {
                    c.Item().PaddingTop(8).Text($"{per.Etiqueta} — {FormatoMinutos(per.Minutos)}").Bold().FontColor(Colors.Blue.Darken4);
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.ConstantColumn(50); cd.RelativeColumn(1.6f); cd.ConstantColumn(34); cd.RelativeColumn(4); cd.ConstantColumn(48); cd.ConstantColumn(54); });
                        t.Header(h =>
                        {
                            h.Cell().Element(Cab).Text("Fecha").FontColor(Colors.White).Bold();
                            h.Cell().Element(Cab).Text(QuienTitulo(i)).FontColor(Colors.White).Bold();
                            h.Cell().Element(Cab).Text("Ticket").FontColor(Colors.White).Bold();
                            h.Cell().Element(Cab).Text("Tarea").FontColor(Colors.White).Bold();
                            h.Cell().Element(Cab).AlignRight().Text("Horas").FontColor(Colors.White).Bold();
                            h.Cell().Element(Cab).Text("Estado").FontColor(Colors.White).Bold();
                        });
                        foreach (var p in per.Partes)
                        {
                            t.Cell().Element(Celda).Text(p.Fecha.ToString("dd/MM/yy"));
                            t.Cell().Element(Celda).Text(Quien(i, p));
                            t.Cell().Element(Celda).Text(Ticket(p));
                            t.Cell().Element(Celda).Text($"{Tipo(p.TipoTrabajo)}{(Tarea(p).Length > 0 ? " · " + Tarea(p) : "")}");
                            t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(p.Minutos));
                            t.Cell().Element(Celda).Text(Estado(p.Estado));
                        }
                        t.Cell().ColumnSpan(4).Element(Total).AlignRight().Text("Subtotal").Bold();
                        t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(per.Minutos)).Bold();
                        t.Cell().Element(Total).Text("");
                    });
                }
                if (Pie(i).Length > 0) c.Item().PaddingTop(8).Text(Pie(i)).FontColor(Colors.Red.Darken2);
            });
            page.Footer().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
        })).GeneratePdf();
    }

    // ── Consumo por cliente (control de la bolsa de horas)

    private static int Incluido(ParteHoraResumenClienteDto c) => c.MinutosIncluidos + c.ToleranciaMinutos;

    internal static byte[] ConsumoExcel(IReadOnlyList<ParteHoraResumenClienteDto> clientes, string periodo)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Consumo");
        ws.Cell(1, 1).Value = "Consumo de horas por cliente";
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        ws.Cell(2, 1).Value = $"{periodo} · generado el {DateTime.Now:dd/MM/yyyy HH:mm}";
        ws.Cell(2, 1).Style.Font.SetFontColor(XLColor.Gray);

        string[] cab = ["Código", "Cliente", "Trabajado", "Facturable", "Incluido en la bolsa", "Excedente", "Costo interno", "Tickets"];
        for (var c = 0; c < cab.Length; c++) ws.Cell(4, c + 1).Value = cab[c];
        ws.Range(4, 1, 4, cab.Length).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#1F3A5F"));
        var row = 5;
        foreach (var c in clientes)
        {
            ws.Cell(row, 1).Value = c.ClienteCodigo.Trim();
            ws.Cell(row, 2).Value = c.ClienteNombre.Trim();
            ws.Cell(row, 3).Value = Horas(c.MinutosTrabajados);
            ws.Cell(row, 4).Value = Horas(c.MinutosFacturables);
            ws.Cell(row, 5).Value = Horas(Incluido(c));
            ws.Cell(row, 6).Value = Horas(c.MinutosExcedentes);
            ws.Cell(row, 7).Value = c.CostoInterno;
            ws.Cell(row, 8).Value = c.Tickets;
            ws.Range(row, 3, row, 6).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, 7).Style.NumberFormat.Format = "#,##0.00";
            row++;
        }
        ws.Cell(row, 2).Value = "Total";
        ws.Cell(row, 3).Value = Horas(clientes.Sum(c => c.MinutosTrabajados));
        ws.Cell(row, 4).Value = Horas(clientes.Sum(c => c.MinutosFacturables));
        ws.Cell(row, 6).Value = Horas(clientes.Sum(c => c.MinutosExcedentes));
        ws.Cell(row, 7).Value = clientes.Sum(c => c.CostoInterno);
        ws.Cell(row, 8).Value = clientes.Sum(c => c.Tickets);
        ws.Range(row, 3, row, 7).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(row, 1, row, cab.Length).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        ws.Range(4, 1, row - 1, cab.Length).SetAutoFilter();
        ws.SheetView.FreezeRows(4);
        ws.Columns().AdjustToContents(8, 50);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    internal static byte[] ConsumoPdf(IReadOnlyList<ParteHoraResumenClienteDto> clientes, string periodo)
    {
        IContainer Celda(IContainer x) => x.BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).PaddingHorizontal(3);
        IContainer Total(IContainer x) => x.BorderTop(1).BorderColor(Colors.Grey.Darken2).PaddingVertical(3).PaddingHorizontal(3);
        static IContainer Cab(IContainer x) => x.Background(Colors.Blue.Darken4).PaddingVertical(3).PaddingHorizontal(3);
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(28);
            page.DefaultTextStyle(x => x.FontSize(8.5f));
            page.Header().PaddingBottom(8).Column(c =>
            {
                c.Item().Text("Consumo de horas por cliente").FontSize(15).Bold();
                c.Item().Text(periodo).FontColor(Colors.Grey.Darken2);
                c.Item().Text($"Generado el {DateTime.Now:dd/MM/yyyy HH:mm}").FontColor(Colors.Grey.Darken1);
            });
            page.Content().Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.RelativeColumn(4); cd.ConstantColumn(62); cd.ConstantColumn(62); cd.ConstantColumn(72); cd.ConstantColumn(62); cd.ConstantColumn(72); cd.ConstantColumn(44); });
                t.Header(h =>
                {
                    h.Cell().Element(Cab).Text("Cliente").FontColor(Colors.White).Bold();
                    foreach (var tx in new[] { "Trabajado", "Facturable", "Incluido", "Excedente", "Costo interno", "Tickets" })
                        h.Cell().Element(Cab).AlignRight().Text(tx).FontColor(Colors.White).Bold();
                });
                foreach (var c in clientes)
                {
                    t.Cell().Element(Celda).Text($"{c.ClienteCodigo.Trim()} · {c.ClienteNombre.Trim()}");
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(c.MinutosTrabajados));
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(c.MinutosFacturables));
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(Incluido(c)));
                    t.Cell().Element(Celda).AlignRight().Text(FormatoMinutos(c.MinutosExcedentes));
                    t.Cell().Element(Celda).AlignRight().Text(c.CostoInterno.ToString("N2", Ar));
                    t.Cell().Element(Celda).AlignRight().Text(c.Tickets.ToString(Ar));
                }
                t.Cell().Element(Total).Text("Total").Bold();
                t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(clientes.Sum(c => c.MinutosTrabajados))).Bold();
                t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(clientes.Sum(c => c.MinutosFacturables))).Bold();
                t.Cell().Element(Total).Text("");
                t.Cell().Element(Total).AlignRight().Text(FormatoMinutos(clientes.Sum(c => c.MinutosExcedentes))).Bold();
                t.Cell().Element(Total).AlignRight().Text(clientes.Sum(c => c.CostoInterno).ToString("N2", Ar)).Bold();
                t.Cell().Element(Total).AlignRight().Text(clientes.Sum(c => c.Tickets).ToString(Ar)).Bold();
            });
            page.Footer().AlignRight().Text(x => { x.Span("Página "); x.CurrentPageNumber(); x.Span(" de "); x.TotalPages(); });
        })).GeneratePdf();
    }
}
