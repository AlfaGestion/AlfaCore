using System.Net;
using AlfaCore.Configuration;
using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// --inspect-whatsapp-phone: comando one-shot 100% read-only (ownership → credencial vía
/// WhatsAppRuntimeCredentialResolver, sin fallback legacy → un único GET a Graph). Prueba el núcleo
/// testeable (ExecuteAsync) con dobles de ownership/credencial y un HttpMessageHandler que registra
/// si Graph llegó a invocarse -- nunca toca SQL/Vault/Graph reales.
/// </summary>
public sealed class WhatsAppPhoneInspectionCommandTests
{
    private const int Base4264 = 4264;
    private const string Waba = "2597305014055622";
    private const string Phone = "1362965780228889";
    private const string SecretToken = "secret-access-token-xyz-never-printed";

    [Fact]
    public async Task OptionalSendDiagnostics_ReportsFundingAndScopesWithoutSecrets()
    {
        var ownership = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var handler = new RecordingHandler(request =>
        {
            var uri = request.RequestUri!;
            Assert.Equal(HttpMethod.Get, request.Method);
            var body = uri.AbsolutePath.EndsWith("/debug_token", StringComparison.Ordinal)
                ? "{\"data\":{\"is_valid\":true,\"scopes\":[\"whatsapp_business_messaging\"],\"granular_scopes\":[{\"scope\":\"whatsapp_business_messaging\",\"target_ids\":[\"" + Waba + "\"]}]}}"
                : uri.Query.Contains("primary_funding_id", StringComparison.Ordinal)
                    ? """{"primary_funding_id":"12345"}"""
                    : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        });
        using var client = new HttpClient(handler);
        var output = new StringWriter();
        await WhatsAppPhoneInspectionCommand.ExecuteAsync(Base4264, Phone, ownership, resolver, client,
            "https://graph.facebook.com", output, CancellationToken.None, includeAccessDiagnostics: true);
        var text = output.ToString();
        Assert.Contains("PRIMARY_FUNDING_ID = 12345", text, StringComparison.Ordinal);
        Assert.Contains("TOKEN_SCOPE whatsapp_business_messaging = True", text, StringComparison.Ordinal);
        Assert.Contains("TOKEN_SCOPE whatsapp_business_messaging WABA_TARGET = True", text, StringComparison.Ordinal);
        Assert.Contains("TOKEN_SCOPE whatsapp_business_management = False", text, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretToken, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ownership_Correct_ProceedsToGraphAndReturnsFields()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var handler = new RecordingHandler(request =>
        {
            if (request.RequestUri?.AbsolutePath.EndsWith($"/{Waba}/phone_numbers", StringComparison.Ordinal) == true)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"data":[{"id":"1362965780228889","display_phone_number":"+1 555-365-8051",
                          "name_status":"APPROVED","new_name_status":"APPROVED",
                          "certificate":"secret-certificate-never-printed",
                          "new_certificate":"secret-new-certificate-never-printed"}]}
                        """)
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"id":"1362965780228889","platform_type":"CLOUD_API","is_on_biz_app":true,
                     "display_phone_number":"+1 555-365-8051","verified_name":"AlfaNetPapelera","quality_rating":"GREEN"}
                    """)
            };
        });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        Assert.Equal(0, exitCode);
        Assert.True(handler.Called);
        var text = output.ToString();
        Assert.Contains("OWNERSHIP = OK", text, StringComparison.Ordinal);
        Assert.Contains("VAULT_CREDENTIAL = OK", text, StringComparison.Ordinal);
        Assert.Contains("GRAPH HTTP = 200", text, StringComparison.Ordinal);
        Assert.Contains("platform_type = CLOUD_API", text, StringComparison.Ordinal);
        Assert.Contains("is_on_biz_app = True", text, StringComparison.Ordinal);
        Assert.Contains("display_phone_number = +1 555-365-8051", text, StringComparison.Ordinal);
        Assert.Contains("verified_name = AlfaNetPapelera", text, StringComparison.Ordinal);
        Assert.Contains("quality_rating = GREEN", text, StringComparison.Ordinal);
        Assert.Contains("PHONE_NUMBERS GRAPH HTTP = 200", text, StringComparison.Ordinal);
        Assert.Contains("NAME_STATUS = APPROVED", text, StringComparison.Ordinal);
        Assert.Contains("NEW_NAME_STATUS = APPROVED", text, StringComparison.Ordinal);
        Assert.Contains("CERTIFICATE_PRESENT = True", text, StringComparison.Ordinal);
        Assert.Contains("NEW_CERTIFICATE_PRESENT = True", text, StringComparison.Ordinal);
        Assert.Contains("REGISTRATION_AFTER_NAME_CHANGE_NEEDED = SI", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-certificate-never-printed", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-new-certificate-never-printed", text, StringComparison.Ordinal);
        Assert.Contains(handler.Requests, r => r.Method == HttpMethod.Get && r.RequestUri?.AbsolutePath.EndsWith($"/{Phone}", StringComparison.Ordinal) == true);
        Assert.Contains(handler.Requests, r => r.Method == HttpMethod.Get && r.RequestUri?.AbsolutePath.EndsWith($"/{Waba}/phone_numbers", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task MissingOwnership_IsBlockedBeforeGraph()
    {
        var ownershipStore = new FakeOwnershipStore(ownership: null);
        var resolver = new ThrowingCredentialResolver(new InvalidOperationException("No debería invocarse: sin ownership el flujo corta antes."));
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Graph no debería llamarse."));
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        Assert.Equal(1, exitCode);
        Assert.False(handler.Called);
        var text = output.ToString();
        Assert.Contains("OWNERSHIP = ERROR", text, StringComparison.Ordinal);
        Assert.Contains("VAULT_CREDENTIAL = N/A", text, StringComparison.Ordinal);
        Assert.Contains("GRAPH HTTP = N/A", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CrossTenantOwnership_IsBlockedBeforeGraph()
    {
        // El PhoneNumberId pertenece a Base84, no a Base4264: debe cortar por cross-tenant sin
        // resolver credencial ni llamar a Graph.
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, IdBase: 84, DateTime.UtcNow));
        var resolver = new ThrowingCredentialResolver(new InvalidOperationException("No debería invocarse: cross-tenant corta antes."));
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Graph no debería llamarse."));
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        Assert.Equal(1, exitCode);
        Assert.False(handler.Called);
        var text = output.ToString();
        Assert.Contains("OWNERSHIP = ERROR", text, StringComparison.Ordinal);
        Assert.Contains("cross-tenant", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VaultUnavailable_FailsControlled_NeverCallsGraph()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new ThrowingCredentialResolver(
            new WhatsAppEmbeddedVaultUnavailableException("La credencial segura del número Embedded Signup no está disponible."));
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Graph no debería llamarse."));
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        Assert.Equal(1, exitCode);
        Assert.False(handler.Called);
        var text = output.ToString();
        Assert.Contains("OWNERSHIP = OK", text, StringComparison.Ordinal);
        Assert.Contains("VAULT_CREDENTIAL = ERROR", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolverFallsBackToLegacyDespiteOwnership_IsRejected_NeverUsed()
    {
        // Defensa en profundidad: si el resolver alguna vez devolviera Legacy pese al ownership ES
        // confirmado arriba (no debería pasar dado el diseño de WhatsAppRuntimeCredentialResolver),
        // el comando igual debe rechazarlo y nunca usar esa credencial contra Graph.
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            "legacy-waba", Phone, "v22.0", "legacy-secret-token", WhatsAppRuntimeCredentialOrigin.Legacy));
        var handler = new RecordingHandler(_ => throw new InvalidOperationException("Graph no debería llamarse."));
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        Assert.Equal(1, exitCode);
        Assert.False(handler.Called);
        Assert.Contains("VAULT_CREDENTIAL = ERROR", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccessToken_NeverAppearsInOutput()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        string? capturedAuthHeader = null;
        var handler = new RecordingHandler(request =>
        {
            capturedAuthHeader = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"platform_type\":\"CLOUD_API\"}") };
        });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        // El token sí viajó en el header real (confirma que el GET se autenticó correctamente)...
        Assert.Contains(SecretToken, capturedAuthHeader);
        // ...pero jamás aparece en lo que el comando imprime.
        Assert.DoesNotContain(SecretToken, output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Authorization", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthStatus_Blocked_PrintsReasonAndSolutionPerEntity()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var handler = new RecordingHandler(request =>
            request.RequestUri?.AbsolutePath.EndsWith($"/{Waba}/phone_numbers", StringComparison.Ordinal) == true
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[]}""") }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"id":"1362965780228889","quality_rating":"RED","status":"RESTRICTED","messaging_limit_tier":"TIER_250",
                         "health_status":{"can_send_message":"BLOCKED","entities":[
                           {"entity_type":"WABA","id":"2597305014055622","can_send_message":"AVAILABLE"},
                           {"entity_type":"PHONE_NUMBER","id":"1362965780228889","can_send_message":"BLOCKED",
                            "errors":[{"error_code":141006,"error_description":"Número restringido por calidad.","possible_solution":"Solicitar revisión."}],
                            "additional_info":["Restricción hasta 2026-10-30"]}]}}
                        """)
                });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        var text = output.ToString();
        Assert.Contains("status = RESTRICTED", text, StringComparison.Ordinal);
        Assert.Contains("messaging_limit_tier = TIER_250", text, StringComparison.Ordinal);
        Assert.Contains("HEALTH_CAN_SEND_MESSAGE = BLOCKED", text, StringComparison.Ordinal);
        Assert.Contains("HEALTH WABA = AVAILABLE", text, StringComparison.Ordinal);
        Assert.Contains("HEALTH PHONE_NUMBER = BLOCKED", text, StringComparison.Ordinal);
        Assert.Contains("ERROR 141006: Número restringido por calidad.", text, StringComparison.Ordinal);
        Assert.Contains("SOLUCION: Solicitar revisión.", text, StringComparison.Ordinal);
        Assert.Contains("INFO: Restricción hasta 2026-10-30", text, StringComparison.Ordinal);
        Assert.Contains(handler.Requests, r => r.RequestUri?.Query.Contains("health_status", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task OptionalFieldRejected_PrintsMetaErrorAndKeepsOtherFields()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var handler = new RecordingHandler(request =>
        {
            var query = Uri.UnescapeDataString(request.RequestUri?.Query ?? string.Empty);
            if (request.RequestUri?.AbsolutePath.EndsWith($"/{Waba}/phone_numbers", StringComparison.Ordinal) == true)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[]}""") };
            if (query.Contains("messaging_limit_tier", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"(#100) Tried accessing nonexisting field (messaging_limit_tier)","code":100,"fbtrace_id":"AbC123"}}""")
                };
            if (query.Contains("health_status", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"health_status":{"can_send_message":"LIMITED"}}""") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"quality_rating":"YELLOW"}""") };
        });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        var text = output.ToString();
        Assert.Equal(0, exitCode);
        Assert.Contains("quality_rating = YELLOW", text, StringComparison.Ordinal);
        Assert.Contains("GRAPH (status,messaging_limit_tier) HTTP = 400", text, StringComparison.Ordinal);
        Assert.Contains("ERROR = (100/NO DISPONIBLE) (#100) Tried accessing nonexisting field (messaging_limit_tier)", text, StringComparison.Ordinal);
        Assert.Contains("FBTRACE_ID = AbC123", text, StringComparison.Ordinal);
        Assert.Contains("status = NO DISPONIBLE", text, StringComparison.Ordinal);
        Assert.Contains("HEALTH_CAN_SEND_MESSAGE = LIMITED", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BasicRequestRejected_PrintsMetaErrorWithoutToken()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"error":{"message":"Error validating access token","code":190,"error_subcode":460,"error_user_msg":"Sesión inválida","fbtrace_id":"Xyz"}}""")
        });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        var text = output.ToString();
        Assert.Equal(1, exitCode);
        Assert.Contains("GRAPH ERROR = (190/460) Error validating access token", text, StringComparison.Ordinal);
        Assert.Contains("GRAPH ERROR_USUARIO = Sesión inválida", text, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretToken, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PhoneNotAccessible_DiagnosesWabaAndTokenScopes_WithoutPrintingToken()
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var handler = new RecordingHandler(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var query = Uri.UnescapeDataString(request.RequestUri?.Query ?? string.Empty);
            if (path.EndsWith("/debug_token", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"data":{"is_valid":true,"type":"SYSTEM_USER","expires_at":0,"granular_scopes":[
                          {"scope":"whatsapp_business_messaging","target_ids":["999"]},{"scope":"business_management"}]}}
                        """)
                };
            if (path.EndsWith($"/{Waba}/phone_numbers", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[]}""") };
            if (path.EndsWith($"/{Waba}", StringComparison.Ordinal) && query.Contains("account_review_status", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"2597305014055622","name":"Prueba","account_review_status":"APPROVED"}""") };
            return new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"message":"Unsupported get request.","code":100,"error_subcode":33,"fbtrace_id":"T1"}}""")
            };
        });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        var exitCode = await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        var text = output.ToString();
        Assert.Equal(1, exitCode);
        Assert.Contains("GRAPH ERROR = (100/33) Unsupported get request.", text, StringComparison.Ordinal);
        Assert.Contains($"WABA_ID = {Waba}", text, StringComparison.Ordinal);
        Assert.Contains("waba_account_review_status = APPROVED", text, StringComparison.Ordinal);
        Assert.Contains("GRAPH (health_status) HTTP = 400", text, StringComparison.Ordinal);
        Assert.Contains("WABA_PHONE_NUMBERS = 0", text, StringComparison.Ordinal);
        Assert.Contains("TOKEN_IS_VALID = True", text, StringComparison.Ordinal);
        Assert.Contains("TOKEN_SCOPE whatsapp_business_messaging -> 999", text, StringComparison.Ordinal);
        Assert.Contains("TOKEN_SCOPE business_management -> (todos)", text, StringComparison.Ordinal);
        Assert.DoesNotContain(SecretToken, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NameStatus_AvailableWithoutReview_IsSuccessAndDoesNotInferRegistration()
    {
        var text = await ExecuteWithNameStatusesAsync("AVAILABLE_WITHOUT_REVIEW", "AVAILABLE_WITHOUT_REVIEW");

        Assert.Contains("NAME_STATUS = AVAILABLE_WITHOUT_REVIEW", text, StringComparison.Ordinal);
        Assert.Contains("NEW_NAME_STATUS = AVAILABLE_WITHOUT_REVIEW", text, StringComparison.Ordinal);
        Assert.Contains("CERTIFICATE_PRESENT = False", text, StringComparison.Ordinal);
        Assert.Contains("NEW_CERTIFICATE_PRESENT = False", text, StringComparison.Ordinal);
        Assert.Contains("REGISTRATION_AFTER_NAME_CHANGE_NEEDED = NO", text, StringComparison.Ordinal);
        Assert.Contains("EVIDENCE = SUCCESS)", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("APPROVED", "APPROVED", "SUCCESS", "NO")]
    [InlineData("AVAILABLE_WITHOUT_REVIEW", "AVAILABLE_WITHOUT_REVIEW", "SUCCESS", "NO")]
    [InlineData("PENDING_REVIEW", "APPROVED", "WAITING", "NO")]
    [InlineData("APPROVED", "PENDING_REVIEW", "WAITING", "NO")]
    [InlineData("DECLINED", "APPROVED", "REJECTED", "NO")]
    [InlineData("APPROVED", "DECLINED", "REJECTED", "NO")]
    [InlineData("EXPIRED", "APPROVED", "CERTIFICATE_PROBLEM", "NO")]
    [InlineData("APPROVED", "NONE", "CERTIFICATE_PROBLEM", "NO")]
    [InlineData("UNKNOWN_STATUS", "APPROVED", "UNKNOWN", "NO CONFIRMABLE")]
    public async Task NameStatus_DocumentedValues_AreClassified(
        string nameStatus,
        string newNameStatus,
        string expectedEvidencePrefix,
        string expectedRegistration)
    {
        var text = await ExecuteWithNameStatusesAsync(nameStatus, newNameStatus);

        Assert.Contains($"NAME_STATUS = {nameStatus}", text, StringComparison.Ordinal);
        Assert.Contains($"NEW_NAME_STATUS = {newNameStatus}", text, StringComparison.Ordinal);
        Assert.Contains($"REGISTRATION_AFTER_NAME_CHANGE_NEEDED = {expectedRegistration}", text, StringComparison.Ordinal);
        Assert.Contains($"EVIDENCE = {expectedEvidencePrefix})", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NameStatus_NewApprovedWithNewCertificate_IsOnlyPositiveRegistrationEvidence()
    {
        var text = await ExecuteWithNameStatusesAsync(
            "APPROVED",
            "APPROVED",
            certificate: "secret-certificate-never-printed",
            newCertificate: "secret-new-certificate-never-printed");

        Assert.Contains("NEW_NAME_STATUS = APPROVED", text, StringComparison.Ordinal);
        Assert.Contains("NEW_CERTIFICATE_PRESENT = True", text, StringComparison.Ordinal);
        Assert.Contains("REGISTRATION_AFTER_NAME_CHANGE_NEEDED = SI", text, StringComparison.Ordinal);
        Assert.Contains("EVIDENCE = NAME_CHANGE_READY_TO_REGISTER)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-certificate-never-printed", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-new-certificate-never-printed", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NameStatus_NotSuccessWithoutNewCertificate_DoesNotInferRegistration()
    {
        var text = await ExecuteWithNameStatusesAsync("PENDING_REVIEW", "PENDING_REVIEW");

        Assert.Contains("EVIDENCE = WAITING)", text, StringComparison.Ordinal);
        Assert.Contains("REGISTRATION_AFTER_NAME_CHANGE_NEEDED = NO", text, StringComparison.Ordinal);
    }

    private static async Task<string> ExecuteWithNameStatusesAsync(
        string nameStatus,
        string newNameStatus,
        string? certificate = null,
        string? newCertificate = null)
    {
        var ownershipStore = new FakeOwnershipStore(new WhatsAppPhoneOwnership(Phone, Waba, Base4264, DateTime.UtcNow));
        var resolver = new FakeCredentialResolver(new WhatsAppRuntimeCredential(
            Waba, Phone, "v26.0", SecretToken, WhatsAppRuntimeCredentialOrigin.EmbeddedSignup));
        var certificateJson = certificate is null ? string.Empty : $",\"certificate\":\"{certificate}\"";
        var newCertificateJson = newCertificate is null ? string.Empty : $",\"new_certificate\":\"{newCertificate}\"";
        var handler = new RecordingHandler(request =>
            request.RequestUri?.AbsolutePath.EndsWith($"/{Waba}/phone_numbers", StringComparison.Ordinal) == true
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""
                        {"data":[{"id":"{{Phone}}","name_status":"{{nameStatus}}","new_name_status":"{{newNameStatus}}"{{certificateJson}}{{newCertificateJson}}}]}
                        """)
                }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        using var httpClient = new HttpClient(handler);
        var output = new StringWriter();

        await WhatsAppPhoneInspectionCommand.ExecuteAsync(
            Base4264, Phone, ownershipStore, resolver, httpClient, "https://graph.facebook.com", output, CancellationToken.None);

        return output.ToString();
    }

    private sealed class FakeOwnershipStore(WhatsAppPhoneOwnership? ownership) : IWhatsAppAssetOwnershipStore
    {
        public Task<bool> IsSchemaAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<WhatsAppAssetOwnershipDecision> ReserveWabaAsync(string wabaId, int idBase, string metaBusinessId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<WhatsAppAssetOwnershipDecision> ReservePhoneAsync(string phoneNumberId, string wabaId, int idBase, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<WhatsAppWabaOwnership?> GetWabaOwnershipAsync(string wabaId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<WhatsAppPhoneOwnership?> GetPhoneOwnershipAsync(string phoneNumberId, CancellationToken ct = default) => Task.FromResult(ownership);
    }

    private sealed class FakeCredentialResolver(WhatsAppRuntimeCredential credential) : IWhatsAppRuntimeCredentialResolver
    {
        public Task<WhatsAppRuntimeCredential> ResolveAsync(int idBase, int? idNumero, string phoneNumberId, ConversacionWhatsAppConfigDto legacyConfig, CancellationToken ct = default)
            => Task.FromResult(credential);
    }

    private sealed class ThrowingCredentialResolver(Exception exception) : IWhatsAppRuntimeCredentialResolver
    {
        public Task<WhatsAppRuntimeCredential> ResolveAsync(int idBase, int? idNumero, string phoneNumberId, ConversacionWhatsAppConfigDto legacyConfig, CancellationToken ct = default)
            => Task.FromException<WhatsAppRuntimeCredential>(exception);
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        public bool Called { get; private set; }
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Called = true;
            Requests.Add(request);
            return Task.FromResult(responseFactory(request));
        }
    }
}
