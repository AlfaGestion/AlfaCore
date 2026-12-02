using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PortalClientePedidoEstadoTests
{
    [Theory]
    [InlineData(false, false, "Registrado", true)]
    [InlineData(false, true, "Facturado", false)]
    [InlineData(true, false, "Anulado", false)]
    [InlineData(true, true, "Anulado", false)]
    public void ElListadoYElDetalleCoincidenEnSiSePuedeModificar(bool anulada, bool facturada, string estado, bool editable)
    {
        var resumen = new PortalClientePedidoResumenDto { Anulada = anulada, Facturada = facturada };
        var detalle = new PortalClientePedidoDetalleDto { Anulada = anulada, Facturada = facturada };

        Assert.Equal(estado, resumen.Estado);
        Assert.Equal(editable, resumen.PuedeModificar);
        Assert.Equal(editable, detalle.PuedeModificar);
    }
}
