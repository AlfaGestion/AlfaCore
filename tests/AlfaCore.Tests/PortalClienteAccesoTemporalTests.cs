using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PortalClienteAccesoTemporalTests
{
    [Theory]
    [InlineData("carrito", "carrito")]
    [InlineData("cuenta-corriente", "cuenta-corriente")]
    [InlineData("//ejemplo.com/salida", "")]
    [InlineData("../otra-seccion", "")]
    [InlineData(null, "")]
    public void ElAccesoSoloAdmiteDestinosPrevistos(string? destino, string esperado)
        => Assert.Equal(esperado, PortalClienteGenerarAutoLoginRequestDto.NormalizarDestino(destino));

    [Fact]
    public void InvitacionDeConversacionesPermiteReingresarAunqueElClienteNoTengaEmail()
    {
        var request = PortalClienteGenerarAutoLoginRequestDto.ParaConversaciones(
            "123", "Cliente de prueba", string.Empty, "empresa", 1, "https://example.com/empresa/1/portal-cliente");

        Assert.Empty(request.Email);
        Assert.Equal(1440, request.ExpiracionMinutos);
        Assert.True(request.Reutilizable);
        Assert.True(request.LimitarSesionAlVencimiento);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    [InlineData(null, true)]
    public void LaSesionRespetaElVencimientoTantoAbiertaComoAlRestaurarla(int? horas, bool vigente)
    {
        var store = new CatalogosClienteSessionStore();
        var sesion = new CatalogosClienteSessionService(null!, store);
        var cliente = new CatalogosClienteSessionInfo
        {
            CodigoCliente = "123",
            ExpiraUtc = horas.HasValue ? DateTimeOffset.UtcNow.AddHours(horas.Value) : null
        };
        sesion.LoginTrusted(cliente);
        var token = store.Store(cliente);

        Assert.Equal(vigente, sesion.IsAuthenticated);
        Assert.Equal(vigente, sesion.CurrentClient is not null);
        Assert.Equal(vigente, sesion.CurrentToken is not null);
        Assert.Equal(vigente, new CatalogosClienteSessionService(null!, store).TryRestoreFromToken(token));
    }
}
