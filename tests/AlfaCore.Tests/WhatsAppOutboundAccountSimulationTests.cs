using AlfaCore.Models;
using AlfaCore.Services;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Xunit;

namespace AlfaCore.Tests;

public sealed class WhatsAppOutboundAccountSimulationTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        internal List<(string Path, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add((path, await request.Content!.ReadAsStringAsync(ct)));
            var body = path.EndsWith("/media", StringComparison.Ordinal)
                ? """{"id":"test-media"}"""
                : """{"messages":[{"id":"test-message"}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class RecordingFactory(RecordingHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("3000000000000003")]
    public async Task WhatsAppMessagePostsIncludeOnlyTheSelectedAccount(string? accountId)
    {
        using var handler = new RecordingHandler();
        var factory = new RecordingFactory(handler);
        var constructor = typeof(ConversacionesService).GetConstructors().Single();
        var dependencies = constructor.GetParameters()
            .Select(p => p.ParameterType == typeof(IHttpClientFactory) ? (object?)factory : null).ToArray();
        var service = (ConversacionesService)constructor.Invoke(dependencies);
        var config = new ConversacionWhatsAppConfigDto
        {
            PhoneNumberId = "1000000000000001", AccessToken = "test-token",
            ApiVersion = "v22.0", MessagingAccountId = accountId
        };

        async Task Invoke(string name, params object?[] args)
        {
            var method = typeof(ConversacionesService).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
            await (Task)method.Invoke(service, args)!;
        }

        await Invoke("SendToWhatsAppAsync", config, "test-phone", "test", null, CancellationToken.None);
        await Invoke("SendTemplateWithHeaderDocumentToWhatsAppAsync", config, "test-phone",
            new ConversacionPlantillaDto { NombreMeta = "test", CuerpoTexto = "test" },
            Array.Empty<string>(), null, null, CancellationToken.None, false);
        await Invoke("SendInteractiveButtonsToWhatsAppAsync", config, "test-phone", "test",
            new[] { new ConversacionBotonRespuesta("1", "OK") }, CancellationToken.None);
        await Invoke("SendReactionToWhatsAppAsync", config, "test-phone", "test-message", "👍", CancellationToken.None);

        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "test");
            await Invoke("SendAttachmentToWhatsAppAsync", config, "test-phone", file, "test.txt", "text/plain", "document", CancellationToken.None);
        }
        finally { File.Delete(file); }

        var messages = handler.Requests.Where(r => r.Path.EndsWith("/messages", StringComparison.Ordinal)).ToArray();
        Assert.Equal(5, messages.Length);
        foreach (var request in messages)
        {
            Assert.Equal("/v22.0/1000000000000001/messages", request.Path);
            using var json = JsonDocument.Parse(request.Body);
            var present = json.RootElement.TryGetProperty("messaging_account_id", out var id);
            Assert.Equal(accountId is not null, present);
            if (present) Assert.Equal(accountId, id.GetString());
        }
        var upload = Assert.Single(handler.Requests.Where(r => r.Path.EndsWith("/media", StringComparison.Ordinal)));
        Assert.DoesNotContain("messaging_account_id", upload.Body);
    }
}
