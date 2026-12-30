using AlfaCore.Models;
using AlfaCore.Services.ConsultasIa;
using Xunit;

namespace AlfaCore.Tests;

public sealed class AlfiAvisosTests
{
    private static PlantillaDatoFaltante Pago => new(WhatsAppTemplateVariableCatalog.PagoFormaPago, 3, "Falta la forma de pago.");

    [Fact]
    public void SiFaltaLaFormaDePagoOfreceCargarlaAunqueFalteOtraCosaAntes()
    {
        var a = AlfiAvisos.ParaPlantilla("Recordatorio", [new(WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda, 2, "Sin cliente."), Pago]);
        Assert.True(a!.SePuedeCargar);
        Assert.Contains("«Recordatorio»", a.Texto);
        Assert.Contains("alias o CBU", a.Pedido);
    }

    [Fact]
    public void SiNoSePuedeCargarSoloExplicaElMotivo()
    {
        var a = AlfiAvisos.ParaPlantilla("Recordatorio", [new(WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda, 2, "El cliente no tiene comprobantes pendientes de pago.")]);
        Assert.False(a!.SePuedeCargar);
        Assert.Contains("no tiene comprobantes pendientes", a.Texto);
    }

    [Fact]
    public void LosDatosQueCambianEnCadaEnvioNoGeneranAviso()
    {
        Assert.Null(AlfiAvisos.ParaPlantilla("Pedido listo", [new(string.Empty, 2, "Completalo a mano.")]));
        Assert.Null(AlfiAvisos.ParaPlantilla("Pedido listo", []));
    }

    [Fact]
    public void LoDescartadoNoSeRepitePeroOtraPlantillaSi()
    {
        var avisos = new AlfiAvisos();
        var cambios = 0;
        avisos.Cambio += () => cambios++;
        avisos.Mostrar(AlfiAvisos.ParaPlantilla("A", [Pago]));
        avisos.Descartar();
        avisos.Mostrar(AlfiAvisos.ParaPlantilla("A", [Pago]));
        Assert.Null(avisos.Actual);
        Assert.Equal(2, cambios);
        avisos.Mostrar(AlfiAvisos.ParaPlantilla("B", [Pago]));
        Assert.NotNull(avisos.Actual);
    }

    [Theory]
    [InlineData("Hola {{1}}, tenés un saldo pendiente: {{2}}. Podés abonarlo por {{3}}.", true)]
    [InlineData("Hola {{1}}, tu pedido {{2}} ya está listo. Entrega o retiro: {{3}}. Ante cualquier consulta, respondé.", false)]
    public void SoloLasPlantillasDeDeudaSeCompletanConSaldoYFormaDePago(string cuerpo, bool esperado)
        => Assert.Equal(esperado, PlantillaDeuda.HablaDeDeuda(cuerpo));
}
