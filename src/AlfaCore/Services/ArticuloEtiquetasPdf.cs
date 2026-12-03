using System.Globalization;
using System.Text;
using AlfaCore.Models;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using ZXing.OneD;

namespace AlfaCore.Services;

internal static class ArticuloEtiquetasPdf
{
    private const float PuntosPorMm = 72f / 25.4f;
    private const float PaddingPuntos = 4;
    internal const int ModulosSilencio = 10;
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    internal static byte[] Generar(ArticuloEtiquetaModelo modelo, ArticuloEtiquetaFormato formato,
        IReadOnlyList<ArticuloEtiquetaFila> filas, int copias)
    {
        formato.Validar();
        var gondola = modelo == ArticuloEtiquetaModelo.Gondola;
        var ancho = formato.Ancho * PuntosPorMm;
        var alto = formato.Alto * PuntosPorMm;
        var altoBarras = Math.Clamp(alto * .24f, 14, 32);
        var etiquetas = filas.Select(f => new Etiqueta(f, formato.Barras
                ? DibujarBarras(f, ancho - 2 * PaddingPuntos, altoBarras)
                : null))
            .SelectMany(e => Enumerable.Repeat(e, copias));
        var columnas = formato.Rollo ? 1 : Capacidad(210, formato.Ancho, formato.Margen, formato.Separacion);
        var renglones = formato.Rollo ? 1 : Capacidad(297, formato.Alto, formato.Margen, formato.Separacion);
        var separacion = formato.Rollo ? 0 : formato.Separacion * PuntosPorMm;
        var titulo = gondola ? "Etiquetas de góndola" : "Etiquetas de artículos";

        return Document.Create(documento =>
        {
            foreach (var tanda in etiquetas.Chunk(columnas * renglones))
            {
                documento.Page(pagina =>
                {
                    if (formato.Rollo)
                        pagina.Size(ancho, alto);
                    else
                    {
                        pagina.Size(210, 297, Unit.Millimetre);
                        pagina.Margin(formato.Margen, Unit.Millimetre);
                    }
                    pagina.DefaultTextStyle(t => t.FontSize(7));
                    pagina.Content().Column(contenido =>
                    {
                        contenido.Spacing(separacion);
                        foreach (var linea in tanda.Chunk(columnas))
                        {
                            contenido.Item().Height(alto).Row(fila =>
                            {
                                fila.Spacing(separacion);
                                foreach (var etiqueta in linea)
                                    Componer(fila.ConstantItem(ancho), etiqueta, formato, gondola, altoBarras);
                            });
                        }
                    });
                });
            }
        }).WithMetadata(new DocumentMetadata { Title = titulo }).GeneratePdf();
    }

    private static void Componer(IContainer container, Etiqueta etiqueta, ArticuloEtiquetaFormato formato, bool gondola, float altoBarras)
    {
        var item = etiqueta.Fila;
        container.ShowEntire().Padding(PaddingPuntos).AlignMiddle().Column(col =>
        {
            col.Item().AlignCenter().Text(string.IsNullOrWhiteSpace(item.Descripcion) ? item.Codigo : item.Descripcion)
                .ClampLines(formato.Alto < 27 ? 1 : 2).FontSize(formato.Alto < 30 ? 7 : 8.5f).SemiBold();
            if (formato.Precio)
                col.Item().AlignCenter().Text(item.Precio > 0 ? item.Precio.ToString("C2", Ar) : "Sin precio")
                    .ClampLines(1).FontSize(Math.Clamp(formato.Alto * (gondola ? .46f : .34f), 8, 22)).Bold();
            if (etiqueta.Barras is not null)
            {
                col.Item().Height(altoBarras).Svg(etiqueta.Barras).FitArea();
                col.Item().AlignCenter().Text(item.CodigoBarra).FontSize(6.5f);
            }
            if (formato.Codigo)
                col.Item().AlignCenter().Text($"Art. {item.Codigo}").ClampLines(1).FontSize(6.5f);
        });
    }

    internal static int Capacidad(int papel, int etiqueta, int margen, int separacion)
        => (papel - 2 * margen + separacion) / (etiqueta + separacion);

    internal static bool[] CodificarBarras(string codigo) => new Code128Writer().encode(codigo);

    private static string DibujarBarras(ArticuloEtiquetaFila articulo, float ancho, float alto)
    {
        var barras = CodificarBarras(articulo.CodigoBarra);
        var modulos = barras.Length + 2 * ModulosSilencio;
        if (ancho / (PuntosPorMm * modulos) < .19f)
            throw new ArticuloEtiquetaFormatoException(
                $"El código de barras del artículo {articulo.Codigo} necesita una etiqueta más ancha para que pueda leerse.");

        var svg = new StringBuilder(FormattableString.Invariant(
            $"""<svg xmlns="http://www.w3.org/2000/svg" width="{ancho:0.####}" height="{alto:0.####}" viewBox="0 0 {modulos} 1" preserveAspectRatio="none">"""));
        var i = 0;
        while (i < barras.Length)
        {
            if (!barras[i++])
                continue;
            var inicio = i - 1;
            while (i < barras.Length && barras[i])
                i++;
            svg.Append(FormattableString.Invariant($"""<rect x="{inicio + ModulosSilencio}" y="0" width="{i - inicio}" height="1" fill="black"/>"""));
        }
        return svg.Append("</svg>").ToString();
    }

    private sealed record Etiqueta(ArticuloEtiquetaFila Fila, string? Barras);
}
