using System.Text.Json;
using System.Text.Json.Nodes;
using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Caso real 22/12/2026 (base 106): dos mensajes de soporte fallaron por un corte de conexión del servidor
/// con Meta y la pantalla decía "Meta no pudo entregar este mensaje", que parecía un problema del cliente.
/// Ahora el mensaje muestra "Error al enviar · Código ..." con el número del error en Auditoría (AUX_ERR),
/// y se puede reenviar.
/// </summary>
public sealed class ConversacionesErrorEnvioTests
{
    private static string Payload(string type, long? auxErrId = null, string error = "x")
        => JsonSerializer.Serialize(new { Error = error, Type = type, AuxErrId = auxErrId });

    [Theory]
    [InlineData("System.Threading.Tasks.TaskCanceledException", "TIEMPO AGOTADO")]
    [InlineData("System.Net.Sockets.SocketException", "SIN CONEXION")]
    [InlineData("System.Net.Http.HttpRequestException", "SIN CONEXION")]
    [InlineData("System.ArgumentException", "Argument")]
    public void DisplayCode_SinCodigoDeMeta_UsaElTipoDeFalla(string type, string expected)
        => Assert.Equal(expected, WhatsAppOutboundErrorClassifier.GetDisplayCode(Payload(type)));

    [Fact]
    public void DisplayCode_ConCodigoDeMeta_UsaElNumeroDeMeta()
    {
        var graph = JsonSerializer.Serialize(new { error = new { code = 131026, message = "Message undeliverable" } });
        var payload = JsonSerializer.Serialize(new { Error = $"Meta devolvió 400: {graph}", Type = "System.Net.Http.HttpRequestException" });
        Assert.Equal("131026", WhatsAppOutboundErrorClassifier.GetDisplayCode(payload));
    }

    [Fact]
    public void DisplayCode_RechazoPorWebhook_UsaElNumeroDeMeta()
    {
        var payload = """{"id":"wamid.X","status":"failed","errors":[{"code":131049,"title":"Not delivered"}],"AuxErrId":34100}""";
        Assert.Equal("131049", WhatsAppOutboundErrorClassifier.GetDisplayCode(payload));
        Assert.Equal(34100, WhatsAppOutboundErrorClassifier.GetIncidentId(payload));
    }

    [Fact]
    public void IncidentId_SeLeeDelPayload_YFaltaEnMensajesViejos()
    {
        Assert.Equal(34051, WhatsAppOutboundErrorClassifier.GetIncidentId(Payload("System.Net.Http.HttpRequestException", 34051)));
        Assert.Null(WhatsAppOutboundErrorClassifier.GetIncidentId(Payload("System.Net.Http.HttpRequestException")));
        Assert.Null(WhatsAppOutboundErrorClassifier.GetIncidentId("no es json"));
        Assert.Null(WhatsAppOutboundErrorClassifier.GetIncidentId(null));
    }

    [Fact]
    public void Reenviado_SeMarcaEnElPayloadSinPerderElError()
    {
        var original = Payload("System.Net.Http.HttpRequestException", 34051);
        var marcado = ConversacionesService.AddKeyToPayload(original, WhatsAppOutboundErrorClassifier.ResentAsKey, JsonValue.Create(108800L));

        Assert.Equal(108800, WhatsAppOutboundErrorClassifier.GetResentAs(marcado));
        Assert.Equal(34051, WhatsAppOutboundErrorClassifier.GetIncidentId(marcado));
        Assert.Null(WhatsAppOutboundErrorClassifier.GetResentAs(original));
    }

    [Fact]
    public void AddKeyToPayload_PayloadVacio_CreaUnObjeto()
        => Assert.Equal(5, WhatsAppOutboundErrorClassifier.GetResentAs(
            ConversacionesService.AddKeyToPayload(string.Empty, WhatsAppOutboundErrorClassifier.ResentAsKey, JsonValue.Create(5L))));
}
