using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Ver comprobantes → Compartir → WhatsApp: cómo se completan las variables de la plantilla.</summary>
public sealed class ComprobanteCompartirWhatsAppTests
{
    private const string Detalle = "FC 0002-00003877A del 01/12/2026 por $ 205.000,00";

    [Fact]
    public void DetalleComprobante_TipoNumeroFechaYTotal()
        => Assert.Equal("FC 0002-00003877A del 01/12/2026 por $ 205.000,00",
            CargaComprobantesService.DetalleComprobanteWhatsApp("FC", "0002-00003877A", new DateTime(2026, 12, 1), 205000m));

    [Fact]
    public void SinVariablesAsignadas_OrdenNombreDetalleFormaDePago()
    {
        var pl = new ConversacionPlantillaDto { CuerpoTexto = "Hola {{1}}, va {{2}}. Pagá así: {{3}}" };
        var valores = CargaComprobantesService.ValoresWhatsAppComprobante(pl, "  Cliente SA ", "112010841", Detalle, "Transferencia\r\nCBU 123");
        Assert.Equal(["Cliente SA", Detalle, "Transferencia CBU 123"], valores);
    }

    [Fact]
    public void ConVariablesAsignadas_RespetaElMappingYCompletaVaciosConGuion()
    {
        var pl = new ConversacionPlantillaDto
        {
            CuerpoTexto = "{{1}} {{2}} {{3}}",
            VariableMappings = new Dictionary<int, string>
            {
                [1] = WhatsAppTemplateVariableCatalog.FacturaDetalle,
                [2] = WhatsAppTemplateVariableCatalog.ClienteCodigo,
                [3] = WhatsAppTemplateVariableCatalog.PagoFormaPago
            }
        };
        var valores = CargaComprobantesService.ValoresWhatsAppComprobante(pl, "Cliente SA", "112010841", Detalle, forma: "");
        Assert.Equal([Detalle, "112010841", "-"], valores);
    }
}
