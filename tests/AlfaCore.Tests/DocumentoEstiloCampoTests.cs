using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Tamaño de letra y negrita por campo (columna) del renglón del artículo, y negrita por bloque.</summary>
public class DocumentoEstiloCampoTests
{
    private static FacturaDocumentData Datos() => new()
    {
        Comprobante = new() { TipoDocumento = TiposDocumentoCore.FacturaC, Tc = "FC", Letra = "C", PuntoVenta = "0010", Numero = "00000558" },
        Items = [new FacturaDocumentItemData { Codigo = "A1", Descripcion = "ARTICULO UNO", Cantidad = 2, PrecioUnitario = 10, Subtotal = 20 }]
    };

    private static DocumentBlockDefinition Items(DocumentTemplateDefinition d)
        => d.Blocks.First(x => x.Type == TiposBloqueDocumento.Items);

    [Fact]
    public void Columna_ConTamanioYNegrita_SeAplicaSoloASuCelda()
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("C");
        var descripcion = Items(definicion).Columns.First(x => x.Field == "Descripcion");
        descripcion.FontSizePt = 14;
        descripcion.Bold = true;

        var html = new DocumentRenderer().RenderFactura(definicion, Datos());

        Assert.Contains("data-field=\"Descripcion\" class=\"\" style=\"font-size:14pt;font-weight:700;\">ARTICULO UNO</td>", html);
        Assert.DoesNotContain("data-field=\"Codigo\" class=\"\" style=", html);
    }

    [Fact]
    public void PlantillaSinEstiloPorColumna_NoCambiaElHtml()
    {
        var html = new DocumentRenderer().RenderFactura(DocumentTemplateDefinition.CrearFacturaEstandar("C"), Datos());
        Assert.DoesNotContain("font-weight:700;\">ARTICULO", html);
        Assert.Contains("data-field=\"Descripcion\" class=\"\">ARTICULO UNO</td>", html);
    }

    [Fact]
    public void NegritaDeBloqueDetalle_SeAplicaALaTabla()
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("C");
        Items(definicion).Bold = true;
        var html = new DocumentRenderer().RenderFactura(definicion, Datos());
        Assert.Contains("<table class=\"items\" style=\"font-weight:700;\">", html);
    }

    [Fact]
    public void EstiloDeColumna_SobreviveAlGuardadoEnJson()
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("C");
        Items(definicion).Columns[0].FontSizePt = 11;
        Items(definicion).Columns[0].Bold = true;
        var json = System.Text.Json.JsonSerializer.Serialize(definicion);
        var vuelta = System.Text.Json.JsonSerializer.Deserialize<DocumentTemplateDefinition>(json)!;
        Assert.Equal(11m, Items(vuelta).Columns[0].FontSizePt);
        Assert.True(Items(vuelta).Columns[0].Bold);
    }
}
