using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

// Enviar facturas por el chat (Las Vertientes, 2026-12-02).
public sealed class ConversacionBotComprobantesTests
{
    private static PortalClienteEstadoCuentaMovimientoDto Mov(string comprobante, int dia, decimal importe, int? id)
        => new() { Comprobante = comprobante, Fecha = new DateTime(2026, 11, dia), Importe = importe, IdComprobante = id };

    private static readonly IReadOnlyList<PortalClienteEstadoCuentaMovimientoDto> Movimientos =
    [
        Mov("FA 0001-00000250 A", 10, 10000m, 1),
        Mov("FA 0001-00000258 A", 20, 4500m, 2),
        Mov("RC 0001-00000190", 21, -4500m, 3),       // cobranza: no es a su cargo
        Mov("FA 0001-00000300 A", 25, 9000m, null),   // sin ID: no se puede generar el PDF
    ];

    [Fact]
    public void SinNumero_EsElUltimoComprobanteASuCargoConPdf()
        => Assert.Equal("FA 0001-00000258 A", Assert.Single(ConversacionBotComprobantesService.Elegir(Movimientos, null)).Comprobante);

    [Fact]
    public void ConNumero_BuscaEseComprobante()
        => Assert.Equal("FA 0001-00000250 A", Assert.Single(ConversacionBotComprobantesService.Elegir(Movimientos, "la 250")).Comprobante);

    [Fact]
    public void ConNumeroAmbiguo_DevuelveVariosParaPreguntar()
        => Assert.Equal(2, ConversacionBotComprobantesService.Elegir(Movimientos, "25").Count);

    [Fact]
    public void ConNumeroInexistente_NoDevuelveNada()
        => Assert.Empty(ConversacionBotComprobantesService.Elegir(Movimientos, "999"));

    [Theory]
    [InlineData("Entrá acá: https://x.test/a/1/portal-cliente/acceso?token=Abc_12-xY&destino=carrito",
                "Entrá acá: https://x.test/a/1/portal-cliente/acceso?token=••••••&destino=carrito")]
    [InlineData("https://x.test/portal-cliente/acceso?destino=carrito&token=Zz9", "https://x.test/portal-cliente/acceso?destino=carrito&token=••••••")]
    [InlineData("https://x.test/catalogo?token=Zz9", "https://x.test/catalogo?token=Zz9")]   // otros links no se tocan
    public void EnlacePersonalDelPortal_SeMuestraConLaClaveTapada(string texto, string esperado)
        => Assert.Equal(esperado, PortalClienteEnlaceTexto.OcultarClaves(texto));

    [Fact]
    public void EnviarComprobante_EsUnDatoPrivado_PideConfirmarIdentidad()
        => Assert.True(ConversacionesService.EsHerramientaConDatosPrivados(ConversacionAsistenteHerramientasService.ToolEnviarComprobante));
}
