using System.Globalization;
using System.Net;
using System.Text;
using AlfaCore.Models;
using ClosedXML.Excel;

namespace AlfaCore.Services;

/// <summary>Columna de «Ver comprobantes» de compras: la misma definición sirve para la tabla, el Excel, el PDF y el orden en la base.</summary>
public sealed record CompraVisorColumna(string Clave, string Titulo, bool PorDefecto, Func<CompraConsultaFila, object?> Valor, string OrdenSql)
{
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");
    public bool Numerica => Clave is "total" or "neto" or "iva";

    public string Texto(CompraConsultaFila f) => Valor(f) switch
    {
        DateTime d => d.ToString(Clave == "carga" ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy", CultureInfo.InvariantCulture),
        decimal n => n.ToString("N2", Ar),
        { } v => v.ToString() ?? "",
        null => ""
    };
}

public static class CompraVisorExportador
{
    public static readonly IReadOnlyList<CompraVisorColumna> Columnas =
    [
        new("fecha", "Fecha", true, f => f.Fecha, "c.FECHA"),
        new("tipo", "Tipo", true, f => f.Tipo, "c.TC"),
        new("numero", "Número", true, f => f.Comprobante, "c.IDCOMPROBANTE"),
        new("proveedor", "Proveedor", true, f => f.Nombre, "c.NOMBRE"),
        new("cuenta", "Cuenta", false, f => f.Cuenta, "c.CUENTA"),
        new("cuit", "CUIT", false, f => f.Documento, "c.DOCUMENTONUMERO"),
        new("neto", "Neto gravado", false, f => f.NetoGravado, "c.NetoGravado"),
        new("iva", "IVA", false, f => f.Iva, "c.ImporteIva"),
        new("total", "Total", true, f => f.Total, "c.IMPORTE"),
        new("vencimiento", "Vencimiento", false, f => f.Vencimiento, "c.VENCIMIENTO"),
        new("unidad", "U. negocio", true, f => f.Unidad, "c.UNEGOCIO"),
        new("deposito", "Depósito", false, f => f.Deposito, "c.IdDeposito"),
        new("usuario", "Usuario", false, f => f.Usuario, "c.USUARIO"),
        new("carga", "Fecha de carga", false, f => f.FechaCarga, "c.FechaHora_Grabacion"),
        new("comentarios", "Comentarios", false, f => f.Comentarios, "c.COMENTARIOS"),
        new("origen", "Origen", true, f => f.Web ? "AlfaCore" : "Legacy", "CASE WHEN w.Id IS NULL THEN 0 ELSE 1 END")
    ];

    /// <summary>ORDER BY armado solo con expresiones de la lista de columnas: nunca con texto de la pantalla.</summary>
    public static string OrdenSql(string clave, bool descendente)
    {
        var columna = Columnas.FirstOrDefault(x => x.Clave == clave) ?? Columnas[0];
        var sentido = descendente ? "DESC" : "ASC";
        return $"{columna.OrdenSql} {sentido},c.ID {sentido}";
    }

    public static byte[] Excel(IReadOnlyList<CompraConsultaFila> filas, IReadOnlyList<CompraVisorColumna> columnas)
    {
        using var libro = new XLWorkbook();
        var hoja = libro.Worksheets.Add("Comprobantes");
        var conEstado = filas.Any(x => x.Anulada);
        for (var c = 0; c < columnas.Count; c++)
        {
            hoja.Cell(1, c + 1).Value = columnas[c].Titulo;
            if (columnas[c].Numerica) hoja.Column(c + 1).Style.NumberFormat.Format = "#,##0.00";
        }
        if (conEstado) hoja.Cell(1, columnas.Count + 1).Value = "Anulado";
        hoja.Row(1).Style.Font.Bold = true;
        for (var f = 0; f < filas.Count; f++)
        {
            for (var c = 0; c < columnas.Count; c++)
            {
                var celda = hoja.Cell(f + 2, c + 1);
                switch (columnas[c].Valor(filas[f]))
                {
                    case DateTime d:
                        celda.Value = d;
                        celda.Style.DateFormat.Format = columnas[c].Clave == "carga" ? "dd/MM/yyyy HH:mm" : "dd/MM/yyyy";
                        break;
                    case decimal n: celda.Value = n; break;
                    case { } v: celda.Value = v.ToString(); break;
                }
            }
            if (conEstado) hoja.Cell(f + 2, columnas.Count + 1).Value = filas[f].Anulada ? "Sí" : "No";
        }
        hoja.Columns().AdjustToContents(1, 60);
        hoja.SheetView.FreezeRows(1);
        using var archivo = new MemoryStream();
        libro.SaveAs(archivo);
        return archivo.ToArray();
    }

    public static string Html(IReadOnlyList<CompraConsultaFila> filas, IReadOnlyList<CompraVisorColumna> columnas, string filtros)
    {
        static string E(string v) => WebUtility.HtmlEncode(v);
        var html = new StringBuilder("<!doctype html><html><head><meta charset='utf-8'><style>@page{size:A4 landscape}body{font:9px Arial}table{width:100%;border-collapse:collapse}th,td{padding:4px;border-bottom:1px solid #ddd;text-align:left}thead{display:table-header-group}tr{break-inside:avoid}.n{text-align:right;white-space:nowrap}</style></head><body><h1>Comprobantes de compras</h1>");
        html.Append($"<p>{E(filtros)} · {filas.Count} comprobantes</p><table><thead><tr>");
        foreach (var c in columnas) html.Append($"<th{(c.Numerica ? " class='n'" : "")}>{E(c.Titulo)}</th>");
        html.Append("</tr></thead><tbody>");
        foreach (var f in filas)
        {
            html.Append("<tr>");
            foreach (var c in columnas)
                html.Append($"<td{(c.Numerica ? " class='n'" : "")}>{E(c.Texto(f))}{(f.Anulada && c.Clave == "numero" ? " (ANULADA)" : "")}</td>");
            html.Append("</tr>");
        }
        return html.Append("</tbody></table></body></html>").ToString();
    }
}
