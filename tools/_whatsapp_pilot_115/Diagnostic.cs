using AlfaCore.Configuration;
using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Data.SqlClient;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class Diagnostic
{
    private const int BaseId = 115;
    private const string PhoneId = "1516143798254568";
    private const string FailedPaidAccount = "1749664749839279";

    public static async Task<int> RunAsync(string root, bool identityOnly = false, string? testRecipient = null)
    {
        DotEnvLoader.LoadIfPresent(root);
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Production";
        var config = new ConfigurationBuilder().SetBasePath(root)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables().Build();
        var options = config.GetSection(WhatsAppEmbeddedSignupOptions.SectionName).Get<WhatsAppEmbeddedSignupOptions>() ?? new();
        var graph = new Uri(options.GraphBaseUrl);
        if (graph.Scheme != Uri.UriSchemeHttps || graph.Host != "graph.facebook.com" || !graph.IsDefaultPort
            || !Regex.IsMatch(options.GraphApiVersion, @"^v\d+\.\d+$"))
            throw new InvalidOperationException("Graph endpoint inválido.");

        var ownershipStore = new WhatsAppAssetOwnershipStore(config);
        var ownership = await ownershipStore.GetPhoneOwnershipAsync(PhoneId);
        if (ownership is null || ownership.IdBase != BaseId || ownership.WabaId != "1053367567109011")
            throw new UnauthorizedAccessException("Ownership del piloto inválido.");
        var wrapper = Options.Create(options);
        var vault = new ReadOnlyVault(config, wrapper, options);
        var resolver = new WhatsAppRuntimeCredentialResolver(ownershipStore, vault, wrapper);
        var credential = await resolver.ResolveAsync(BaseId, null, PhoneId, new ConversacionWhatsAppConfigDto());
        if (credential.Origin != WhatsAppRuntimeCredentialOrigin.EmbeddedSignup || credential.PhoneNumberId != PhoneId
            || credential.WabaId != ownership.WabaId || !Regex.IsMatch(credential.WabaId, @"^\d+$"))
            throw new UnauthorizedAccessException("Credencial del piloto inválida.");

        Console.WriteLine("== Depósito Fernández | diagnóstico independiente de solo lectura ==");
        Console.WriteLine($"BASE={BaseId} PHONE_ID={PhoneId} WABA_ID={credential.WabaId}");
        Console.WriteLine("OWNERSHIP=OK VAULT_CREDENTIAL=OK");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        var graphRoot = $"https://graph.facebook.com/{credential.GraphVersion}";
        if (testRecipient is not null)
        {
            if (!Regex.IsMatch(testRecipient, @"^\+[1-9][0-9]{7,14}$"))
                throw new ArgumentException("Destino de prueba inválido.");
            return await SendTestAsync(client, graphRoot, credential, testRecipient);
        }
        if (identityOnly)
        {
            if (string.IsNullOrWhiteSpace(options.AppId) || string.IsNullOrWhiteSpace(options.AppSecret))
                throw new InvalidOperationException("Configuración de aplicación ausente.");
            using var response = await GetAsync(client,
                $"{graphRoot}/debug_token?input_token={Uri.EscapeDataString(credential.AccessToken)}",
                $"{options.AppId}|{options.AppSecret}");
            Console.WriteLine($"TOKEN_DEBUG_HTTP={(int)response.StatusCode}");
            if (!response.IsSuccessStatusCode) return 1;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var data = json.RootElement.GetProperty("data");
            Console.WriteLine($"TOKEN_IS_VALID={Value(data, "is_valid")}");
            Console.WriteLine($"TOKEN_APP_ID={Value(data, "app_id")}");
            Console.WriteLine($"TOKEN_USER_ID={Value(data, "user_id")}");
            using var me = await GetAsync(client, $"{graphRoot}/me?fields=id,name", credential.AccessToken);
            Console.WriteLine($"TOKEN_IDENTITY_HTTP={(int)me.StatusCode}");
            if (me.IsSuccessStatusCode)
            {
                using var identity = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
                Console.WriteLine($"TOKEN_IDENTITY_NAME={Value(identity.RootElement, "name")}");
            }
            return 0;
        }
        await InspectStoredTraceAsync(config);
        await InspectAsync(client, graphRoot, credential, options);
        return 0;
    }

    private static async Task<int> SendTestAsync(HttpClient client, string graphRoot, WhatsAppRuntimeCredential credential, string recipient)
    {
        // Un único envío explícito. No reintenta ni modifica registros de AlfaCore.
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{graphRoot}/{PhoneId}/messages");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential.AccessToken);
        request.Content = JsonContent.Create(new
        {
            messaging_product = "whatsapp", recipient_type = "individual", to = recipient.TrimStart('+'),
            messaging_account_id = FailedPaidAccount, type = "text",
            text = new { body = "Hola, esta es una prueba de conexión de WhatsApp de Depósito Fernández." }
        });
        using var response = await client.SendAsync(request);
        Console.WriteLine($"SEND_HTTP={(int)response.StatusCode}");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (response.IsSuccessStatusCode)
        {
            Console.WriteLine("MESSAGE_ACCEPTED=" + (json.RootElement.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0));
            return 0;
        }
        if (json.RootElement.TryGetProperty("error", out var error))
        {
            Console.WriteLine($"ERROR_CODE={Value(error, "code")}");
            Console.WriteLine($"ERROR_SUBCODE={Value(error, "error_subcode")}");
            Console.WriteLine($"FBTRACE_ID={Value(error, "fbtrace_id")}");
        }
        return 1;
    }

    private static async Task InspectStoredTraceAsync(IConfiguration config)
    {
        try
        {
            await using var central = new SqlConnection(WhatsAppEmbeddedSignupConnection.Resolve(config, null));
            await central.OpenAsync();
            await using var lookup = central.CreateCommand();
            lookup.CommandText = "SELECT dbserver, dbname, dbuser, dbpassword FROM dbo.bases WHERE id=115";
            await using var row = await lookup.ExecuteReaderAsync();
            if (!await row.ReadAsync()) { Console.WriteLine("STORED_TRACE=NO_DISPONIBLE"); return; }
            var cs = new SqlConnectionStringBuilder
            {
                DataSource = row.GetString(0), InitialCatalog = row.GetString(1),
                UserID = row.GetString(2), Password = row.GetString(3), TrustServerCertificate = true
            };
            await row.CloseAsync();
            await using var tenant = new SqlConnection(cs.ConnectionString);
            await tenant.OpenAsync();
            await using var query = tenant.CreateCommand();
            query.CommandText = """
                SELECT m.PayloadJson FROM dbo.CONV_MENSAJES m
                JOIN dbo.CONV_CONVERSACIONES c ON c.IdConversacion=m.IdConversacion
                WHERE m.IdMensaje=40 AND c.IdNumeroWhatsApp=5 AND m.Direction=N'SALIENTE'
                """;
            var payload = await query.ExecuteScalarAsync() as string ?? "";
            var trace = Regex.Match(payload, @"fbtrace_id[^A-Za-z0-9]+([A-Za-z0-9_-]{6,100})", RegexOptions.IgnoreCase);
            Console.WriteLine($"STORED_TRACE={(trace.Success ? trace.Groups[1].Value : "NO_DISPONIBLE")}");
        }
        catch (Exception) { Console.WriteLine("STORED_TRACE=NO_DISPONIBLE"); }
    }

    private static async Task InspectAsync(HttpClient client, string graphRoot, WhatsAppRuntimeCredential credential,
        WhatsAppEmbeddedSignupOptions options)
    {
        using (var funding = await GetAsync(client, $"{graphRoot}/{credential.WabaId}?fields=primary_funding_id", credential.AccessToken))
        {
            Console.WriteLine($"FUNDING_HTTP={(int)funding.StatusCode}");
            if (!funding.IsSuccessStatusCode)
                await WriteGraphFailureAsync(funding, credential.AccessToken, options.AppSecret);
            if (funding.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(await funding.Content.ReadAsStringAsync());
                var id = json.RootElement.TryGetProperty("primary_funding_id", out var field) ? field.ToString() : "";
                Console.WriteLine($"PRIMARY_FUNDING_ID={(id.Length == 0 ? "NO_DISPONIBLE" : id)}");
                Console.WriteLine($"FUNDING_MATCHES_ERROR_ACCOUNT={(id.Length == 0 ? "NO_DISPONIBLE" : (id == FailedPaidAccount).ToString())}");
            }
        }
        using (var numbers = await GetAsync(client, $"{graphRoot}/{credential.WabaId}/phone_numbers?fields=id", credential.AccessToken))
        {
            Console.WriteLine($"WABA_PHONES_HTTP={(int)numbers.StatusCode}");
            if (numbers.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(await numbers.Content.ReadAsStringAsync());
                if (json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                    Console.WriteLine($"PHONE_IN_WABA={data.EnumerateArray().Any(x => x.TryGetProperty("id", out var id) && id.ToString() == PhoneId)}");
            }
        }
        if (string.IsNullOrWhiteSpace(options.AppId) || string.IsNullOrWhiteSpace(options.AppSecret))
        {
            Console.WriteLine("TOKEN_DEBUG=NO_CONFIGURADO");
            return;
        }
        using var debug = await GetAsync(client, $"{graphRoot}/debug_token?input_token={Uri.EscapeDataString(credential.AccessToken)}",
            $"{options.AppId}|{options.AppSecret}");
        Console.WriteLine($"TOKEN_DEBUG_HTTP={(int)debug.StatusCode}");
        if (!debug.IsSuccessStatusCode) return;
        using var debugJson = JsonDocument.Parse(await debug.Content.ReadAsStringAsync());
        if (!debugJson.RootElement.TryGetProperty("data", out var token) || token.ValueKind != JsonValueKind.Object) return;
        Console.WriteLine($"TOKEN_IS_VALID={Value(token, "is_valid")}");
        Console.WriteLine($"TOKEN_USER_ID={Value(token, "user_id")}");
        Console.WriteLine($"TOKEN_APP_ID={Value(token, "app_id")}");
        Console.WriteLine($"CONFIGURED_APP_ID={options.AppId}");
        foreach (var scope in new[] { "whatsapp_business_messaging", "whatsapp_business_management" })
        {
            var hasScope = token.TryGetProperty("scopes", out var scopes) && scopes.ValueKind == JsonValueKind.Array
                ? scopes.EnumerateArray().Any(x => x.ToString() == scope).ToString() : "NO_DISPONIBLE";
            Console.WriteLine($"SCOPE {scope}={hasScope}");
            var target = "NO_DISPONIBLE";
            if (token.TryGetProperty("granular_scopes", out var granular) && granular.ValueKind == JsonValueKind.Array)
                foreach (var entry in granular.EnumerateArray())
                    if (Value(entry, "scope") == scope && entry.TryGetProperty("target_ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
                        target = ids.EnumerateArray().Any(x => x.ToString() == credential.WabaId).ToString();
            Console.WriteLine($"SCOPE {scope} WABA_TARGET={target}");
            var failedTarget = "NO_DISPONIBLE";
            if (token.TryGetProperty("granular_scopes", out var allScopes) && allScopes.ValueKind == JsonValueKind.Array)
                foreach (var entry in allScopes.EnumerateArray())
                    if (Value(entry, "scope") == scope && entry.TryGetProperty("target_ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
                        failedTarget = ids.EnumerateArray().Any(x => x.ToString() == FailedPaidAccount).ToString();
            Console.WriteLine($"SCOPE {scope} FAILED_ACCOUNT_TARGET={failedTarget}");
        }
        using var linked = await GetAsync(client, $"{graphRoot}/{FailedPaidAccount}/phone_numbers?fields=id", credential.AccessToken);
        Console.WriteLine($"FAILED_ACCOUNT_PHONES_HTTP={(int)linked.StatusCode}");
        if (linked.IsSuccessStatusCode)
        {
            using var linkedJson = JsonDocument.Parse(await linked.Content.ReadAsStringAsync());
            if (linkedJson.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                Console.WriteLine($"FAILED_ACCOUNT_PHONE_MATCH={data.EnumerateArray().Any(x => Value(x, "id") == PhoneId)}");
        }
    }

    private static string Value(JsonElement item, string key) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value)
        ? value.ToString() : "NO_DISPONIBLE";

    private static async Task WriteGraphFailureAsync(HttpResponseMessage response, string token, string appSecret)
    {
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (!json.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object) return;
            Console.WriteLine($"FUNDING_ERROR_CODE={Value(error, "code")} SUBCODE={Value(error, "error_subcode")}");
            var message = Value(error, "message");
            foreach (var secret in new[] { token, appSecret }.Where(s => !string.IsNullOrWhiteSpace(s)))
                message = message.Replace(secret, "[REDACTADO]", StringComparison.Ordinal)
                    .Replace(Uri.EscapeDataString(secret), "[REDACTADO]", StringComparison.Ordinal);
            message = Regex.Replace(message, @"\bEAA[A-Za-z0-9_\-]+", "[REDACTADO]");
            message = Regex.Replace(message, @"https?://\S+", "[URL REDACTADA]", RegexOptions.IgnoreCase);
            message = Regex.Replace(message, @"[\r\n\t]+", " ");
            Console.WriteLine($"FUNDING_ERROR_MESSAGE={message[..Math.Min(message.Length, 400)]}");
        }
        catch (JsonException) { Console.WriteLine("FUNDING_ERROR_MESSAGE=RESPUESTA_NO_JSON"); }
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }
}
