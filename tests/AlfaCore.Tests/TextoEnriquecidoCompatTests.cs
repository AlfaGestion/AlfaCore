using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class TextoEnriquecidoCompatTests
{
    [Fact]
    public void HtmlSimpleQuedaComoTexto()
    {
        var texto = TextoEnriquecidoCompat.NormalizarComoTextoPlano("<p>Hola</p><p>Mundo</p>");
        Assert.Equal("Hola\n\nMundo", texto);
    }

    [Fact]
    public void HtmlEscapadoDentroDeHtmlTambienSeLimpia()
    {
        // Así llegan algunas observaciones: el HTML del editor guardado escapado dentro de otro párrafo.
        var texto = TextoEnriquecidoCompat.NormalizarComoTextoPlano(
            "<p>&lt;p&gt;EL SOFTWARE ES EL SIGUIENTE&lt;/p&gt;&lt;p&gt;https://ejemplo.com/&lt;br&gt;otra línea&lt;/p&gt;</p>");

        Assert.DoesNotContain("<", texto);
        Assert.Contains("EL SOFTWARE ES EL SIGUIENTE", texto);
        Assert.Contains("https://ejemplo.com/", texto);
        Assert.Contains("otra línea", texto);
    }

    [Fact]
    public void TextoPlanoConSignosNoSeToca()
    {
        const string original = "Precio < 100 y &lt; no es una etiqueta";
        Assert.Equal(original, TextoEnriquecidoCompat.NormalizarComoTextoPlano(original));
    }
}
