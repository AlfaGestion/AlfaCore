using AlfaCore.Models;
using AlfaCore.Services;
using QuestPDF.Infrastructure;
using Xunit;
using ZXing.Common;
using ZXing.OneD;

namespace AlfaCore.Tests;

public sealed class ArticuloEtiquetasTests
{
    [Theory]
    [InlineData("0001234567890")]
    [InlineData("ALFA-42")]
    public void ElCodigoDeBarrasConservaLosCaracteresDelMaestro(string codigo)
    {
        var modulos = ArticuloEtiquetasPdf.CodificarBarras(codigo);
        var margen = ArticuloEtiquetasPdf.ModulosSilencio;
        var fila = new BitArray(modulos.Length + 2 * margen);
        for (var i = 0; i < modulos.Length; i++)
            fila[margen + i] = modulos[i];

        Assert.Equal(codigo, new Code128Reader().decodeRow(0, fila, null).Text);
    }

    [Theory]
    [InlineData(ArticuloEtiquetaModelo.Articulo, false, false)]
    [InlineData(ArticuloEtiquetaModelo.Gondola, false, false)]
    [InlineData(ArticuloEtiquetaModelo.Gondola, true, true)]
    public void GeneraUnPdfAunConDescripcionLargaYCopias(ArticuloEtiquetaModelo modelo, bool rollo, bool minimo)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var formato = ArticuloEtiquetaFormato.Predeterminado(modelo);
        formato.Rollo = rollo;
        if (minimo)
        {
            formato.Ancho = 38;
            formato.Alto = 24;
        }

        var pdf = ArticuloEtiquetasPdf.Generar(modelo, formato,
            [new() { Codigo = "0012", Descripcion = string.Concat(Enumerable.Repeat("Agua mineral sin gas, botella retornable ", 3)),
                CodigoBarra = "0001234567890", Precio = 6200 }], 2);

        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        var paginas = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.ASCII.GetString(pdf), @"/Type\s*/Page\b").Count;
        Assert.Equal(rollo ? 2 : 1, paginas);
    }

    [Fact]
    public void ElModeloNoAdmiteUnaEtiquetaQueNoEntraEnA4()
        => Assert.Throws<ArticuloEtiquetaFormatoException>(() => new ArticuloEtiquetaFormato { Ancho = 200, Margen = 10 }.Validar());

    [Fact]
    public void UnaTandaPuedeAcotarPorHoraPeroNoInvertirElRango()
    {
        var desde = new DateTime(2026, 12, 3, 10, 0, 0);
        var filtro = new ArticuloEtiquetaFiltro { SoloCambios = true, Desde = desde, Hasta = desde.AddHours(2) };
        ArticuloEtiquetasService.ValidarFiltro(filtro);
        Assert.ThrowsAny<InvalidOperationException>(() => ArticuloEtiquetasService.ValidarFiltro(filtro with { Hasta = desde }));
    }

    [Theory]
    [InlineData("SI", true)]
    [InlineData("1", true)]
    [InlineData("NO", false)]
    [InlineData("", false)]
    public void LaBaseUsaListasSoloSiLaConfiguracionLoIndica(string valor, bool esperado)
        => Assert.Equal(esperado, ArticuloEtiquetasService.UsaListas(new Dictionary<string, string> { ["USALISTASDEPRECIOS"] = valor }));
}
