using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

public sealed class WhatsAppNumeroDadoDeBajaTests
{
    private static ConversacionWhatsAppNumeroDto Meta(int id, bool activo = true)
        => new() { IdNumero = id, PhoneNumberId = $"10{id}", Nombre = $"N{id}", Activo = activo };

    private static int? Elegir(ConversacionWhatsAppNumeroDto[] todos, string? predeterminado = null, int? ultimo = null)
        => WhatsAppNumeroParaChat.Elegir(todos, todos.Where(n => n.PuedeEnviar).ToArray(), predeterminado, ultimo);

    [Fact]
    public void Nunca_elige_un_numero_dado_de_baja()
    {
        var todos = new[] { Meta(1, activo: false), Meta(2) };
        Assert.Equal(2, Elegir(todos));
        Assert.Equal(2, Elegir(todos, ultimo: 1));
        Assert.Equal(2, Elegir(todos, predeterminado: "101"));
        Assert.Null(Elegir([Meta(1, activo: false)]));
    }

    [Fact]
    public void Prefiere_el_ultimo_usado_y_despues_el_predeterminado()
    {
        var todos = new[] { Meta(1), Meta(2), Meta(3) };
        Assert.Equal(3, Elegir(todos, "102", 3));
        Assert.Equal(2, Elegir(todos, "102"));
        Assert.Equal(1, Elegir(todos));
    }

    [Fact]
    public void Con_configuracion_anterior_sin_fila_propia_no_cambia_el_numero()
        => Assert.Null(Elegir([Meta(1)], "999"));

    [Fact]
    public void Una_conexion_qr_no_ofrece_plantillas()
    {
        var pendiente = new ConversacionWhatsAppNumeroDto { PhoneNumberId = "WEBPENDING-abc", Nombre = "WhatsApp Business 2" };
        var qr = new ConversacionWhatsAppNumeroDto { PhoneNumberId = "123", WebInstanceName = "inst", WebSessionStatus = ConversacionWhatsAppWebSessionStatuses.Connected };
        Assert.False(pendiente.OfrecePlantillas);
        Assert.False(pendiente.PuedeEnviar);
        Assert.False(qr.OfrecePlantillas);
        Assert.True(qr.PuedeEnviar);
        qr.Activo = false;
        Assert.False(qr.PuedeEnviar);
        Assert.True(Meta(1).OfrecePlantillas);
        Assert.False(Meta(1, activo: false).OfrecePlantillas);
    }
}
