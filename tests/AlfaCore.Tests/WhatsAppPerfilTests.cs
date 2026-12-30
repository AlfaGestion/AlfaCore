using System.Net;
using System.Text.Json;
using AlfaCore.Configuration;
using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace AlfaCore.Tests;

public sealed class WhatsAppPerfilTests
{
    private static readonly WhatsAppPerfilDto Base = new()
    {
        Info = "Hola", Descripcion = "Ferretería", Direccion = "Mitre 1", Correo = "a@b.com", Categoria = "RETAIL", Sitio1 = "https://b.com/"
    };

    [Fact]
    public void SoloSeMandaLoQueCambio()
    {
        Assert.Empty(WhatsAppPerfilReglas.Cambios(Base, Base with { Sitio1 = "https://b.com" }));
        var cambios = WhatsAppPerfilReglas.Cambios(Base, Base with { Descripcion = "", Sitio2 = "https://www.instagram.com/b" });
        Assert.Equal(["description", "websites"], cambios.Keys.Order());
        Assert.Equal("", cambios["description"]);
        Assert.Equal(["https://b.com/", "https://www.instagram.com/b"], (string[])cambios["websites"]);
    }

    [Fact]
    public void NormalizarCompletaLosLinksYSubeElSegundoSiElPrimeroEstaVacio()
    {
        var perfil = WhatsAppPerfilReglas.Normalizar(new WhatsAppPerfilDto { Sitio1 = "  ", Sitio2 = " www.instagram.com/b ", Categoria = "UNDEFINED", Descripcion = " a\r\nb " });
        Assert.Equal("https://www.instagram.com/b", perfil.Sitio1);
        Assert.Equal("", perfil.Sitio2);
        Assert.Equal("", perfil.Categoria);
        Assert.Equal("a\nb", perfil.Descripcion);
    }

    [Fact]
    public void ValidarRechazaLoQueMetaNoAcepta()
    {
        Assert.Null(WhatsAppPerfilReglas.Validar(Base, Base));
        Assert.Null(WhatsAppPerfilReglas.Validar(new(), new()));
        Assert.Contains("frase corta", WhatsAppPerfilReglas.Validar(Base, Base with { Info = "" }));
        Assert.Contains("frase corta", WhatsAppPerfilReglas.Validar(Base, Base with { Info = new string('a', 140) }));
        Assert.Contains("descripción", WhatsAppPerfilReglas.Validar(Base, Base with { Descripcion = new string('a', 513) }));
        Assert.Contains("correo", WhatsAppPerfilReglas.Validar(Base, Base with { Correo = "sin arroba" }));
        Assert.Contains("link", WhatsAppPerfilReglas.Validar(Base, Base with { Sitio2 = "https://mi sitio.com" }));
        Assert.Contains("link", WhatsAppPerfilReglas.Validar(Base, Base with { Sitio2 = "ftp://sitio.com" }));
    }

    [Fact]
    public async Task ClienteLeeElPerfilYElEstadoDelNombre()
    {
        var client = Cliente(r => r.RequestUri!.AbsolutePath.EndsWith("/whatsapp_business_profile", StringComparison.Ordinal)
            ? """{"data":[{"about":"Hola","description":"Ferretería","vertical":"RETAIL","websites":["https://b.com/"],"profile_picture_url":"https://foto","messaging_product":"whatsapp"}]}"""
            : """{"id":"9201","display_phone_number":"+54 11","verified_name":"B","name_status":"PENDING_REVIEW","is_on_biz_app":true}""");

        var perfil = await client.GetBusinessProfileAsync("9201", "tok", "v26.0");
        var numero = await client.GetPhoneProfileInfoAsync("9201", "tok", "v26.0");

        Assert.Equal("Ferretería", perfil.Descripcion);
        Assert.Equal("https://b.com/", perfil.Sitio1);
        Assert.Equal("", perfil.Sitio2);
        Assert.Equal("", perfil.Correo);
        Assert.Equal(new WhatsAppPerfilNumeroDto("+54 11", "B", "PENDING_REVIEW", true), numero);
        Assert.False(new WhatsAppPerfilVistaDto(numero, perfil).SePuedeEditar);
    }

    [Fact]
    public async Task GuardarSubeLaFotoYMandaTodoEnUnSoloPedido()
    {
        var pedidos = new List<string>();
        JsonDocument? enviado = null;
        var client = Cliente(r =>
        {
            pedidos.Add($"{r.Method} {r.RequestUri!.AbsolutePath}");
            if (r.RequestUri.AbsolutePath.EndsWith("/app", StringComparison.Ordinal)) return """{"id":"77"}""";
            if (r.RequestUri.AbsolutePath.EndsWith("/uploads", StringComparison.Ordinal)) return """{"id":"upload:abc"}""";
            if (r.RequestUri.AbsolutePath.Contains("upload:", StringComparison.Ordinal))
            {
                Assert.Equal("OAuth tok", r.Headers.GetValues("Authorization").Single());
                return """{"h":"HANDLE"}""";
            }
            enviado = JsonDocument.Parse(r.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return """{"success":true}""";
        });

        var handle = await client.UploadFileAsync([0xFF, 0xD8, 0xFF], "perfil.jpg", "image/jpeg", "tok", "v26.0");
        await client.UpdateBusinessProfileAsync("9201", new Dictionary<string, object> { ["websites"] = new[] { "https://b.com" }, ["profile_picture_handle"] = handle }, "tok", "v26.0");

        Assert.Equal(["GET /v26.0/app", "POST /v26.0/77/uploads", "POST /v26.0/upload:abc", "POST /v26.0/9201/whatsapp_business_profile"], pedidos);
        Assert.Equal("whatsapp", enviado!.RootElement.GetProperty("messaging_product").GetString());
        Assert.Equal("HANDLE", enviado.RootElement.GetProperty("profile_picture_handle").GetString());
        Assert.Equal("https://b.com", enviado.RootElement.GetProperty("websites")[0].GetString());
    }

    private static MetaWhatsAppManagementClient Cliente(Func<HttpRequestMessage, string> respuesta)
        => new(new Factory(respuesta), null!, null!, null!, Options.Create(new WhatsAppEmbeddedSignupOptions
        {
            GraphApiVersion = "v26.0", GraphBaseUrl = "https://graph.facebook.com"
        }));

    private sealed class Factory(Func<HttpRequestMessage, string> respuesta) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respuesta(request)) });
    }
}
