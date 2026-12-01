using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Bloque «Forma de pago» de la unidad de negocio en el cuerpo de la factura (como el legacy).</summary>
public class DocumentFormaPagoTests
{
    private static DocumentBlockDefinition? Bloque(DocumentTemplateDefinition d)
        => d.Blocks.FirstOrDefault(x => x.Type == TiposBloqueDocumento.FormaPago);

    [Theory]
    [InlineData(TiposDocumentoCore.FacturaA, true)]
    [InlineData(TiposDocumentoCore.FacturaB, true)]
    [InlineData(TiposDocumentoCore.FacturaC, true)]
    [InlineData(TiposDocumentoCore.NotaCreditoC, false)]
    [InlineData(TiposDocumentoCore.NotaDebitoA, false)]
    [InlineData(TiposDocumentoCore.CobranzaProforma, false)]
    public void PlantillaSinBloque_LoRecibeDespuesDelDetalle_VisibleSoloEnFacturas(string tipo, bool visible)
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("C").AsegurarFormaPago(tipo);
        var bloque = Bloque(definicion);
        Assert.NotNull(bloque);
        Assert.Equal(visible, bloque!.Visible);
        var items = definicion.Blocks.FindIndex(x => x.Type == TiposBloqueDocumento.Items);
        Assert.Equal(items + 1, definicion.Blocks.IndexOf(bloque));
    }

    [Fact]
    public void PlantillaQueYaLoTiene_RespetaLaEleccionDelDisenador()
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("A").AsegurarFormaPago(TiposDocumentoCore.FacturaA);
        Bloque(definicion)!.Visible = false;
        definicion.AsegurarFormaPago(TiposDocumentoCore.FacturaA);
        Assert.Single(definicion.Blocks, x => x.Type == TiposBloqueDocumento.FormaPago);
        Assert.False(Bloque(definicion)!.Visible);
    }

    [Theory]
    [InlineData(TiposDocumentoCore.Cotizacion)]
    [InlineData(TiposDocumentoCore.OrdenPago)]
    [InlineData(TiposDocumentoCore.RemitoR)]
    public void OtrosDocumentos_NoRecibenElBloque(string tipo)
        => Assert.Null(Bloque(DocumentTemplateDefinition.CrearCotizacionEstandar().AsegurarFormaPago(tipo)));

    private static FacturaDocumentData Datos(string formaPago) => new()
    {
        Comprobante = new() { TipoDocumento = TiposDocumentoCore.FacturaC, Tc = "FC", Letra = "C", PuntoVenta = "0010", Numero = "00000558" },
        FormaPago = formaPago
    };

    [Fact]
    public void Factura_ImprimeLaFormaDePagoConSaltosDeLinea()
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("C").AsegurarFormaPago(TiposDocumentoCore.FacturaC);
        var html = new DocumentRenderer().RenderFactura(definicion, Datos("TRANSFERENCIAS\r\nAlias\r\nalfa.net.plus.mp & <CVU>"));
        Assert.Contains("Forma de pago", html);
        Assert.Contains("TRANSFERENCIAS<br>Alias<br>alfa.net.plus.mp &amp; &lt;CVU&gt;", html);
    }

    [Fact]
    public void Factura_SinTextoOBloqueOculto_NoImprimeNada()
    {
        var definicion = DocumentTemplateDefinition.CrearFacturaEstandar("C").AsegurarFormaPago(TiposDocumentoCore.FacturaC);
        Assert.DoesNotContain("forma-pago__titulo\">", new DocumentRenderer().RenderFactura(definicion, Datos("")));
        Bloque(definicion)!.Visible = false;
        Assert.DoesNotContain("forma-pago__titulo\">", new DocumentRenderer().RenderFactura(definicion, Datos("Alias x")));
    }
}
