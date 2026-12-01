using AlfaCore.Configuration;
using AlfaCore.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using QRCoder;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlfaCore.Services;

public sealed class ConversacionesConfigService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppEventService appEvents,
    IOptions<WhatsAppOptions> whatsAppOptions,
    IHttpClientFactory httpClientFactory,
    IAppUserSessionService appUserSession,
    IConversacionesAuthorizationService conversacionesAuthorizationService,
    ICentralBasesService centralBasesService,
    IOptions<AlfaCore.Configuration.MercadoLibreCentralOptions>? mercadoLibreCentralOptions = null) : IConversacionesConfigService
{
    private const string ConfigGroup = "CONVERSACIONES";
    private const string DefaultUrgenciaPalabras =
        "no puedo facturar, no me deja facturar, no factura, no anda el sistema, no arranca, no abre el sistema, sistema caido, no hay sistema, se cerro el sistema, no funciona el sistema";
    private const string DefaultWebhookPath = "/api/conversaciones/whatsapp/webhook";
    private const string DefaultInstagramWebhookPath = "/api/conversaciones/instagram/webhook";
    private const string DefaultFacebookWebhookPath = "/api/conversaciones/facebook/webhook";
    private const string DefaultMercadoLibreWebhookPath = "/api/conversaciones/mercadolibre/webhook";
    private const string DefaultMercadoLibreOAuthCallbackPath = "/api/conversaciones/mercadolibre/oauth/callback";
    private const string KnowledgeBaseHeaderName = "X-Knowledge-Base-Id";
    private const int WhatsAppExpectedConfigKeyCount = 21;
    private readonly WhatsAppOptions _fallbackOptions = whatsAppOptions.Value;

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    private TenantConnectionContext ResolveTenantConnection(int? expectedBaseId, string operation)
    {
        // Cuando el caller ya trae un BaseId autoritativo resuelto server-side (el webhook
        // tokenizado de WhatsApp/Instagram/Facebook/MercadoLibre: ver TryResolveWebhookTenantAsync
        // -> SetWebhookOverride en Program.cs), resolvemos exclusivamente contra ese override y
        // NUNCA llamamos a GetActiveSession() -- ni siquiera indirectamente puede terminar
        // evaluando ruta/NavigationManager. Si el override no existe o pertenece a otra base, caemos
        // al camino de sesión de siempre (UI interactiva), que sigue validando el mismatch más abajo.
        if (expectedBaseId is > 0)
        {
            var webhookOverride = sessionService.GetWebhookOverride(expectedBaseId.Value);
            if (webhookOverride is not null)
                return BuildTenantConnectionContext(webhookOverride);
        }

        var active = sessionService.GetActiveSession();
        if (expectedBaseId is > 0 && active?.BaseId != expectedBaseId.Value)
            throw new InvalidOperationException(
                $"La sesión activa no coincide con la base solicitada para Conversaciones.{operation}.");

        if (active is not null)
            return BuildTenantConnectionContext(active);

        return new TenantConnectionContext(null, configuration.GetConnectionString("AlfaGestion")
            ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'."));
    }

    private static TenantConnectionContext BuildTenantConnectionContext(SessionDto session)
        => new(session.BaseId, new SqlConnectionStringBuilder
        {
            DataSource = session.Servidor,
            InitialCatalog = session.BaseDatos,
            UserID = session.Usuario,
            Password = session.Password,
            TrustServerCertificate = session.TrustServerCertificate,
            ApplicationName = "AlfaCore"
        }.ConnectionString);

    public Task<ConversacionWhatsAppConfigDto> GetWhatsAppConfigAsync(CancellationToken ct = default)
        => GetWhatsAppConfigAsync((int?)null, ct);

    public Task<ConversacionWhatsAppConfigDto> GetWhatsAppConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetWhatsAppConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetWhatsAppConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            await using var cmd = new SqlCommand(BuildSelectSql(detailColumn), cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                var key = GetString(rd, 0);
                var value = GetString(rd, 1);
                var detailValue = GetString(rd, 2);
                values[key] = ResolveStoredValue(value, detailValue);
            }

            var config = new ConversacionWhatsAppConfigDto
            {
                ProviderMode = ReadValue(values, "CONV_WHATSAPP_PROVIDER_MODE", string.Empty, ConversacionWhatsAppProviderModes.MetaOnly),
                DefaultProvider = ReadValue(values, "CONV_WHATSAPP_DEFAULT_PROVIDER", string.Empty, ConversacionWhatsAppProviders.MetaCloud),
                VerifyToken = ReadValue(values, "CONV_WHATSAPP_VERIFY_TOKEN", _fallbackOptions.VerifyToken),
                AccessToken = ReadValue(values, "CONV_WHATSAPP_ACCESS_TOKEN", _fallbackOptions.AccessToken),
                PhoneNumberId = ReadValue(values, "CONV_WHATSAPP_PHONE_NUMBER_ID", _fallbackOptions.PhoneNumberId),
                BusinessAccountId = ReadValue(values, "CONV_WHATSAPP_BUSINESS_ACCOUNT_ID", _fallbackOptions.BusinessAccountId),
                AppSecret = ReadValue(values, "CONV_WHATSAPP_APP_SECRET", string.Empty),
                ApiVersion = ReadValue(values, "CONV_WHATSAPP_API_VERSION", _fallbackOptions.ApiVersion, "v22.0"),
                PublicBaseUrl = ReadValue(values, "CONV_WHATSAPP_PUBLIC_BASE_URL", string.Empty),
                WebhookPath = ReadValue(values, "CONV_WHATSAPP_WEBHOOK_PATH", _fallbackOptions.WebhookPath, DefaultWebhookPath),
                WebSessionMode = ReadValue(values, "CONV_WHATSAPP_WEB_SESSION_MODE", string.Empty, ConversacionWhatsAppWebSessionModes.Qr),
                WebPhoneNumber = ReadValue(values, "CONV_WHATSAPP_WEB_PHONE_NUMBER", string.Empty),
                WebSessionStatus = ReadValue(values, "CONV_WHATSAPP_WEB_SESSION_STATUS", string.Empty, ConversacionWhatsAppWebSessionStatuses.Disconnected),
                WebDisplayName = ReadValue(values, "CONV_WHATSAPP_WEB_DISPLAY_NAME", string.Empty),
                WebInstanceName = ReadValue(values, "CONV_WHATSAPP_WEB_INSTANCE_NAME", string.Empty),
                WebPairingToken = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_TOKEN", string.Empty),
                WebPairingCode = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_CODE", string.Empty),
                WebPairingQrPayload = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_QR_PAYLOAD", string.Empty),
                WebPairingQrDataUrl = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_QR_DATA_URL", string.Empty),
                WebPairingGeneratedAtUtc = ReadDateTimeValue(values, "CONV_WHATSAPP_WEB_PAIRING_GENERATED_AT_UTC"),
                WebPairingExpiresAtUtc = ReadDateTimeValue(values, "CONV_WHATSAPP_WEB_PAIRING_EXPIRES_AT_UTC"),
                ConfigSource = ResolveConfigSource(values, WhatsAppExpectedConfigKeyCount)
            };

            if (string.IsNullOrWhiteSpace(config.WebhookPath))
                config.WebhookPath = DefaultWebhookPath;

            return config;
        }, "No se pudo cargar la configuración de WhatsApp.", ct);

    public Task<ConversacionWhatsAppConfigDto> GetWhatsAppConfigAsync(string connectionString, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetWhatsAppConfigForConnection", async token =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("La cadena de conexión es obligatoria para cargar la configuración de WhatsApp.");

            return await LoadWhatsAppConfigFromConnectionAsync(connectionString, token);
        }, "No se pudo cargar la configuración de WhatsApp.", ct);

    private async Task<ConversacionWhatsAppConfigDto> LoadWhatsAppConfigFromConnectionAsync(string connectionString, CancellationToken token)
    {
        await using var cn = new SqlConnection(connectionString);
        await cn.OpenAsync(token);
        var detailColumn = await ResolveDetailColumnAsync(cn, token);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        await using var cmd = new SqlCommand(BuildSelectSql(detailColumn), cn);
        await using var rd = await cmd.ExecuteReaderAsync(token);
        while (await rd.ReadAsync(token))
        {
            var key = GetString(rd, 0);
            var value = GetString(rd, 1);
            var detailValue = GetString(rd, 2);
            values[key] = ResolveStoredValue(value, detailValue);
        }

        var config = new ConversacionWhatsAppConfigDto
        {
            ProviderMode = ReadValue(values, "CONV_WHATSAPP_PROVIDER_MODE", string.Empty, ConversacionWhatsAppProviderModes.MetaOnly),
            DefaultProvider = ReadValue(values, "CONV_WHATSAPP_DEFAULT_PROVIDER", string.Empty, ConversacionWhatsAppProviders.MetaCloud),
            VerifyToken = ReadValue(values, "CONV_WHATSAPP_VERIFY_TOKEN", _fallbackOptions.VerifyToken),
            AccessToken = ReadValue(values, "CONV_WHATSAPP_ACCESS_TOKEN", _fallbackOptions.AccessToken),
            PhoneNumberId = ReadValue(values, "CONV_WHATSAPP_PHONE_NUMBER_ID", _fallbackOptions.PhoneNumberId),
            BusinessAccountId = ReadValue(values, "CONV_WHATSAPP_BUSINESS_ACCOUNT_ID", _fallbackOptions.BusinessAccountId),
            AppSecret = ReadValue(values, "CONV_WHATSAPP_APP_SECRET", string.Empty),
            ApiVersion = ReadValue(values, "CONV_WHATSAPP_API_VERSION", _fallbackOptions.ApiVersion, "v22.0"),
            PublicBaseUrl = ReadValue(values, "CONV_WHATSAPP_PUBLIC_BASE_URL", string.Empty),
            WebhookPath = ReadValue(values, "CONV_WHATSAPP_WEBHOOK_PATH", _fallbackOptions.WebhookPath, DefaultWebhookPath),
            WebSessionMode = ReadValue(values, "CONV_WHATSAPP_WEB_SESSION_MODE", string.Empty, ConversacionWhatsAppWebSessionModes.Qr),
            WebPhoneNumber = ReadValue(values, "CONV_WHATSAPP_WEB_PHONE_NUMBER", string.Empty),
            WebSessionStatus = ReadValue(values, "CONV_WHATSAPP_WEB_SESSION_STATUS", string.Empty, ConversacionWhatsAppWebSessionStatuses.Disconnected),
            WebDisplayName = ReadValue(values, "CONV_WHATSAPP_WEB_DISPLAY_NAME", string.Empty),
            WebInstanceName = ReadValue(values, "CONV_WHATSAPP_WEB_INSTANCE_NAME", string.Empty),
            WebPairingToken = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_TOKEN", string.Empty),
            WebPairingCode = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_CODE", string.Empty),
            WebPairingQrPayload = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_QR_PAYLOAD", string.Empty),
            WebPairingQrDataUrl = ReadValue(values, "CONV_WHATSAPP_WEB_PAIRING_QR_DATA_URL", string.Empty),
            WebPairingGeneratedAtUtc = ReadDateTimeValue(values, "CONV_WHATSAPP_WEB_PAIRING_GENERATED_AT_UTC"),
            WebPairingExpiresAtUtc = ReadDateTimeValue(values, "CONV_WHATSAPP_WEB_PAIRING_EXPIRES_AT_UTC"),
            ConfigSource = ResolveConfigSource(values, WhatsAppExpectedConfigKeyCount)
        };

        if (string.IsNullOrWhiteSpace(config.WebhookPath))
            config.WebhookPath = DefaultWebhookPath;

        return config;
    }

    public async Task SaveWhatsAppConfigAsync(ConversacionWhatsAppConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);

        await ExecuteLoggedAsync("Conversaciones", "SaveWhatsAppConfig", async token =>
        {
            var normalized = Normalize(config);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in BuildItems(normalized))
            {
                var stored = SplitStoredValue(item.Value);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET
                        VALOR = @Valor,
                        {detailColumn} = @ValorAux,
                        GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);

                cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Key.ToUpperInvariant());
                cmd.Parameters.AddWithValue("@Clave", item.Key);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveWhatsAppConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración de WhatsApp actualizada.",
                new
                {
                    normalized.ProviderMode,
                    normalized.DefaultProvider,
                    normalized.PhoneNumberId,
                    normalized.BusinessAccountId,
                    normalized.ApiVersion,
                    normalized.PublicBaseUrl,
                    normalized.WebhookPath,
                    normalized.WebSessionMode,
                    normalized.WebSessionStatus,
                    normalized.WebInstanceName
                },
                token);

            return true;
        }, "No se pudo guardar la configuración de WhatsApp.", ct);
    }

    public Task<ConversacionWhatsAppConfigDto> GenerateWhatsAppWebPairingAsync(ConversacionWhatsAppWebPairingRequestDto request, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GenerateWhatsAppWebPairing", async token =>
        {
            request ??= new ConversacionWhatsAppWebPairingRequestDto();

            var config = await GetWhatsAppConfigAsync(token);
            var normalized = Normalize(config);
            var nowUtc = DateTime.UtcNow;
            var expiresUtc = nowUtc.AddMinutes(2);
            var instanceName = string.IsNullOrWhiteSpace(normalized.WebInstanceName)
                ? $"waweb-{Guid.NewGuid():N}"[..14]
                : normalized.WebInstanceName;
            var pairingToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var pairingCode = request.IncludeTextCode ? BuildPairingCode() : string.Empty;
            var payload = BuildWhatsAppWebPairingPayload(instanceName, normalized.WebSessionMode, normalized.WebPhoneNumber, pairingToken, pairingCode, expiresUtc);
            var qrDataUrl = BuildQrCodeDataUrl(payload);

            normalized.WebInstanceName = instanceName;
            normalized.WebSessionStatus = ConversacionWhatsAppWebSessionStatuses.PendingQr;
            normalized.WebPairingToken = pairingToken;
            normalized.WebPairingCode = pairingCode;
            normalized.WebPairingQrPayload = payload;
            normalized.WebPairingQrDataUrl = qrDataUrl;
            normalized.WebPairingGeneratedAtUtc = nowUtc;
            normalized.WebPairingExpiresAtUtc = expiresUtc;

            await SaveWhatsAppConfigAsync(normalized, token);
            return normalized;
        }, "No se pudo generar el QR de WhatsApp Web.", ct);

    public Task<ConversacionWhatsAppConfigDto> ClearWhatsAppWebPairingAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "ClearWhatsAppWebPairing", async token =>
        {
            var config = await GetWhatsAppConfigAsync(token);
            var normalized = Normalize(config);
            normalized.WebPairingToken = string.Empty;
            normalized.WebPairingCode = string.Empty;
            normalized.WebPairingQrPayload = string.Empty;
            normalized.WebPairingQrDataUrl = string.Empty;
            normalized.WebPairingGeneratedAtUtc = null;
            normalized.WebPairingExpiresAtUtc = null;
            if (!string.Equals(normalized.WebSessionStatus, ConversacionWhatsAppWebSessionStatuses.Connected, StringComparison.OrdinalIgnoreCase))
                normalized.WebSessionStatus = ConversacionWhatsAppWebSessionStatuses.Disconnected;

            await SaveWhatsAppConfigAsync(normalized, token);
            return normalized;
        }, "No se pudo limpiar el emparejamiento de WhatsApp Web.", ct);

    public Task<ConversacionInstagramConfigDto> GetInstagramConfigAsync(CancellationToken ct = default)
        => GetInstagramConfigAsync(null, ct);

    public Task<ConversacionInstagramConfigDto> GetInstagramConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetInstagramConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetInstagramConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            await using var cmd = new SqlCommand(BuildInstagramSelectSql(detailColumn), cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                var key = GetString(rd, 0);
                var value = GetString(rd, 1);
                var detailValue = GetString(rd, 2);
                values[key] = ResolveStoredValue(value, detailValue);
            }

            var config = new ConversacionInstagramConfigDto
            {
                AppId = ReadValue(values, "CONV_INSTAGRAM_APP_ID", string.Empty),
                AppSecret = ReadValue(values, "CONV_INSTAGRAM_APP_SECRET", string.Empty),
                VerifyToken = ReadValue(values, "CONV_INSTAGRAM_VERIFY_TOKEN", string.Empty),
                AccessToken = ReadValue(values, "CONV_INSTAGRAM_ACCESS_TOKEN", string.Empty),
                InstagramAccountId = ReadValue(values, "CONV_INSTAGRAM_ACCOUNT_ID", string.Empty),
                FacebookPageId = ReadValue(values, "CONV_INSTAGRAM_FACEBOOK_PAGE_ID", string.Empty),
                ApiVersion = ReadValue(values, "CONV_INSTAGRAM_API_VERSION", string.Empty, "v22.0"),
                PublicBaseUrl = ReadValue(values, "CONV_INSTAGRAM_PUBLIC_BASE_URL", string.Empty),
                WebhookPath = ReadValue(values, "CONV_INSTAGRAM_WEBHOOK_PATH", string.Empty, DefaultInstagramWebhookPath),
                ConfigSource = ResolveConfigSource(values, 9)
            };

            if (string.IsNullOrWhiteSpace(config.WebhookPath))
                config.WebhookPath = DefaultInstagramWebhookPath;

            return config;
        }, "No se pudo cargar la configuración de Instagram.", ct);

    public async Task SaveInstagramConfigAsync(ConversacionInstagramConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);
        await SaveInstagramConfigCoreAsync(config, ct);
    }

    public async Task SaveInstagramConfigAsSystemAsync(ConversacionInstagramConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await SaveInstagramConfigCoreAsync(config, ct);
    }

    private async Task SaveInstagramConfigCoreAsync(ConversacionInstagramConfigDto config, CancellationToken ct)
    {
        await ExecuteLoggedAsync("Conversaciones", "SaveInstagramConfig", async token =>
        {
            var normalized = Normalize(config);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in BuildItems(normalized))
            {
                var stored = SplitStoredValue(item.Value);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET
                        VALOR = @Valor,
                        {detailColumn} = @ValorAux,
                        GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);

                cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Key.ToUpperInvariant());
                cmd.Parameters.AddWithValue("@Clave", item.Key);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveInstagramConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración de Instagram actualizada.",
                new
                {
                    normalized.AppId,
                    normalized.InstagramAccountId,
                    normalized.FacebookPageId,
                    normalized.ApiVersion,
                    normalized.PublicBaseUrl,
                    normalized.WebhookPath
                },
                token);

            return true;
        }, "No se pudo guardar la configuración de Instagram.", ct);
    }

    public Task<ConversacionFacebookConfigDto> GetFacebookConfigAsync(CancellationToken ct = default)
        => GetFacebookConfigAsync(null, ct);

    public Task<ConversacionFacebookConfigDto> GetFacebookConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetFacebookConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetFacebookConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            await using var cmd = new SqlCommand(BuildFacebookSelectSql(detailColumn), cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                var key = GetString(rd, 0);
                var value = GetString(rd, 1);
                var detailValue = GetString(rd, 2);
                values[key] = ResolveStoredValue(value, detailValue);
            }

            var config = new ConversacionFacebookConfigDto
            {
                AppId = ReadValue(values, "CONV_FACEBOOK_APP_ID", string.Empty),
                AppSecret = ReadValue(values, "CONV_FACEBOOK_APP_SECRET", string.Empty),
                VerifyToken = ReadValue(values, "CONV_FACEBOOK_VERIFY_TOKEN", string.Empty),
                AccessToken = ReadValue(values, "CONV_FACEBOOK_ACCESS_TOKEN", string.Empty),
                PageId = ReadValue(values, "CONV_FACEBOOK_PAGE_ID", string.Empty),
                PageUsername = ReadValue(values, "CONV_FACEBOOK_PAGE_USERNAME", string.Empty),
                ApiVersion = ReadValue(values, "CONV_FACEBOOK_API_VERSION", string.Empty, "v22.0"),
                PublicBaseUrl = ReadValue(values, "CONV_FACEBOOK_PUBLIC_BASE_URL", string.Empty),
                WebhookPath = ReadValue(values, "CONV_FACEBOOK_WEBHOOK_PATH", string.Empty, DefaultFacebookWebhookPath),
                ConfigSource = ResolveConfigSource(values, 9)
            };

            if (string.IsNullOrWhiteSpace(config.WebhookPath))
                config.WebhookPath = DefaultFacebookWebhookPath;

            return config;
        }, "No se pudo cargar la configuración de Facebook.", ct);

    public async Task SaveFacebookConfigAsync(ConversacionFacebookConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);

        await ExecuteLoggedAsync("Conversaciones", "SaveFacebookConfig", async token =>
        {
            var normalized = Normalize(config);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in BuildItems(normalized))
            {
                var stored = SplitStoredValue(item.Value);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET
                        VALOR = @Valor,
                        {detailColumn} = @ValorAux,
                        GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Key.ToUpperInvariant());
                cmd.Parameters.AddWithValue("@Clave", item.Key);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveFacebookConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración de Facebook Messenger actualizada.",
                new
                {
                    normalized.AppId,
                    normalized.PageId,
                    normalized.PageUsername,
                    normalized.ApiVersion,
                    normalized.PublicBaseUrl,
                    normalized.WebhookPath
                },
                token);

            return true;
        }, "No se pudo guardar la configuración de Facebook.", ct);
    }

    public Task<ConversacionMercadoLibreConfigDto> GetMercadoLibreConfigAsync(CancellationToken ct = default)
        => GetMercadoLibreConfigAsync(null, ct);

    public Task<ConversacionMercadoLibreConfigDto> GetMercadoLibreConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetMercadoLibreConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetMercadoLibreConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            await using var cmd = new SqlCommand(BuildMercadoLibreSelectSql(detailColumn), cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                var key = GetString(rd, 0);
                var value = GetString(rd, 1);
                var detailValue = GetString(rd, 2);
                values[key] = ResolveStoredValue(value, detailValue);
            }

            var config = new ConversacionMercadoLibreConfigDto
            {
                ClientId = ReadValue(values, "CONV_MELI_CLIENT_ID", string.Empty),
                ClientSecret = ReadValue(values, "CONV_MELI_CLIENT_SECRET", string.Empty),
                AccessToken = ReadValue(values, "CONV_MELI_ACCESS_TOKEN", string.Empty),
                RefreshToken = ReadValue(values, "CONV_MELI_REFRESH_TOKEN", string.Empty),
                SellerId = ReadValue(values, "CONV_MELI_SELLER_ID", string.Empty),
                SiteId = ReadValue(values, "CONV_MELI_SITE_ID", string.Empty, "MLA"),
                PublicBaseUrl = ReadValue(values, "CONV_MELI_PUBLIC_BASE_URL", string.Empty),
                WebhookPath = ReadValue(values, "CONV_MELI_WEBHOOK_PATH", string.Empty, DefaultMercadoLibreWebhookPath),
                OAuthCallbackPath = ReadValue(values, "CONV_MELI_OAUTH_CALLBACK_PATH", string.Empty, DefaultMercadoLibreOAuthCallbackPath),
                ApiBaseUrl = ReadValue(values, "CONV_MELI_API_BASE_URL", string.Empty, "https://api.mercadolibre.com"),
                ConfigSource = ResolveConfigSource(values, 10)
            };

            if (string.IsNullOrWhiteSpace(config.WebhookPath))
                config.WebhookPath = DefaultMercadoLibreWebhookPath;
            if (string.IsNullOrWhiteSpace(config.OAuthCallbackPath))
                config.OAuthCallbackPath = DefaultMercadoLibreOAuthCallbackPath;

            AplicarCredencialesCentralesMercadoLibre(config, mercadoLibreCentralOptions?.Value);
            return config;
        }, "No se pudo cargar la configuración de Mercado Libre.", ct);

    public async Task SaveMercadoLibreConfigAsync(ConversacionMercadoLibreConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);

        await ExecuteLoggedAsync("Conversaciones", "SaveMercadoLibreConfig", async token =>
        {
            var normalized = Normalize(config);
            // Con la app central, el secreto es de ALFA NET y vive solo en el servidor.
            if (config.CredencialesCentrales)
                normalized.ClientSecret = string.Empty;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in BuildItems(normalized))
            {
                var stored = SplitStoredValue(item.Value);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET
                        VALOR = @Valor,
                        {detailColumn} = @ValorAux,
                        GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Key.ToUpperInvariant());
                cmd.Parameters.AddWithValue("@Clave", item.Key);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveMercadoLibreConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración de Mercado Libre actualizada.",
                new
                {
                    normalized.ClientId,
                    normalized.SellerId,
                    normalized.SiteId,
                    normalized.PublicBaseUrl,
                    normalized.WebhookPath,
                    normalized.OAuthCallbackPath
                },
                token);

            return true;
        }, "No se pudo guardar la configuración de Mercado Libre.", ct);
    }

    /// <summary>
    /// Si la base se conectó con la app central (CONV_MELI_CLIENT_ID = el de ALFA NET y sin secreto propio),
    /// completa en memoria el Client Secret del servidor. Nunca se graba en la base del cliente.
    /// </summary>
    internal static void AplicarCredencialesCentralesMercadoLibre(
        ConversacionMercadoLibreConfigDto config,
        AlfaCore.Configuration.MercadoLibreCentralOptions? central)
    {
        if (central is not { Listo: true }
            || !string.IsNullOrWhiteSpace(config.ClientSecret)
            || !string.Equals(config.ClientId?.Trim(), central.ClientId.Trim(), StringComparison.Ordinal))
            return;

        config.ClientSecret = central.ClientSecret.Trim();
        config.CredencialesCentrales = true;
        if (string.IsNullOrWhiteSpace(config.ApiBaseUrl))
            config.ApiBaseUrl = central.ApiBase;
    }

    public Task SaveMercadoLibreTokensAsync(ConversacionMercadoLibreConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        return ExecuteLoggedAsync("Conversaciones", "SaveMercadoLibreTokens", async token =>
        {
            var items = new[]
            {
                (Key: "CONV_MELI_ACCESS_TOKEN", Value: config.AccessToken ?? string.Empty),
                (Key: "CONV_MELI_REFRESH_TOKEN", Value: config.RefreshToken ?? string.Empty),
                (Key: "CONV_MELI_SELLER_ID", Value: config.SellerId ?? string.Empty)
            };

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in items)
            {
                var stored = SplitStoredValue(item.Value);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET VALOR = @Valor, {detailColumn} = @ValorAux, GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;

                    IF @@ROWCOUNT = 0
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@Clave", item.Key);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);
            return true;
        }, "No se pudieron actualizar las credenciales de Mercado Libre.", ct);
    }

    public Task<ConversacionWebChatConfigDto> GetWebChatConfigAsync(CancellationToken ct = default)
        => GetWebChatConfigAsync(null, ct);

    public Task<ConversacionWebChatConfigDto> GetWebChatConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetWebChatConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetWebChatConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            await using var cmd = new SqlCommand(BuildWebChatSelectSql(detailColumn), cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                var key = GetString(rd, 0);
                var value = GetString(rd, 1);
                var detailValue = GetString(rd, 2);
                values[key] = ResolveStoredValue(value, detailValue);
            }

            return new ConversacionWebChatConfigDto
            {
                Activo = ReadValue(values, "CONV_WEBCHAT_ACTIVO", string.Empty) == "1",
                DominiosPermitidos = ReadValue(values, "CONV_WEBCHAT_DOMINIOS_PERMITIDOS", string.Empty),
                MensajeBienvenida = ReadValue(values, "CONV_WEBCHAT_MENSAJE_BIENVENIDA", string.Empty, ConversacionWebChatConfigDto.DefaultMensajeBienvenida),
                Titulo = ReadValue(values, "CONV_WEBCHAT_TITULO", string.Empty, ConversacionWebChatConfigDto.DefaultTitulo),
                Color = ReadValue(values, "CONV_WEBCHAT_COLOR", string.Empty, ConversacionWebChatConfigDto.DefaultColor),
                PermiteImagenes = ReadValue(values, "CONV_WEBCHAT_IMAGENES", string.Empty, "1") != "0",
                PermiteAudios = ReadValue(values, "CONV_WEBCHAT_AUDIOS", string.Empty, "1") != "0",
                SiteKey = ReadValue(values, "CONV_WEBCHAT_SITE_KEY", string.Empty),
                ConfigSource = values.Count == 0 ? "sin_configurar" : "TA_CONFIGURACION"
            };
        }, "No se pudo cargar la configuración del chat del sitio web.", ct);

    public async Task SaveWebChatConfigAsync(ConversacionWebChatConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);

        await ExecuteLoggedAsync("Conversaciones", "SaveWebChatConfig", async token =>
        {
            // CONV_WEBCHAT_SITE_KEY no se graba acá: solo la genera EnsureLocalWebChatSiteKeyAsync,
            // para que guardar la pantalla nunca pise ni invente una clave ya publicada en un sitio.
            var items = new[]
            {
                ("CONV_WEBCHAT_ACTIVO", config.Activo ? "1" : "0"),
                ("CONV_WEBCHAT_DOMINIOS_PERMITIDOS", string.Join(", ", config.GetDominiosPermitidos())),
                ("CONV_WEBCHAT_MENSAJE_BIENVENIDA", (config.MensajeBienvenida ?? string.Empty).Trim()),
                ("CONV_WEBCHAT_TITULO", (config.Titulo ?? string.Empty).Trim()),
                ("CONV_WEBCHAT_COLOR", config.ColorSeguro),
                ("CONV_WEBCHAT_IMAGENES", config.PermiteImagenes ? "1" : "0"),
                ("CONV_WEBCHAT_AUDIOS", config.PermiteAudios ? "1" : "0")
            };

            await UpsertConfigItemsAsync(items, token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveWebChatConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración del chat del sitio web actualizada.",
                new { config.Activo, Dominios = config.GetDominiosPermitidos() },
                token);

            return true;
        }, "No se pudo guardar la configuración del chat del sitio web.", ct);
    }

    public async Task<string> EnsureLocalWebChatSiteKeyAsync(CancellationToken ct = default)
    {
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);

        return await ExecuteLoggedAsync("Conversaciones", "EnsureLocalWebChatSiteKey", async token =>
        {
            var current = await GetWebChatConfigAsync(token);
            if (WebChatSiteKeys.IsValidFormat(current.SiteKey))
                return current.SiteKey;

            var siteKey = WebChatSiteKeys.Generate();
            await UpsertConfigItemsAsync([("CONV_WEBCHAT_SITE_KEY", siteKey)], token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "EnsureLocalWebChatSiteKey",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Clave del chat del sitio web generada.",
                null,
                token);

            return siteKey;
        }, "No se pudo generar la clave del chat del sitio web.", ct);
    }

    private async Task UpsertConfigItemsAsync(IEnumerable<(string Key, string Value)> items, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct);
        var detailColumn = await ResolveDetailColumnAsync(cn, ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        foreach (var item in items)
        {
            var stored = SplitStoredValue(item.Value);
            var sql = $"""
                UPDATE dbo.TA_CONFIGURACION
                SET
                    VALOR = @Valor,
                    {detailColumn} = @ValorAux,
                    GRUPO = @Grupo
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                IF @@ROWCOUNT = 0
                BEGIN
                    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                    VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                END;
                """;

            await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
            cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Key.ToUpperInvariant());
            cmd.Parameters.AddWithValue("@Clave", item.Key);
            cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
            cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
            cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public Task<ConversacionAlfaKnowledgeConfigDto> GetAlfaKnowledgeConfigAsync(CancellationToken ct = default)
        => GetAlfaKnowledgeConfigAsync(null, ct);

    public Task<ConversacionAlfaKnowledgeConfigDto> GetAlfaKnowledgeConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetAlfaKnowledgeConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetAlfaKnowledgeConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            await using var cmd = new SqlCommand(BuildAlfaKnowledgeSelectSql(detailColumn), cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                var key = GetString(rd, 0);
                var value = GetString(rd, 1);
                var detailValue = GetString(rd, 2);
                values[key] = ResolveStoredValue(value, detailValue);
            }

            return new ConversacionAlfaKnowledgeConfigDto
            {
                BaseUrl = ReadValue(values, "CONV_ALFAKNOWLEDGE_BASE_URL", string.Empty),
                ApiKey = ReadValue(values, "CONV_ALFAKNOWLEDGE_API_KEY", string.Empty),
                KnowledgeBaseId = ReadValue(values, "CONV_ALFAKNOWLEDGE_KNOWLEDGE_BASE_ID", string.Empty),
                Instrucciones = ReadValue(values, "CONV_ALFAKNOWLEDGE_INSTRUCCIONES", string.Empty),
                TimeoutSeconds = ReadIntValue(values, "CONV_ALFAKNOWLEDGE_TIMEOUT_SECONDS", 0, 15),
                ConfigSource = values.Count == 0 ? "sin_configurar" : "TA_CONFIGURACION"
            };
        }, "No se pudo cargar la configuración de AlfaKnowledge.", ct);

    public async Task SaveAlfaKnowledgeConfigAsync(ConversacionAlfaKnowledgeConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await conversacionesAuthorizationService.EnsureCanManageAsync(ct);
        await SaveAlfaKnowledgeConfigForConnectionAsync(ConnectionString, config, ct);
    }

    public Task SaveAlfaKnowledgeConfigForConnectionAsync(string connectionString, ConversacionAlfaKnowledgeConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("La cadena de conexión es obligatoria para guardar la configuración de AlfaKnowledge.");

        return ExecuteLoggedAsync("Conversaciones", "SaveAlfaKnowledgeConfig", async token =>
        {
            var normalized = Normalize(config);

            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in BuildItems(normalized))
            {
                var stored = SplitStoredValue(item.Value);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET
                        VALOR = @Valor,
                        {detailColumn} = @ValorAux,
                        GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Key.ToUpperInvariant());
                cmd.Parameters.AddWithValue("@Clave", item.Key);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveAlfaKnowledgeConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración de AlfaKnowledge actualizada.",
                new
                {
                    normalized.BaseUrl,
                    normalized.TimeoutSeconds
                },
                token);

            return true;
        }, "No se pudo guardar la configuración de AlfaKnowledge.", ct);
    }

    public Task<ConversacionAutomatizacionesConfigDto> GetAutomatizacionesConfigAsync(CancellationToken ct = default)
        => GetAutomatizacionesConfigAsync(null, ct);

    public Task<ConversacionAutomatizacionesConfigDto> GetAutomatizacionesConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetAutomatizacionesConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetAutomatizacionesConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Bloque propio para que el DataReader se cierre antes de leer CONV_ASISTENTE en la misma
            // conexión (sin MARS, dos readers abiertos a la vez tiran "ya hay un DataReader abierto").
            await using (var cmd = new SqlCommand(BuildAutomatizacionesSelectSql(detailColumn), cn))
            await using (var rd = await cmd.ExecuteReaderAsync(token))
            {
                while (await rd.ReadAsync(token))
                {
                    var key = GetString(rd, 0);
                    var value = GetString(rd, 1);
                    var detailValue = GetString(rd, 2);
                    values[key] = ResolveStoredValue(value, detailValue);
                }
            }

            var dias = ReadValue(values, "CONV_AUTOMATIZACIONES_DIAS", string.Empty, "LUN,MAR,MIE,JUE,VIE")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var diasSet = new HashSet<string>(dias, StringComparer.OrdinalIgnoreCase);

            var asistente = await ReadAsistenteAsync(cn, token);

            return new ConversacionAutomatizacionesConfigDto
            {
                AsistenteComportamiento = asistente.Comportamiento,
                AsistenteInformacion = asistente.Informacion,
                AsistentePolitica = asistente.Politica,
                Activo = ReadValue(values, "CONV_AUTOMATIZACIONES_ACTIVO", string.Empty) == "1",
                MensajeFueraHorario = ReadValue(values, "CONV_AUTOMATIZACIONES_MENSAJE", string.Empty,
                    "Gracias por escribirnos. Estamos fuera de nuestro horario de atención, te vamos a responder a la brevedad."),
                Lunes = diasSet.Contains("LUN"),
                Martes = diasSet.Contains("MAR"),
                Miercoles = diasSet.Contains("MIE"),
                Jueves = diasSet.Contains("JUE"),
                Viernes = diasSet.Contains("VIE"),
                Sabado = diasSet.Contains("SAB"),
                Domingo = diasSet.Contains("DOM"),
                HoraDesde = ReadValue(values, "CONV_AUTOMATIZACIONES_HORA_DESDE", string.Empty, "09:00"),
                HoraHasta = ReadValue(values, "CONV_AUTOMATIZACIONES_HORA_HASTA", string.Empty, "18:00"),
                BienvenidaActivo = ReadValue(values, "CONV_BIENVENIDA_ACTIVO", string.Empty) == "1",
                BienvenidaMensaje = ReadValue(values, "CONV_BIENVENIDA_MENSAJE", string.Empty,
                    "¡Hola! Gracias por escribirnos. En un momento te atendemos. 🙂"),
                BotActivo = ReadValue(values, "CONV_BOT_ACTIVO", string.Empty) == "1",
                BotSoloSinAsignar = ReadValue(values, "CONV_BOT_SOLO_SIN_ASIGNAR", string.Empty, "1") != "0",
                BotPalabrasEscalado = ReadValue(values, "CONV_BOT_PALABRAS_ESCALADO", string.Empty,
                    "humano, persona, reclamo, operador, hablar con alguien"),
                BotMaxRespuestas = ReadIntValue(values, "CONV_BOT_MAX_RESPUESTAS", 0, 5),
                BotSoloFueraHorario = ReadValue(values, "CONV_BOT_SOLO_FUERA_HORARIO", string.Empty) == "1",
                BotEsperaMinutos = ReadIntValue(values, "CONV_BOT_ESPERA_MINUTOS", 0, 0),
                // 0 es un valor válido (no agrupa): ReadIntValue lo tomaría como "sin cargar".
                BotAgruparSegundos = int.TryParse(ReadValue(values, "CONV_BOT_AGRUPAR_SEGUNDOS", string.Empty), out var agrupar)
                    ? Math.Clamp(agrupar, 0, 60) : 6,
                BotPausaTrasTecnicoHoras = int.TryParse(ReadValue(values, "CONV_BOT_PAUSA_TECNICO_HORAS", string.Empty), out var pausaTecnico)
                    ? Math.Clamp(pausaTecnico, 0, 720) : 24,
                BotTicketCriterio = ReadValue(values, "CONV_BOT_TICKET_CRITERIO", string.Empty),
                BotContextoHoras = int.TryParse(ReadValue(values, "CONV_BOT_CONTEXTO_HORAS", string.Empty), out var contextoHoras)
                    ? Math.Clamp(contextoHoras, 0, 2160) : 48,
                AsistenteModelo = NormalizarModeloAsistente(ReadValue(values, "CONV_ASISTENTE_MODELO", string.Empty)),
                BotCanales = ParseBotCanales(ReadValue(values, "CONV_BOT_CANALES", string.Empty)),
                BotGeneraTicket = ReadValue(values, "CONV_BOT_GENERA_TICKET", string.Empty, "1") != "0",
                BotTicketEtiqueta = ReadValue(values, "CONV_BOT_TICKET_ETIQUETA", string.Empty, "Bot"),
                BotWebPideDatos = ReadValue(values, "CONV_BOT_WEB_PIDE_DATOS", string.Empty, "1") != "0",
                AutoCierreActivo = ReadValue(values, "CONV_AUTOCIERRE_ACTIVO", string.Empty) == "1",
                AutoCierreHorasAviso = ReadIntValue(values, "CONV_AUTOCIERRE_HORAS_AVISO", 0, 23),
                AutoCierreHorasCierre = ReadIntValue(values, "CONV_AUTOCIERRE_HORAS_CIERRE", 0, 24),
                AutoCierreMensajeAviso = ReadValue(values, "CONV_AUTOCIERRE_MENSAJE_AVISO", string.Empty,
                    "¿Seguís ahí? Si no tenemos novedades, vamos a cerrar esta conversación. Escribinos cuando quieras. 🙂"),
                AutoCierreMensajeCierre = ReadValue(values, "CONV_AUTOCIERRE_MENSAJE_CIERRE", string.Empty,
                    "Cerramos esta conversación por inactividad. Cuando lo necesites, escribinos de nuevo. ¡Gracias!"),
                SlaActivo = ReadValue(values, "CONV_SLA_ACTIVO", string.Empty) == "1",
                SlaHorasRecordatorio = ReadIntValue(values, "CONV_SLA_HORAS_RECORDATORIO", 0, 2),
                EncuestaActiva = ReadValue(values, "CONV_ENCUESTA_ACTIVA", string.Empty) == "1",
                EncuestaPregunta = ReadValue(values, "CONV_ENCUESTA_PREGUNTA", string.Empty, ConversacionEncuestaTextos.PreguntaPorDefecto),
                // 0 es válido (encuesta en cada cierre): no usar ReadIntValue, que lo descarta.
                EncuestaDiasEntre = values.TryGetValue("CONV_ENCUESTA_DIAS_ENTRE", out var encuestaDias)
                                    && int.TryParse(encuestaDias, NumberStyles.Integer, CultureInfo.InvariantCulture, out var encuestaDiasValor)
                    ? ConversacionAutomatizacionesConfigDto.NormalizarEncuestaDiasEntre(encuestaDiasValor)
                    : ConversacionAutomatizacionesConfigDto.EncuestaDiasEntrePorDefecto,
                SlaHorasReasignar = ReadIntValue(values, "CONV_SLA_HORAS_REASIGNAR", 0, 4),
                AsistenteFueraHorario = ReadValue(values, "CONV_ASISTENTE_FUERA_HORARIO", string.Empty) == "1",
                AsistenteUrgenciaPalabras = ReadValue(values, "CONV_ASISTENTE_URGENCIA_PALABRAS", string.Empty, DefaultUrgenciaPalabras),
                AsistenteUrgenciaTemplate = ReadValue(values, "CONV_ASISTENTE_URGENCIA_TEMPLATE", string.Empty, "cliente_consultando_urgencia"),
                AsistenteUrgenciaTecnicos = ParseDelimitedList(ReadValue(values, "CONV_ASISTENTE_URGENCIA_TECNICOS", string.Empty)),
                AsistenteUsaKnowledge = ReadValue(values, "CONV_ASISTENTE_USA_KNOWLEDGE", string.Empty, "1") != "0",
                AsistenteHerramientaPrecios = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_PRECIOS", string.Empty) == "1",
                AsistenteHerramientaSaldoCliente = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_SALDO_CLIENTE", string.Empty) == "1",
                AsistenteHerramientaSaldoProveedor = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_SALDO_PROVEEDOR", string.Empty) == "1",
                AsistenteHerramientaPedidos = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_PEDIDOS", string.Empty) == "1",
                AsistenteHerramientaPortalLink = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_PORTAL_LINK", string.Empty) == "1",
                AsistenteAutogestionPortal = ReadValue(values, "CONV_ASISTENTE_AUTOGESTION_PORTAL", string.Empty) == "1",
                AsistenteTranscribeAudios = ReadValue(values, "CONV_ASISTENTE_TRANSCRIBE_AUDIOS", string.Empty) == "1",
                AsistenteLeeImagenes = ReadValue(values, "CONV_ASISTENTE_LEE_IMAGENES", string.Empty) == "1",
                AsistentePortalAccesoDirecto = ReadValue(values, "CONV_ASISTENTE_PORTAL_ACCESO_DIRECTO", string.Empty) == "1",
                AsistenteHerramientaTomarPedidos = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_TOMAR_PEDIDOS", string.Empty) == "1",
                AsistenteHerramientaAltaClientes = ReadValue(values, "CONV_ASISTENTE_HERRAMIENTA_ALTA_CLIENTES", string.Empty) == "1",
                AsistenteIdentificaPorTelefono = ReadValue(values, "CONV_ASISTENTE_IDENTIFICA_POR_TELEFONO", string.Empty) == "1",
                AsistenteConfirmaIdentidad = ReadValue(values, "CONV_ASISTENTE_CONFIRMA_IDENTIDAD", string.Empty, "1") != "0",
                CatalogoMuestraPrecioConsumidor = CatalogoPrecioConsumidorSetting.EstaActivo(ReadValue(values, CatalogoPrecioConsumidorSetting.Clave, string.Empty)),
                InformeInstrucciones = ReadValue(values, "CONV_INFORME_INSTRUCCIONES", string.Empty, ConversacionAutomatizacionesConfigDto.DefaultInformeInstrucciones),
                ConfigSource = values.Count == 0 ? "sin_configurar" : "TA_CONFIGURACION"
            };
        }, "No se pudo cargar la configuración de automatizaciones.", ct);

    public Task SaveAutomatizacionesConfigAsync(ConversacionAutomatizacionesConfigDto config, CancellationToken ct = default)
        => SaveAutomatizacionesConfigAsync(config, ConversacionAutomatizacionSeccion.Todas, ct);

    public Task SaveAutomatizacionesConfigAsync(
        ConversacionAutomatizacionesConfigDto config,
        ConversacionAutomatizacionSeccion secciones,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if ((secciones & ConversacionAutomatizacionSeccion.Todas) == ConversacionAutomatizacionSeccion.Ninguna)
            throw new ArgumentException("Indicá al menos una sección de automatizaciones para guardar.", nameof(secciones));

        return ExecuteLoggedAsync("Conversaciones", "SaveAutomatizacionesConfig", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            var items = BuildAutomatizacionesItems(config, secciones);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var item in items)
            {
                var stored = SplitStoredValue(item.Valor);
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET
                        VALOR = @Valor,
                        {detailColumn} = @ValorAux,
                        GRUPO = @Grupo
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                        VALUES (@Clave, @Valor, @ValorAux, @Grupo);
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@ClaveNormalizada", item.Clave.ToUpperInvariant());
                cmd.Parameters.AddWithValue("@Clave", item.Clave);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
                cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
                cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
                await cmd.ExecuteNonQueryAsync(token);
            }

            if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Asistente))
                await SaveAsistenteAsync(cn, (SqlTransaction)tx, config, token);

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveAutomatizacionesConfig",
                "TA_CONFIGURACION",
                ConfigGroup,
                "Configuración de automatizaciones actualizada.",
                new { Secciones = secciones.ToString(), Claves = items.Select(x => x.Clave).ToArray() },
                token);

            return true;
        }, "No se pudo guardar la configuración de automatizaciones.", ct);
    }

    /// <summary>
    /// Claves de TA_CONFIGURACION que graba cada sección de automatizaciones. Cada clave pertenece a
    /// una sola sección; el contenido de CONV_ASISTENTE (comportamiento, información, política) va
    /// aparte y se graba solo con <see cref="ConversacionAutomatizacionSeccion.Asistente"/>.
    /// </summary>
    internal static IReadOnlyList<(string Clave, string Valor)> BuildAutomatizacionesItems(
        ConversacionAutomatizacionesConfigDto config,
        ConversacionAutomatizacionSeccion secciones)
    {
        var inv = CultureInfo.InvariantCulture;
        var items = new List<(string Clave, string Valor)>();

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Horario))
        {
            var dias = new List<string>();
            if (config.Lunes) dias.Add("LUN");
            if (config.Martes) dias.Add("MAR");
            if (config.Miercoles) dias.Add("MIE");
            if (config.Jueves) dias.Add("JUE");
            if (config.Viernes) dias.Add("VIE");
            if (config.Sabado) dias.Add("SAB");
            if (config.Domingo) dias.Add("DOM");

            items.Add(("CONV_AUTOMATIZACIONES_ACTIVO", config.Activo ? "1" : "0"));
            items.Add(("CONV_AUTOMATIZACIONES_MENSAJE", (config.MensajeFueraHorario ?? string.Empty).Trim()));
            items.Add(("CONV_AUTOMATIZACIONES_DIAS", string.Join(',', dias)));
            items.Add(("CONV_AUTOMATIZACIONES_HORA_DESDE", (config.HoraDesde ?? string.Empty).Trim()));
            items.Add(("CONV_AUTOMATIZACIONES_HORA_HASTA", (config.HoraHasta ?? string.Empty).Trim()));
        }

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Bienvenida))
        {
            items.Add(("CONV_BIENVENIDA_ACTIVO", config.BienvenidaActivo ? "1" : "0"));
            items.Add(("CONV_BIENVENIDA_MENSAJE", (config.BienvenidaMensaje ?? string.Empty).Trim()));
        }

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Asistente))
        {
            items.Add(("CONV_BOT_ACTIVO", config.BotActivo ? "1" : "0"));
            items.Add(("CONV_BOT_SOLO_SIN_ASIGNAR", config.BotSoloSinAsignar ? "1" : "0"));
            items.Add(("CONV_BOT_PALABRAS_ESCALADO", (config.BotPalabrasEscalado ?? string.Empty).Trim()));
            items.Add(("CONV_BOT_MAX_RESPUESTAS", (config.BotMaxRespuestas <= 0 ? 5 : config.BotMaxRespuestas).ToString(inv)));
            items.Add(("CONV_BOT_SOLO_FUERA_HORARIO", config.BotSoloFueraHorario ? "1" : "0"));
            items.Add(("CONV_BOT_ESPERA_MINUTOS", Math.Max(0, config.BotEsperaMinutos).ToString(inv)));
            items.Add(("CONV_BOT_AGRUPAR_SEGUNDOS", Math.Clamp(config.BotAgruparSegundos, 0, 60).ToString(inv)));
            items.Add(("CONV_BOT_CANALES", FormatBotCanales(config.BotCanales)));
            items.Add(("CONV_BOT_GENERA_TICKET", config.BotGeneraTicket ? "1" : "0"));
            items.Add(("CONV_BOT_TICKET_ETIQUETA", (config.BotTicketEtiqueta ?? string.Empty).Trim()));
            items.Add(("CONV_BOT_TICKET_CRITERIO", (config.BotTicketCriterio ?? string.Empty).Trim()));
            items.Add(("CONV_BOT_PAUSA_TECNICO_HORAS", Math.Clamp(config.BotPausaTrasTecnicoHoras, 0, 720).ToString(inv)));
            items.Add(("CONV_BOT_CONTEXTO_HORAS", Math.Clamp(config.BotContextoHoras, 0, 2160).ToString(inv)));
            items.Add(("CONV_ASISTENTE_MODELO", NormalizarModeloAsistente(config.AsistenteModelo)));
            items.Add(("CONV_BOT_WEB_PIDE_DATOS", config.BotWebPideDatos ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_FUERA_HORARIO", config.AsistenteFueraHorario ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_URGENCIA_PALABRAS", (config.AsistenteUrgenciaPalabras ?? string.Empty).Trim()));
            items.Add(("CONV_ASISTENTE_URGENCIA_TEMPLATE", string.IsNullOrWhiteSpace(config.AsistenteUrgenciaTemplate) ? "cliente_consultando_urgencia" : config.AsistenteUrgenciaTemplate.Trim()));
            items.Add(("CONV_ASISTENTE_URGENCIA_TECNICOS", string.Join(',', NormalizeDelimitedList(config.AsistenteUrgenciaTecnicos))));
            items.Add(("CONV_ASISTENTE_USA_KNOWLEDGE", config.AsistenteUsaKnowledge ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_PRECIOS", config.AsistenteHerramientaPrecios ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_SALDO_CLIENTE", config.AsistenteHerramientaSaldoCliente ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_SALDO_PROVEEDOR", config.AsistenteHerramientaSaldoProveedor ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_PEDIDOS", config.AsistenteHerramientaPedidos ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_PORTAL_LINK", config.AsistenteHerramientaPortalLink ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_AUTOGESTION_PORTAL", config.AsistenteAutogestionPortal ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_TRANSCRIBE_AUDIOS", config.AsistenteTranscribeAudios ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_LEE_IMAGENES", config.AsistenteLeeImagenes ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_PORTAL_ACCESO_DIRECTO", config.AsistentePortalAccesoDirecto ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_TOMAR_PEDIDOS", config.AsistenteHerramientaTomarPedidos ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_HERRAMIENTA_ALTA_CLIENTES", config.AsistenteHerramientaAltaClientes ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_IDENTIFICA_POR_TELEFONO", config.AsistenteIdentificaPorTelefono ? "1" : "0"));
            items.Add(("CONV_ASISTENTE_CONFIRMA_IDENTIDAD", config.AsistenteConfirmaIdentidad ? "1" : "0"));
            items.Add((CatalogoPrecioConsumidorSetting.Clave, CatalogoPrecioConsumidorSetting.Serializar(config.CatalogoMuestraPrecioConsumidor)));
        }

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.AutoCierre))
        {
            items.Add(("CONV_AUTOCIERRE_ACTIVO", config.AutoCierreActivo ? "1" : "0"));
            items.Add(("CONV_AUTOCIERRE_HORAS_AVISO", (config.AutoCierreHorasAviso <= 0 ? 23 : config.AutoCierreHorasAviso).ToString(inv)));
            items.Add(("CONV_AUTOCIERRE_HORAS_CIERRE", (config.AutoCierreHorasCierre <= 0 ? 24 : config.AutoCierreHorasCierre).ToString(inv)));
            items.Add(("CONV_AUTOCIERRE_MENSAJE_AVISO", (config.AutoCierreMensajeAviso ?? string.Empty).Trim()));
            items.Add(("CONV_AUTOCIERRE_MENSAJE_CIERRE", (config.AutoCierreMensajeCierre ?? string.Empty).Trim()));
        }

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Encuesta))
        {
            items.Add(("CONV_ENCUESTA_ACTIVA", config.EncuestaActiva ? "1" : "0"));
            items.Add(("CONV_ENCUESTA_PREGUNTA", string.IsNullOrWhiteSpace(config.EncuestaPregunta)
                ? ConversacionEncuestaTextos.PreguntaPorDefecto
                : config.EncuestaPregunta.Trim()));
            items.Add(("CONV_ENCUESTA_DIAS_ENTRE",
                ConversacionAutomatizacionesConfigDto.NormalizarEncuestaDiasEntre(config.EncuestaDiasEntre).ToString(inv)));
        }

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Sla))
        {
            items.Add(("CONV_SLA_ACTIVO", config.SlaActivo ? "1" : "0"));
            items.Add(("CONV_SLA_HORAS_RECORDATORIO", (config.SlaHorasRecordatorio <= 0 ? 2 : config.SlaHorasRecordatorio).ToString(inv)));
            items.Add(("CONV_SLA_HORAS_REASIGNAR", (config.SlaHorasReasignar <= 0 ? 4 : config.SlaHorasReasignar).ToString(inv)));
        }

        if (secciones.HasFlag(ConversacionAutomatizacionSeccion.Informe))
            items.Add(("CONV_INFORME_INSTRUCCIONES", (config.InformeInstrucciones ?? string.Empty).Trim()));

        return items;
    }

    public Task<IReadOnlyList<ConversacionReglaDto>> GetReglasAsync(CancellationToken ct = default)
        => GetReglasAsync(null, ct);

    public Task<IReadOnlyList<ConversacionReglaDto>> GetReglasAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetReglas", async token =>
        {
            var reglas = new List<ConversacionReglaDto>();
            var tenant = ResolveTenantConnection(expectedBaseId, "GetReglas");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);

            // La tabla puede no existir todavía en bases donde no corrió la migración: devolvemos vacío.
            const string sql = """
                IF OBJECT_ID(N'dbo.CONV_REGLAS', N'U') IS NULL
                    SELECT TOP (0) 0 AS IdRegla, N'' AS Nombre, CAST(0 AS bit) AS Activa, 0 AS Orden,
                        N'' AS TipoCoincidencia, N'' AS Palabras, N'' AS Canal, CAST(0 AS bit) AS SoloSinAsignar,
                        N'' AS RespuestaTexto, N'' AS AsignarTecnico, N'' AS Prioridad, CAST(0 AS bit) AS Detener,
                        N'SIEMPRE' AS Horario, CAST(0 AS bit) AS SoloPrimerContacto
                ELSE
                    SELECT IdRegla, ISNULL(Nombre, N''), ISNULL(Activa, 0), ISNULL(Orden, 100),
                        ISNULL(TipoCoincidencia, N'CONTIENE'), ISNULL(Palabras, N''), ISNULL(Canal, N''),
                        ISNULL(SoloSinAsignar, 1), ISNULL(RespuestaTexto, N''), ISNULL(LTRIM(RTRIM(AsignarTecnico)), N''),
                        ISNULL(Prioridad, N''), ISNULL(Detener, 1),
                        ISNULL(Horario, N'SIEMPRE'), ISNULL(SoloPrimerContacto, 0)
                    FROM dbo.CONV_REGLAS
                    ORDER BY Orden, IdRegla;
                """;

            await using var cmd = new SqlCommand(sql, cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
            {
                reglas.Add(new ConversacionReglaDto
                {
                    IdRegla = rd.GetInt32(0),
                    Nombre = GetString(rd, 1),
                    Activa = GetBool(rd, 2),
                    Orden = rd.IsDBNull(3) ? 100 : rd.GetInt32(3),
                    TipoCoincidencia = GetString(rd, 4),
                    Palabras = GetString(rd, 5),
                    Canal = GetString(rd, 6),
                    SoloSinAsignar = GetBool(rd, 7),
                    RespuestaTexto = GetString(rd, 8),
                    AsignarTecnico = GetString(rd, 9),
                    Prioridad = GetString(rd, 10),
                    Detener = GetBool(rd, 11),
                    Horario = GetString(rd, 12),
                    SoloPrimerContacto = GetBool(rd, 13)
                });
            }

            return (IReadOnlyList<ConversacionReglaDto>)reglas;
        }, "No se pudieron cargar las reglas de conversaciones.", ct);

    public Task<int> SaveReglaAsync(ConversacionReglaDto regla, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(regla);
        if (string.IsNullOrWhiteSpace(regla.Nombre))
            throw new InvalidOperationException("La regla necesita un nombre.");

        return ExecuteLoggedAsync("Conversaciones", "SaveRegla", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            var tipo = NormalizeTipoCoincidencia(regla.TipoCoincidencia);
            var canal = NormalizeReglaCanal(regla.Canal);
            var prioridad = NormalizeReglaPrioridad(regla.Prioridad);
            var horario = NormalizeReglaHorario(regla.Horario);
            var tecnico = string.IsNullOrWhiteSpace(regla.AsignarTecnico) ? null : regla.AsignarTecnico.Trim();
            var usuario = appUserSession.GetCurrentUserName("SYSTEM");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);

            await using var cmd = new SqlCommand(regla.IdRegla > 0
                ? """
                    UPDATE dbo.CONV_REGLAS SET
                        Nombre = @Nombre, Activa = @Activa, Orden = @Orden, TipoCoincidencia = @Tipo,
                        Palabras = @Palabras, Canal = @Canal, SoloSinAsignar = @SoloSinAsignar,
                        RespuestaTexto = @Respuesta, AsignarTecnico = @Tecnico, Prioridad = @Prioridad,
                        Detener = @Detener, Horario = @Horario, SoloPrimerContacto = @SoloPrimerContacto,
                        FechaModificacion = GETDATE(), UsuarioModificacion = @Usuario
                    WHERE IdRegla = @IdRegla;
                    SELECT @IdRegla;
                    """
                : """
                    INSERT INTO dbo.CONV_REGLAS
                        (Nombre, Activa, Orden, TipoCoincidencia, Palabras, Canal, SoloSinAsignar,
                         RespuestaTexto, AsignarTecnico, Prioridad, Detener, Horario, SoloPrimerContacto,
                         FechaAlta, UsuarioAlta)
                    VALUES
                        (@Nombre, @Activa, @Orden, @Tipo, @Palabras, @Canal, @SoloSinAsignar,
                         @Respuesta, @Tecnico, @Prioridad, @Detener, @Horario, @SoloPrimerContacto,
                         GETDATE(), @Usuario);
                    SELECT CAST(SCOPE_IDENTITY() AS int);
                    """, cn);

            cmd.Parameters.AddWithValue("@Nombre", regla.Nombre.Trim());
            cmd.Parameters.AddWithValue("@Activa", regla.Activa);
            cmd.Parameters.AddWithValue("@Orden", regla.Orden <= 0 ? 100 : regla.Orden);
            cmd.Parameters.AddWithValue("@Tipo", tipo);
            cmd.Parameters.AddWithValue("@Palabras", (regla.Palabras ?? string.Empty).Trim());
            cmd.Parameters.AddWithValue("@Canal", canal);
            cmd.Parameters.AddWithValue("@SoloSinAsignar", regla.SoloSinAsignar);
            cmd.Parameters.AddWithValue("@Respuesta", (regla.RespuestaTexto ?? string.Empty).Trim());
            cmd.Parameters.AddWithValue("@Tecnico", DbNullable(tecnico));
            cmd.Parameters.AddWithValue("@Prioridad", string.IsNullOrEmpty(prioridad) ? (object)DBNull.Value : prioridad);
            cmd.Parameters.AddWithValue("@Detener", regla.Detener);
            cmd.Parameters.AddWithValue("@Horario", horario);
            cmd.Parameters.AddWithValue("@SoloPrimerContacto", regla.SoloPrimerContacto);
            cmd.Parameters.AddWithValue("@Usuario", usuario);
            if (regla.IdRegla > 0)
                cmd.Parameters.AddWithValue("@IdRegla", regla.IdRegla);

            var result = await cmd.ExecuteScalarAsync(token);
            var id = result is int i ? i : regla.IdRegla;

            await appEvents.LogAuditAsync(
                "Conversaciones", "SaveRegla", "CONV_REGLAS",
                id.ToString(CultureInfo.InvariantCulture),
                regla.IdRegla > 0 ? "Regla de conversaciones actualizada." : "Regla de conversaciones creada.",
                new { id, regla.Nombre, regla.Activa }, token);

            return id;
        }, "No se pudo guardar la regla de conversaciones.", ct);
    }

    public Task DeleteReglaAsync(int idRegla, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "DeleteRegla", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await using var cmd = new SqlCommand("DELETE FROM dbo.CONV_REGLAS WHERE IdRegla = @IdRegla;", cn);
            cmd.Parameters.AddWithValue("@IdRegla", idRegla);
            await cmd.ExecuteNonQueryAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones", "DeleteRegla", "CONV_REGLAS",
                idRegla.ToString(CultureInfo.InvariantCulture),
                "Regla de conversaciones eliminada.", new { idRegla }, token);

            return true;
        }, "No se pudo eliminar la regla de conversaciones.", ct);

    private static string NormalizeTipoCoincidencia(string? tipo)
    {
        var t = (tipo ?? string.Empty).Trim().ToUpperInvariant();
        return t is "IGUAL" or "EMPIEZA" ? t : "CONTIENE";
    }

    private static string NormalizeReglaCanal(string? canal)
    {
        var c = (canal ?? string.Empty).Trim().ToUpperInvariant();
        return c is "WHATSAPP" or "INSTAGRAM" or "FACEBOOK" or "MERCADOLIBRE" ? c : string.Empty;
    }

    private static string NormalizeReglaPrioridad(string? prioridad)
    {
        var p = (prioridad ?? string.Empty).Trim().ToUpperInvariant();
        return p is "BAJA" or "MEDIA" or "ALTA" or "URGENTE" ? p : string.Empty;
    }

    private static string NormalizeReglaHorario(string? horario)
    {
        var h = (horario ?? string.Empty).Trim().ToUpperInvariant();
        return h is "DENTRO" or "FUERA" ? h : "SIEMPRE";
    }

    private static string NormalizeAsistentePolitica(string? politica)
    {
        var p = (politica ?? string.Empty).Trim().ToUpperInvariant();
        return p is "SOLO_INFO" or "GENERAL" ? p : "GENERAL_AVISA";
    }

    private static async Task<(string Comportamiento, string Informacion, string Politica)> ReadAsistenteAsync(
        SqlConnection cn, CancellationToken ct)
    {
        const string sql = """
            IF OBJECT_ID(N'dbo.CONV_ASISTENTE', N'U') IS NULL
                SELECT TOP (0) N'' AS Comportamiento, N'' AS Informacion, N'GENERAL_AVISA' AS Politica
            ELSE
                SELECT ISNULL(Comportamiento, N''), ISNULL(Informacion, N''), ISNULL(Politica, N'GENERAL_AVISA')
                FROM dbo.CONV_ASISTENTE WHERE Id = 1;
            """;

        await using var cmd = new SqlCommand(sql, cn);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (await rd.ReadAsync(ct))
            return (GetString(rd, 0), GetString(rd, 1), NormalizeAsistentePolitica(GetString(rd, 2)));

        return (string.Empty, string.Empty, "GENERAL_AVISA");
    }

    private async Task SaveAsistenteAsync(SqlConnection cn, SqlTransaction tx,
        ConversacionAutomatizacionesConfigDto config, CancellationToken ct)
    {
        // Si la tabla no existe (migración no aplicada), no interrumpimos el guardado del resto.
        const string sql = """
            IF OBJECT_ID(N'dbo.CONV_ASISTENTE', N'U') IS NOT NULL
            BEGIN
                UPDATE dbo.CONV_ASISTENTE SET
                    Comportamiento = @Comportamiento, Informacion = @Informacion, Politica = @Politica,
                    FechaModificacion = GETDATE(), UsuarioModificacion = @Usuario
                WHERE Id = 1;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.CONV_ASISTENTE (Id, Comportamiento, Informacion, Politica, FechaModificacion, UsuarioModificacion)
                    VALUES (1, @Comportamiento, @Informacion, @Politica, GETDATE(), @Usuario);
            END;
            """;

        await using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.AddWithValue("@Comportamiento", (config.AsistenteComportamiento ?? string.Empty).Trim());
        cmd.Parameters.AddWithValue("@Informacion", (config.AsistenteInformacion ?? string.Empty).Trim());
        cmd.Parameters.AddWithValue("@Politica", NormalizeAsistentePolitica(config.AsistentePolitica));
        cmd.Parameters.AddWithValue("@Usuario", appUserSession.GetCurrentUserName("SYSTEM"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<ConversacionPrioridadConfigDto> GetPrioridadConfigAsync(CancellationToken ct = default)
        => GetPrioridadConfigAsync(null, ct);

    public Task<ConversacionPrioridadConfigDto> GetPrioridadConfigAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetPrioridadConfig", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetPrioridadConfig");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            const string sql = """
                SELECT
                    UPPER(LTRIM(RTRIM(CLAVE))),
                    ISNULL(VALOR, '')
                FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN ('CLASIFICA1', 'CLASIFICA2', 'CLASIFICA3')
                """;

            await using var cmd = new SqlCommand(sql, cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
                values[GetString(rd, 0)] = GetString(rd, 1);

            return new ConversacionPrioridadConfigDto
            {
                Clasifica1 = ReadValue(values, "CLASIFICA1", string.Empty),
                Clasifica2 = ReadValue(values, "CLASIFICA2", string.Empty),
                Clasifica3 = ReadValue(values, "CLASIFICA3", string.Empty)
            };
        }, "No se pudo cargar la configuración de prioridad de atención.", ct);

    public Task<bool> GetLlamarActivoAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetLlamarActivo", async token =>
        {
            var tenant = ResolveTenantConnection(null, "GetLlamarActivo");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var cfg = await ConfiguracionSql.LeerAsync(cn, null, [ConversacionLlamadas.ClaveActivo], token);
            return ConversacionLlamadas.EstaActivo(ConfiguracionSql.Valor(cfg, ConversacionLlamadas.ClaveActivo));
        }, "No se pudo leer si el botón Llamar está activo.", ct);

    public Task SaveLlamarActivoAsync(bool activo, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "SaveLlamarActivo", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            await ConfiguracionSql.GrabarAsync(cn, tx, ConversacionLlamadas.ClaveActivo, activo ? "1" : "0",
                ConversacionLlamadas.GrupoConfiguracion, "Botón Llamar en Conversaciones", token);
            await tx.CommitAsync(token);
            return true;
        }, "No se pudo guardar la configuración del botón Llamar.", ct);

    public Task SavePrioridadConfigAsync(ConversacionPrioridadConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);

        return ExecuteLoggedAsync("Conversaciones", "SavePrioridadConfig", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            var items = new[]
            {
                ("CLASIFICA1", (config.Clasifica1 ?? string.Empty).Trim()),
                ("CLASIFICA2", (config.Clasifica2 ?? string.Empty).Trim()),
                ("CLASIFICA3", (config.Clasifica3 ?? string.Empty).Trim())
            };

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await using var tx = await cn.BeginTransactionAsync(token);

            foreach (var (clave, valor) in items)
            {
                // Grupo DATOS a proposito: son las mismas claves globales que ya usa Desktop
                // (sp1_GrabaCfg), no exclusivas de Conversaciones — no las re-agrupamos.
                var sql = $"""
                    UPDATE dbo.TA_CONFIGURACION
                    SET VALOR = @Valor
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

                    IF @@ROWCOUNT = 0
                    BEGIN
                        INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO)
                        VALUES (@Clave, @Valor, 'DATOS');
                    END;
                    """;

                await using var cmd = new SqlCommand(sql, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@ClaveNormalizada", clave);
                cmd.Parameters.AddWithValue("@Clave", clave);
                cmd.Parameters.AddWithValue("@Valor", DbNullable(valor));
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SavePrioridadConfig",
                "TA_CONFIGURACION",
                "CLASIFICA1/2/3",
                "Prioridad de atención por clasificación actualizada.",
                new { config.Clasifica1, config.Clasifica2, config.Clasifica3 },
                token);

            return true;
        }, "No se pudo guardar la configuración de prioridad de atención.", ct);
    }

    public Task<IReadOnlyList<ConversacionClasificacionOptionDto>> GetClasificacionesAsync(CancellationToken ct = default)
        => GetClasificacionesAsync(null, ct);

    public Task<IReadOnlyList<ConversacionClasificacionOptionDto>> GetClasificacionesAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetClasificaciones", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetClasificaciones");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);

            // El código se devuelve SIN espacios: los códigos de TA_CLASIFICACIONES vienen
            // right-justified ("   1") y el valor guardado en CLASIFICA1/2/3 se guarda trimmeado,
            // así que el <option> debe usar el código trimmeado para que el select seleccione bien.
            const string sql = """
                SELECT DISTINCT ISNULL(LTRIM(RTRIM(Codigo)), ''), ISNULL(Descripcion, '')
                FROM dbo.TA_CLASIFICACIONES
                WHERE LTRIM(RTRIM(ISNULL(Codigo, ''))) <> ''
                ORDER BY 2, 1
                """;

            await using var cmd = new SqlCommand(sql, cn);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            var result = new List<ConversacionClasificacionOptionDto>();
            while (await rd.ReadAsync(token))
                result.Add(new ConversacionClasificacionOptionDto(GetString(rd, 0), GetString(rd, 1)));

            return (IReadOnlyList<ConversacionClasificacionOptionDto>)result;
        }, "No se pudieron cargar las clasificaciones de clientes.", ct);

    // Consulta TA_USUARIOS directo acá (en vez de reusar AutorizacionTareasService) a propósito:
    // AutorizacionTareasService depende de ICentralAdminService, que a su vez depende de
    // IConversacionesConfigService -- inyectar AutorizacionTareasService acá cierra un ciclo en el
    // contenedor de DI y tira "circular dependency detected" al arrancar la app.
    public Task<IReadOnlyList<UsuarioSistemaDto>> GetUsuariosSistemaAsync(CancellationToken ct = default)
        => GetUsuariosSistemaAsync(null, ct);

    public Task<IReadOnlyList<UsuarioSistemaDto>> GetUsuariosSistemaAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetUsuariosSistema", async token =>
        {
            var sistema = (appUserSession.CurrentUser?.SystemCode ?? string.Empty).Trim().ToUpperInvariant();
            if (sistema.Length == 0)
                return (IReadOnlyList<UsuarioSistemaDto>)Array.Empty<UsuarioSistemaDto>();

            var tenant = ResolveTenantConnection(expectedBaseId, "GetUsuariosSistema");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);

            const string tableExistsSql = "SELECT COUNT(1) FROM sys.tables WHERE object_id = OBJECT_ID(N'dbo.TA_USUARIOS');";
            await using (var checkCmd = new SqlCommand(tableExistsSql, cn))
            {
                var exists = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) > 0;
                if (!exists)
                    return (IReadOnlyList<UsuarioSistemaDto>)Array.Empty<UsuarioSistemaDto>();
            }

            const string columnExistsSql = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.TA_USUARIOS') AND LOWER(name) = 'activo';";
            bool hasActivo;
            await using (var checkCmd = new SqlCommand(columnExistsSql, cn))
            {
                hasActivo = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) > 0;
            }

            var sql = $"""
                SELECT
                    ISNULL(NOMBRE, ''),
                    ISNULL(SISTEMA, ''),
                    {(hasActivo ? "ISNULL(Activo, 1)" : "CAST(1 AS bit)")},
                    ISNULL(Administrador, 0),
                    ISNULL(EsGrupo, 0)
                FROM dbo.TA_USUARIOS
                WHERE UPPER(LTRIM(RTRIM(SISTEMA))) = @Sistema
                  AND ISNULL(EsGrupo, 0) = 0
                  {(hasActivo ? "AND ISNULL(Activo, 1) = 1" : string.Empty)}
                ORDER BY NOMBRE;
                """;

            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@Sistema", sistema);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            var result = new List<UsuarioSistemaDto>();
            while (await rd.ReadAsync(token))
            {
                result.Add(new UsuarioSistemaDto
                {
                    Nombre = GetString(rd, 0),
                    Sistema = GetString(rd, 1),
                    Activo = GetBool(rd, 2),
                    Administrador = GetBool(rd, 3),
                    EsGrupo = GetBool(rd, 4)
                });
            }

            return (IReadOnlyList<UsuarioSistemaDto>)result;
        }, "No se pudieron cargar los usuarios del sistema.", ct);

    public Task<IReadOnlyList<ConversacionWhatsAppNumeroDto>> GetWhatsAppNumerosAsync(CancellationToken ct = default)
        => GetWhatsAppNumerosAsync(null, ct);

    public Task<IReadOnlyList<ConversacionWhatsAppNumeroDto>> GetWhatsAppNumerosAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetWhatsAppNumeros", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetWhatsAppNumeros");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);

            var sistema = (appUserSession.CurrentUser?.SystemCode ?? string.Empty).Trim().ToUpperInvariant();
            var numeroColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_NUMEROS", token);

            var numeros = new List<ConversacionWhatsAppNumeroDto>();
            var sqlNumeros = $"""
                SELECT
                    IdNumero,
                    ISNULL(PhoneNumberId, ''),
                    ISNULL(Nombre, ''),
                    {(HasColumn(numeroColumns, "Activo") ? "Activo" : "CAST(1 AS bit)")},
                    {SelectStringColumn(numeroColumns, "WebSessionMode")},
                    {SelectStringColumn(numeroColumns, "WebPhoneNumber")},
                    {SelectStringColumn(numeroColumns, "WebSessionStatus")},
                    {SelectStringColumn(numeroColumns, "WebDisplayName")},
                    {SelectStringColumn(numeroColumns, "WebInstanceName")},
                    {SelectStringColumn(numeroColumns, "WebPairingToken")},
                    {SelectStringColumn(numeroColumns, "WebPairingCode")},
                    {SelectStringColumn(numeroColumns, "WebPairingQrPayload")},
                    {SelectStringColumn(numeroColumns, "WebRuntimeState")},
                    {SelectStringColumn(numeroColumns, "WebLastError")},
                    {SelectNullableIntColumn(numeroColumns, "WebWorkerProcessId")},
                    {SelectNullableDateColumn(numeroColumns, "WebPairingGeneratedAtUtc")},
                    {SelectNullableDateColumn(numeroColumns, "WebPairingExpiresAtUtc")},
                    {SelectNullableDateColumn(numeroColumns, "WebRuntimeUpdatedAtUtc")},
                    {SelectStringColumn(numeroColumns, "MetaBusinessId")},
                    {SelectStringColumn(numeroColumns, "WabaId")}
                FROM dbo.CONV_WHATSAPP_NUMEROS
                ORDER BY Nombre;
                """;
            await using (var cmd = new SqlCommand(sqlNumeros, cn))
            await using (var rd = await cmd.ExecuteReaderAsync(token))
            {
                while (await rd.ReadAsync(token))
                {
                    numeros.Add(MapWhatsAppNumero(rd));
                }
            }

            var usuariosPorNumero = new Dictionary<int, List<string>>();
            const string sqlUsuarios = """
                SELECT IdNumero, Usuario
                FROM dbo.CONV_WHATSAPP_NUMERO_USUARIOS
                WHERE UPPER(LTRIM(RTRIM(Sistema))) = @Sistema;
                """;
            await using (var cmd = new SqlCommand(sqlUsuarios, cn))
            {
                cmd.Parameters.AddWithValue("@Sistema", sistema);
                await using var rd = await cmd.ExecuteReaderAsync(token);
                while (await rd.ReadAsync(token))
                {
                    var idNumero = rd.GetInt32(0);
                    var usuario = GetString(rd, 1);
                    if (!usuariosPorNumero.TryGetValue(idNumero, out var lista))
                    {
                        lista = [];
                        usuariosPorNumero[idNumero] = lista;
                    }
                    lista.Add(usuario);
                }
            }

            foreach (var numero in numeros)
                numero.Usuarios = usuariosPorNumero.TryGetValue(numero.IdNumero, out var lista) ? lista : [];

            return (IReadOnlyList<ConversacionWhatsAppNumeroDto>)numeros;
        }, "No se pudieron cargar los números de WhatsApp.", ct);

    public async Task<ConversacionWhatsAppNumeroDto?> GetWhatsAppNumeroAsync(int idNumero, CancellationToken ct = default)
    {
        if (idNumero <= 0)
            return null;

        var numeros = await GetWhatsAppNumerosAsync(ct);
        return numeros.FirstOrDefault(x => x.IdNumero == idNumero);
    }

    public async Task<ConversacionWhatsAppNumeroDto?> GetWhatsAppNumeroAsync(int idNumero, int? expectedBaseId, CancellationToken ct = default)
    {
        var numeros = await GetWhatsAppNumerosAsync(expectedBaseId, ct);
        return numeros.FirstOrDefault(x => x.IdNumero == idNumero);
    }

    public async Task<ConversacionWhatsAppNumeroDto?> GetWhatsAppNumeroByInstanceNameAsync(string instanceName, CancellationToken ct = default)
    {
        var normalized = (instanceName ?? string.Empty).Trim();
        if (normalized.Length == 0)
            return null;

        var numeros = await GetWhatsAppNumerosAsync(ct);
        return numeros.FirstOrDefault(x => string.Equals(x.WebInstanceName, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public Task SaveWhatsAppNumeroAsync(ConversacionWhatsAppNumeroDto numero, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(numero);

        return ExecuteLoggedAsync("Conversaciones", "SaveWhatsAppNumero", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            var phoneNumberId = (numero.PhoneNumberId ?? string.Empty).Trim();
            var nombre = (numero.Nombre ?? string.Empty).Trim();
            if (phoneNumberId.Length == 0)
                throw new InvalidOperationException("El Phone Number ID es obligatorio.");
            if (nombre.Length == 0)
                throw new InvalidOperationException("El nombre del número es obligatorio.");

            var sistema = (appUserSession.CurrentUser?.SystemCode ?? string.Empty).Trim().ToUpperInvariant();
            if (sistema.Length == 0)
                throw new InvalidOperationException("No se pudo determinar el sistema del usuario actual.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var numeroColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_NUMEROS", token);
            var hasWebColumns = HasAnyWhatsAppWebColumns(numeroColumns);
            var saveWebFields = hasWebColumns && IsWhatsAppWebManagedNumero(numero);
            var webColumnsForSave = saveWebFields ? numeroColumns : [];
            await using var tx = await cn.BeginTransactionAsync(token);

            int idNumero;
            var adoptExistingByPhoneNumberId = false;
            if (numero.IdNumero > 0)
            {
                var sqlUpdate = $"""
                    UPDATE dbo.CONV_WHATSAPP_NUMEROS
                    SET
                        PhoneNumberId = @PhoneNumberId,
                        Nombre = @Nombre,
                        Activo = @Activo{BuildWhatsAppNumeroWebUpdateAssignments(webColumnsForSave)},
                        FechaHora_Modificacion = GETDATE()
                    WHERE IdNumero = @IdNumero;
                    """;
                await using var cmd = new SqlCommand(sqlUpdate, cn, (SqlTransaction)tx);
                FillWhatsAppNumeroParameters(cmd, numero, phoneNumberId, nombre, includeWebFields: saveWebFields);
                cmd.Parameters.AddWithValue("@IdNumero", numero.IdNumero);
                await cmd.ExecuteNonQueryAsync(token);
                idNumero = numero.IdNumero;
            }
            else
            {
                const string sqlExisting = """
                    SELECT TOP (1) IdNumero
                    FROM dbo.CONV_WHATSAPP_NUMEROS WITH (UPDLOCK, HOLDLOCK)
                    WHERE PhoneNumberId = @PhoneNumberId;
                    """;
                await using (var cmd = new SqlCommand(sqlExisting, cn, (SqlTransaction)tx))
                {
                    cmd.Parameters.AddWithValue("@PhoneNumberId", phoneNumberId);
                    var existing = await cmd.ExecuteScalarAsync(token);
                    idNumero = existing is null or DBNull
                        ? 0
                        : Convert.ToInt32(existing, CultureInfo.InvariantCulture);
                }

                if (idNumero > 0)
                {
                    adoptExistingByPhoneNumberId = true;
                    const string sqlUpdateExisting = """
                        UPDATE dbo.CONV_WHATSAPP_NUMEROS
                        SET
                            Nombre = @Nombre,
                            Activo = @Activo,
                            FechaHora_Modificacion = GETDATE()
                        WHERE IdNumero = @IdNumero;
                        """;
                    await using var cmd = new SqlCommand(sqlUpdateExisting, cn, (SqlTransaction)tx);
                    FillWhatsAppNumeroParameters(cmd, numero, phoneNumberId, nombre, includeWebFields: false);
                    cmd.Parameters.AddWithValue("@IdNumero", idNumero);
                    await cmd.ExecuteNonQueryAsync(token);
                }
                else
                {
                    var sqlInsert = $"""
                        INSERT INTO dbo.CONV_WHATSAPP_NUMEROS
                        (
                            PhoneNumberId,
                            Nombre,
                            Activo{BuildWhatsAppNumeroWebInsertColumns(webColumnsForSave)}
                        )
                        OUTPUT INSERTED.IdNumero
                        VALUES
                        (
                            @PhoneNumberId,
                            @Nombre,
                            @Activo{BuildWhatsAppNumeroWebInsertValues(webColumnsForSave)}
                        );
                        """;
                    await using var cmd = new SqlCommand(sqlInsert, cn, (SqlTransaction)tx);
                    FillWhatsAppNumeroParameters(cmd, numero, phoneNumberId, nombre, includeWebFields: saveWebFields);
                    idNumero = (int)(await cmd.ExecuteScalarAsync(token))!;
                }
            }

            var usuarios = (numero.Usuarios ?? [])
                .Select(u => (u ?? string.Empty).Trim())
                .Where(u => u.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var updateUsuarios = !adoptExistingByPhoneNumberId || usuarios.Count > 0;
            if (updateUsuarios)
            {
                const string sqlDeleteUsuarios = """
                    DELETE FROM dbo.CONV_WHATSAPP_NUMERO_USUARIOS
                    WHERE IdNumero = @IdNumero AND UPPER(LTRIM(RTRIM(Sistema))) = @Sistema;
                    """;
                await using (var cmd = new SqlCommand(sqlDeleteUsuarios, cn, (SqlTransaction)tx))
                {
                    cmd.Parameters.AddWithValue("@IdNumero", idNumero);
                    cmd.Parameters.AddWithValue("@Sistema", sistema);
                    await cmd.ExecuteNonQueryAsync(token);
                }

                foreach (var usuario in usuarios)
                {
                    const string sqlInsertUsuario = """
                        INSERT INTO dbo.CONV_WHATSAPP_NUMERO_USUARIOS (IdNumero, Usuario, Sistema)
                        VALUES (@IdNumero, @Usuario, @Sistema);
                        """;
                    await using var cmd = new SqlCommand(sqlInsertUsuario, cn, (SqlTransaction)tx);
                    cmd.Parameters.AddWithValue("@IdNumero", idNumero);
                    cmd.Parameters.AddWithValue("@Usuario", usuario);
                    cmd.Parameters.AddWithValue("@Sistema", sistema);
                    await cmd.ExecuteNonQueryAsync(token);
                }
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveWhatsAppNumero",
                "CONV_WHATSAPP_NUMEROS",
                phoneNumberId,
                $"Número de WhatsApp '{nombre}' guardado.",
                new { idNumero, phoneNumberId, nombre, numero.Activo, Usuarios = usuarios, Adoptado = adoptExistingByPhoneNumberId },
                token);

            return true;
        }, "No se pudo guardar el número de WhatsApp.", ct);
    }

    public Task SaveWhatsAppNumeroUsuariosAsync(int idNumero, IReadOnlyList<string> usuarios, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(usuarios);

        return ExecuteLoggedAsync("Conversaciones", "SaveWhatsAppNumeroUsuarios", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            if (idNumero <= 0)
                throw new InvalidOperationException("Elegí el número de WhatsApp.");

            var sistema = (appUserSession.CurrentUser?.SystemCode ?? string.Empty).Trim().ToUpperInvariant();
            if (sistema.Length == 0)
                throw new InvalidOperationException("No se pudo determinar el sistema del usuario actual.");

            var lista = usuarios
                .Select(u => (u ?? string.Empty).Trim())
                .Where(u => u.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await using var tx = await cn.BeginTransactionAsync(token);

            await using (var cmd = new SqlCommand("""
                DELETE FROM dbo.CONV_WHATSAPP_NUMERO_USUARIOS
                WHERE IdNumero = @IdNumero AND UPPER(LTRIM(RTRIM(Sistema))) = @Sistema;
                """, cn, (SqlTransaction)tx))
            {
                cmd.Parameters.AddWithValue("@IdNumero", idNumero);
                cmd.Parameters.AddWithValue("@Sistema", sistema);
                await cmd.ExecuteNonQueryAsync(token);
            }

            foreach (var usuario in lista)
            {
                await using var cmd = new SqlCommand("""
                    INSERT INTO dbo.CONV_WHATSAPP_NUMERO_USUARIOS (IdNumero, Usuario, Sistema)
                    VALUES (@IdNumero, @Usuario, @Sistema);
                    """, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@IdNumero", idNumero);
                cmd.Parameters.AddWithValue("@Usuario", usuario);
                cmd.Parameters.AddWithValue("@Sistema", sistema);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);
            await appEvents.LogAuditAsync("Conversaciones", "SaveWhatsAppNumeroUsuarios", "CONV_WHATSAPP_NUMERO_USUARIOS",
                idNumero.ToString(CultureInfo.InvariantCulture), "Usuarios del número de WhatsApp actualizados.",
                new { IdNumero = idNumero, Usuarios = lista }, token);
            return true;
        }, "No se pudieron guardar los usuarios del número.", ct);
    }

    public async Task<ConversacionWhatsAppNumeroDto> UpsertEmbeddedSignupWhatsAppNumeroForBaseAsync(
        int idBase,
        ConversacionWhatsAppNumeroDto numero,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(numero);
        if (idBase <= 0)
            throw new ArgumentOutOfRangeException(nameof(idBase));

        var phoneNumberId = (numero.PhoneNumberId ?? string.Empty).Trim();
        var nombre = (numero.Nombre ?? string.Empty).Trim();
        if (phoneNumberId.Length == 0)
            throw new InvalidOperationException("El Phone Number ID es obligatorio.");
        if (nombre.Length == 0)
            throw new InvalidOperationException("El nombre del número es obligatorio.");

        var baseInfo = await centralBasesService.GetByIdAsync(idBase, ct)
            ?? throw new InvalidOperationException("La base del onboarding no existe.");
        var connectionString = new SqlConnectionStringBuilder
        {
            DataSource = baseInfo.DbServer,
            InitialCatalog = baseInfo.DbName,
            UserID = baseInfo.DbUser,
            Password = baseInfo.DbPassword,
            TrustServerCertificate = true
        }.ConnectionString;

        await using var cn = new SqlConnection(connectionString);
        await cn.OpenAsync(ct);

        // Columnas opcionales (Portfolio/WABA) -- self-tolerant: si la base todavía no corrió la
        // actualización que las agrega, simplemente no se completan (el alta operativa nunca debe
        // fallar por esto). Se consulta ANTES de abrir la transacción: GetTableColumnsAsync no recibe
        // la transacción y fallaría si corriera dentro de ella.
        var numeroColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_NUMEROS", ct);
        var hasMetaBusinessId = HasColumn(numeroColumns, "MetaBusinessId");
        var hasWabaId = HasColumn(numeroColumns, "WabaId");
        var metaBusinessId = (numero.MetaBusinessId ?? string.Empty).Trim();
        var wabaId = (numero.WabaId ?? string.Empty).Trim();

        await using var tx = await cn.BeginTransactionAsync(ct);

        const string findSql = """
            SELECT TOP (1) IdNumero
            FROM dbo.CONV_WHATSAPP_NUMEROS WITH (UPDLOCK, HOLDLOCK)
            WHERE PhoneNumberId = @PhoneNumberId;
            """;
        int idNumero;
        await using (var find = new SqlCommand(findSql, cn, (SqlTransaction)tx))
        {
            find.Parameters.AddWithValue("@PhoneNumberId", phoneNumberId);
            var existing = await find.ExecuteScalarAsync(ct);
            idNumero = existing is null or DBNull ? 0 : Convert.ToInt32(existing, CultureInfo.InvariantCulture);
        }

        if (idNumero > 0)
        {
            if (numero.IdNumero > 0 && numero.IdNumero != idNumero)
                throw new InvalidOperationException("El identificador del número cambió durante la reconexión. No se modificaron sus vínculos.");
            if (numero.IdNumero > 0)
            {
                if (!hasWabaId)
                    throw new InvalidOperationException("La reconexión requiere la identidad WABA del número existente.");
                var identitySql = "SELECT WabaId FROM dbo.CONV_WHATSAPP_NUMEROS WITH (UPDLOCK, HOLDLOCK) WHERE IdNumero=@IdNumero"
                    + (hasMetaBusinessId ? " AND (@ExpectedBusinessId=N'' OR LTRIM(RTRIM(ISNULL(MetaBusinessId,N'')))=N'' OR LTRIM(RTRIM(MetaBusinessId))=@ExpectedBusinessId)" : "");
                await using var identity = new SqlCommand(identitySql, cn, (SqlTransaction)tx);
                identity.Parameters.AddWithValue("@IdNumero", idNumero);
                if (hasMetaBusinessId) identity.Parameters.AddWithValue("@ExpectedBusinessId", metaBusinessId);
                if (!string.Equals(Convert.ToString(await identity.ExecuteScalarAsync(ct))?.Trim(), wabaId, StringComparison.Ordinal))
                    throw new InvalidOperationException("La cuenta WABA no coincide con el WhatsApp original. No se modificaron sus vínculos.");
            }
            var updateSql = $"""
                UPDATE dbo.CONV_WHATSAPP_NUMEROS
                SET Nombre = CASE WHEN @Reconnect = 1 THEN Nombre ELSE @Nombre END,
                    Activo = CASE WHEN @Reconnect = 1 THEN Activo ELSE @Activo END,
                    {(hasMetaBusinessId ? "MetaBusinessId = CASE WHEN @Reconnect = 1 AND LTRIM(RTRIM(ISNULL(MetaBusinessId,N''))) <> N'' THEN MetaBusinessId ELSE @MetaBusinessId END," : "")}
                    {(hasWabaId ? "WabaId = @WabaId," : "")}
                    FechaHora_Modificacion = GETDATE()
                WHERE IdNumero = @IdNumero;
                """;
            await using var update = new SqlCommand(updateSql, cn, (SqlTransaction)tx);
            update.Parameters.AddWithValue("@Reconnect", numero.IdNumero > 0);
            update.Parameters.AddWithValue("@Nombre", nombre);
            update.Parameters.AddWithValue("@Activo", numero.Activo);
            update.Parameters.AddWithValue("@IdNumero", idNumero);
            if (hasMetaBusinessId) update.Parameters.AddWithValue("@MetaBusinessId", DbNullable(metaBusinessId));
            if (hasWabaId) update.Parameters.AddWithValue("@WabaId", DbNullable(wabaId));
            await update.ExecuteNonQueryAsync(ct);
        }
        else
        {
            if (numero.IdNumero > 0)
                throw new InvalidOperationException("No se encontró el mismo WhatsApp para reconectar. No se creará otro número ni se moverán conversaciones.");
            var insertColumns = "PhoneNumberId, Nombre, Activo" + (hasMetaBusinessId ? ", MetaBusinessId" : "") + (hasWabaId ? ", WabaId" : "");
            var insertValues = "@PhoneNumberId, @Nombre, @Activo" + (hasMetaBusinessId ? ", @MetaBusinessId" : "") + (hasWabaId ? ", @WabaId" : "");
            var insertSql = $"""
                INSERT INTO dbo.CONV_WHATSAPP_NUMEROS ({insertColumns})
                OUTPUT INSERTED.IdNumero
                VALUES ({insertValues});
                """;
            await using var insert = new SqlCommand(insertSql, cn, (SqlTransaction)tx);
            insert.Parameters.AddWithValue("@PhoneNumberId", phoneNumberId);
            insert.Parameters.AddWithValue("@Nombre", nombre);
            insert.Parameters.AddWithValue("@Activo", numero.Activo);
            if (hasMetaBusinessId) insert.Parameters.AddWithValue("@MetaBusinessId", DbNullable(metaBusinessId));
            if (hasWabaId) insert.Parameters.AddWithValue("@WabaId", DbNullable(wabaId));
            idNumero = (int)(await insert.ExecuteScalarAsync(ct))!;
        }

        await tx.CommitAsync(ct);
        return new ConversacionWhatsAppNumeroDto
        {
            IdNumero = idNumero,
            PhoneNumberId = phoneNumberId,
            Nombre = nombre,
            Activo = numero.Activo,
            MetaBusinessId = metaBusinessId,
            WabaId = wabaId,
            Usuarios = []
        };
    }

    public Task<IReadOnlyDictionary<string, string>> GetPortfolioNamesAsync(IReadOnlyCollection<string> metaBusinessIds, CancellationToken ct = default)
        => GetPortfolioNamesAsync(metaBusinessIds, null, ct);

    public Task<IReadOnlyDictionary<string, string>> GetPortfolioNamesAsync(IReadOnlyCollection<string> metaBusinessIds, int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetPortfolioNames", async token =>
        {
            var ids = (metaBusinessIds ?? []).Select(id => (id ?? string.Empty).Trim()).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
            var empty = (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal);
            if (ids.Length == 0)
                return empty;

            var tenant = ResolveTenantConnection(expectedBaseId, "GetPortfolioNames");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var portfolioColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_BUSINESS_PORTFOLIOS", token);
            if (!CanReadPortfolioCache(portfolioColumns))
                return empty; // Tabla ausente o parcialmente migrada -- no es un error, sólo "sin caché todavía".

            var inClause = string.Join(",", ids.Select((_, index) => $"@Id{index}"));
            var sql = $"""
                SELECT MetaBusinessId, PortfolioName
                FROM dbo.CONV_WHATSAPP_BUSINESS_PORTFOLIOS
                WHERE MetaBusinessId IN ({inClause});
                """;
            await using var cmd = new SqlCommand(sql, cn);
            for (var index = 0; index < ids.Length; index++)
                cmd.Parameters.AddWithValue($"@Id{index}", ids[index]);

            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
                result[GetString(rd, 0)] = GetString(rd, 1);

            return (IReadOnlyDictionary<string, string>)result;
        }, "No se pudieron cargar los nombres de portfolio de WhatsApp.", ct);

    public async Task SetPortfolioNameAsync(int idBase, string metaBusinessId, string portfolioName, CancellationToken ct = default)
    {
        var businessId = (metaBusinessId ?? string.Empty).Trim();
        var name = (portfolioName ?? string.Empty).Trim();
        if (idBase <= 0 || businessId.Length == 0 || name.Length == 0)
            return;

        try
        {
            var baseInfo = await centralBasesService.GetByIdAsync(idBase, ct);
            if (baseInfo is null)
                return;

            var connectionString = new SqlConnectionStringBuilder
            {
                DataSource = baseInfo.DbServer,
                InitialCatalog = baseInfo.DbName,
                UserID = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            }.ConnectionString;

            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(ct);
            var portfolioColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_BUSINESS_PORTFOLIOS", ct);
            if (!CanWritePortfolioCache(portfolioColumns))
                return; // Tabla ausente o parcialmente migrada -- nunca falla el onboarding por esto.

            const string sql = """
                MERGE dbo.CONV_WHATSAPP_BUSINESS_PORTFOLIOS WITH (HOLDLOCK) AS target
                USING (SELECT @MetaBusinessId AS MetaBusinessId) AS source
                ON target.MetaBusinessId = source.MetaBusinessId
                WHEN MATCHED THEN UPDATE SET PortfolioName = @PortfolioName, ModifiedAtUtc = @NowUtc, LastResolutionAttemptUtc = @NowUtc
                WHEN NOT MATCHED THEN INSERT (MetaBusinessId, PortfolioName, ModifiedAtUtc, LastResolutionAttemptUtc) VALUES (@MetaBusinessId, @PortfolioName, @NowUtc, @NowUtc);
                """;
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@MetaBusinessId", businessId);
            cmd.Parameters.AddWithValue("@PortfolioName", name);
            cmd.Parameters.AddWithValue("@NowUtc", DateTime.UtcNow);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort: nunca debe poder tirar abajo el alta operativa de un número por esto.
        }
    }

    public async Task<bool> TryReserveResolutionAttemptAsync(int idBase, string metaBusinessId, TimeSpan throttleWindow, CancellationToken ct = default)
    {
        var businessId = (metaBusinessId ?? string.Empty).Trim();
        if (idBase <= 0 || businessId.Length == 0)
            return false;

        try
        {
            var baseInfo = await centralBasesService.GetByIdAsync(idBase, ct);
            if (baseInfo is null)
                return false;

            var connectionString = new SqlConnectionStringBuilder
            {
                DataSource = baseInfo.DbServer,
                InitialCatalog = baseInfo.DbName,
                UserID = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            }.ConnectionString;

            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(ct);
            var portfolioColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_BUSINESS_PORTFOLIOS", ct);
            if (!CanWritePortfolioCache(portfolioColumns))
                return false; // Tabla ausente o parcialmente migrada -- nada que reservar todavía.

            var now = DateTime.UtcNow;
            var threshold = now - throttleWindow;

            const string sql = """
                MERGE dbo.CONV_WHATSAPP_BUSINESS_PORTFOLIOS WITH (HOLDLOCK) AS target
                USING (SELECT @MetaBusinessId AS MetaBusinessId) AS source
                ON target.MetaBusinessId = source.MetaBusinessId
                WHEN NOT MATCHED THEN
                    INSERT (MetaBusinessId, PortfolioName, ModifiedAtUtc, LastResolutionAttemptUtc)
                    VALUES (@MetaBusinessId, N'', @NowUtc, @NowUtc)
                WHEN MATCHED AND target.PortfolioName = N''
                    AND (target.LastResolutionAttemptUtc IS NULL OR target.LastResolutionAttemptUtc < @Threshold) THEN
                    UPDATE SET LastResolutionAttemptUtc = @NowUtc
                OUTPUT $action;
                """;
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@MetaBusinessId", businessId);
            cmd.Parameters.AddWithValue("@NowUtc", now);
            cmd.Parameters.AddWithValue("@Threshold", threshold);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var claimed = await rd.ReadAsync(ct); // Alguna fila de $action -> INSERT o UPDATE disparó -> reservado.
            return claimed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // Ante la duda, no llamar a Meta -- el próximo refresh puede reintentar la reserva.
        }
    }

    public Task BackfillNumeroMetaIdentityAsync(int idNumero, string metaBusinessId, string wabaId, int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync<bool>("Conversaciones", "BackfillNumeroMetaIdentity", async token =>
        {
            // WabaId es la única precondición real -- "ownership central incompleto" (WabaId conocido,
            // MetaBusinessId todavía vacío) es un estado válido y esperado (RESOLVABLE, no un error): el
            // número debe poder backfillear SU WabaId ya mismo sin esperar a que Meta resuelva el
            // Business. MetaBusinessId, cuando viene vacío, simplemente no se toca (nunca se escribe
            // vacío, nunca se pisa un valor ya presente con otro).
            var businessId = (metaBusinessId ?? string.Empty).Trim();
            var normalizedWabaId = (wabaId ?? string.Empty).Trim();
            if (idNumero <= 0 || normalizedWabaId.Length == 0)
                return false;

            var tenant = ResolveTenantConnection(expectedBaseId, "BackfillNumeroMetaIdentity");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var numeroColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_NUMEROS", token);
            if (!CanWriteNumeroMetaIdentity(numeroColumns))
                return false; // Base sin la actualización todavía -- nada para backfillear acá.

            // Cada columna se completa de forma independiente y sólo si está vacía -- nunca sobrescribe
            // un valor ya presente (ni con el nuevo ni, si @MetaBusinessId viniera vacío, con vacío).
            const string sql = """
                UPDATE dbo.CONV_WHATSAPP_NUMEROS
                SET WabaId = CASE WHEN (WabaId IS NULL OR WabaId = N'') THEN @WabaId ELSE WabaId END,
                    MetaBusinessId = CASE WHEN (MetaBusinessId IS NULL OR MetaBusinessId = N'') AND @MetaBusinessId <> N''
                                          THEN @MetaBusinessId ELSE MetaBusinessId END
                WHERE IdNumero = @IdNumero;
                """;
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@MetaBusinessId", businessId);
            cmd.Parameters.AddWithValue("@WabaId", normalizedWabaId);
            cmd.Parameters.AddWithValue("@IdNumero", idNumero);
            await cmd.ExecuteNonQueryAsync(token);
            return true;
        }, "No se pudo completar el Portfolio del número de WhatsApp.", ct);

    public Task<IReadOnlyDictionary<string, string>> GetWabaBusinessMapAsync(IReadOnlyCollection<string> wabaIds, CancellationToken ct = default)
        => GetWabaBusinessMapAsync(wabaIds, null, ct);

    public Task<IReadOnlyDictionary<string, string>> GetWabaBusinessMapAsync(IReadOnlyCollection<string> wabaIds, int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetWabaBusinessMap", async token =>
        {
            var ids = (wabaIds ?? []).Select(id => (id ?? string.Empty).Trim()).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
            var empty = (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(StringComparer.Ordinal);
            if (ids.Length == 0)
                return empty;

            var tenant = ResolveTenantConnection(expectedBaseId, "GetWabaBusinessMap");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);
            var columns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_WABA_BUSINESS_MAP", token);
            if (!CanReadWabaBusinessMap(columns))
                return empty; // Tabla ausente o parcialmente migrada -- no es un error.

            var inClause = string.Join(",", ids.Select((_, index) => $"@Id{index}"));
            var sql = $"""
                SELECT WabaId, MetaBusinessId
                FROM dbo.CONV_WHATSAPP_WABA_BUSINESS_MAP
                WHERE WabaId IN ({inClause});
                """;
            await using var cmd = new SqlCommand(sql, cn);
            for (var index = 0; index < ids.Length; index++)
                cmd.Parameters.AddWithValue($"@Id{index}", ids[index]);

            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            while (await rd.ReadAsync(token))
                result[GetString(rd, 0)] = GetString(rd, 1);

            return (IReadOnlyDictionary<string, string>)result;
        }, "No se pudo cargar el mapeo WABA -> Business de WhatsApp.", ct);

    public async Task<bool> TryReserveWabaResolutionAttemptAsync(int idBase, string wabaId, TimeSpan throttleWindow, CancellationToken ct = default)
    {
        var normalizedWabaId = (wabaId ?? string.Empty).Trim();
        if (idBase <= 0 || normalizedWabaId.Length == 0)
            return false;

        try
        {
            var baseInfo = await centralBasesService.GetByIdAsync(idBase, ct);
            if (baseInfo is null)
                return false;

            var connectionString = new SqlConnectionStringBuilder
            {
                DataSource = baseInfo.DbServer,
                InitialCatalog = baseInfo.DbName,
                UserID = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            }.ConnectionString;

            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(ct);
            var columns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_WABA_BUSINESS_MAP", ct);
            if (!CanWriteWabaBusinessMap(columns))
                return false; // Tabla ausente o parcialmente migrada -- nada que reservar todavía.

            var now = DateTime.UtcNow;
            var threshold = now - throttleWindow;

            const string sql = """
                MERGE dbo.CONV_WHATSAPP_WABA_BUSINESS_MAP WITH (HOLDLOCK) AS target
                USING (SELECT @WabaId AS WabaId) AS source
                ON target.WabaId = source.WabaId
                WHEN NOT MATCHED THEN
                    INSERT (WabaId, MetaBusinessId, ModifiedAtUtc, LastResolutionAttemptUtc)
                    VALUES (@WabaId, N'', @NowUtc, @NowUtc)
                WHEN MATCHED AND target.MetaBusinessId = N''
                    AND (target.LastResolutionAttemptUtc IS NULL OR target.LastResolutionAttemptUtc < @Threshold) THEN
                    UPDATE SET LastResolutionAttemptUtc = @NowUtc
                OUTPUT $action;
                """;
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@WabaId", normalizedWabaId);
            cmd.Parameters.AddWithValue("@NowUtc", now);
            cmd.Parameters.AddWithValue("@Threshold", threshold);
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            return await rd.ReadAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    public async Task SetWabaOwningBusinessIdAsync(int idBase, string wabaId, string metaBusinessId, CancellationToken ct = default)
    {
        var normalizedWabaId = (wabaId ?? string.Empty).Trim();
        var businessId = (metaBusinessId ?? string.Empty).Trim();
        if (idBase <= 0 || normalizedWabaId.Length == 0 || businessId.Length == 0)
            return;

        try
        {
            var baseInfo = await centralBasesService.GetByIdAsync(idBase, ct);
            if (baseInfo is null)
                return;

            var connectionString = new SqlConnectionStringBuilder
            {
                DataSource = baseInfo.DbServer,
                InitialCatalog = baseInfo.DbName,
                UserID = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            }.ConnectionString;

            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(ct);
            var columns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_WABA_BUSINESS_MAP", ct);
            if (!CanWriteWabaBusinessMap(columns))
                return;

            const string sql = """
                MERGE dbo.CONV_WHATSAPP_WABA_BUSINESS_MAP WITH (HOLDLOCK) AS target
                USING (SELECT @WabaId AS WabaId) AS source
                ON target.WabaId = source.WabaId
                WHEN MATCHED THEN UPDATE SET MetaBusinessId = @MetaBusinessId, ModifiedAtUtc = @NowUtc, LastResolutionAttemptUtc = @NowUtc
                WHEN NOT MATCHED THEN INSERT (WabaId, MetaBusinessId, ModifiedAtUtc, LastResolutionAttemptUtc) VALUES (@WabaId, @MetaBusinessId, @NowUtc, @NowUtc);
                """;
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@WabaId", normalizedWabaId);
            cmd.Parameters.AddWithValue("@MetaBusinessId", businessId);
            cmd.Parameters.AddWithValue("@NowUtc", DateTime.UtcNow);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort.
        }
    }

    public Task SaveWhatsAppNumeroWebSessionAsync(ConversacionWhatsAppNumeroDto numero, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(numero);
        if (numero.IdNumero <= 0)
            throw new InvalidOperationException("El número de WhatsApp debe existir antes de guardar su sesión Web.");

        return ExecuteLoggedAsync("Conversaciones", "SaveWhatsAppNumeroWebSession", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var numeroColumns = await GetTableColumnsAsync(cn, "dbo.CONV_WHATSAPP_NUMEROS", token);
            if (!HasAnyWhatsAppWebColumns(numeroColumns))
            {
                throw new InvalidOperationException(
                    "La base activa todavía no tiene las columnas de sesión Web por número. Corré la actualización 2026-08-18-010 antes de generar QR o vincular teléfonos.");
            }

            var sql = $"""
                UPDATE dbo.CONV_WHATSAPP_NUMEROS
                SET
                    FechaHora_Modificacion = GETDATE(){BuildWhatsAppNumeroWebUpdateAssignments(numeroColumns)}
                WHERE IdNumero = @IdNumero;
                """;

            await using var cmd = new SqlCommand(sql, cn);
            FillWhatsAppNumeroParameters(cmd, numero, numero.PhoneNumberId, numero.Nombre, includeMetaFields: false, includeWebFields: true);
            cmd.Parameters.AddWithValue("@IdNumero", numero.IdNumero);
            await cmd.ExecuteNonQueryAsync(token);
            return true;
        }, "No se pudo guardar la sesión Web del número de WhatsApp.", ct);
    }

    public Task<IReadOnlyList<string>> GetConversacionAdministradoresAsync(CancellationToken ct = default)
        => GetConversacionAdministradoresAsync(null, ct);

    public Task<IReadOnlyList<string>> GetConversacionAdministradoresAsync(int? expectedBaseId, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetConversacionAdministradores", async token =>
        {
            var tenant = ResolveTenantConnection(expectedBaseId, "GetConversacionAdministradores");
            await using var cn = new SqlConnection(tenant.ConnectionString);
            await cn.OpenAsync(token);

            var sistema = (appUserSession.CurrentUser?.SystemCode ?? string.Empty).Trim().ToUpperInvariant();

            const string sql = """
                SELECT Usuario
                FROM dbo.CONV_ADMINISTRADORES
                WHERE UPPER(LTRIM(RTRIM(Sistema))) = @Sistema;
                """;
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@Sistema", sistema);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            var result = new List<string>();
            while (await rd.ReadAsync(token))
                result.Add(GetString(rd, 0));

            return (IReadOnlyList<string>)result;
        }, "No se pudieron cargar los administradores de conversaciones.", ct);

    public Task SaveConversacionAdministradoresAsync(IReadOnlyList<string> usuarios, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(usuarios);

        return ExecuteLoggedAsync("Conversaciones", "SaveConversacionAdministradores", async token =>
        {
            await conversacionesAuthorizationService.EnsureCanManageAsync(token);
            var sistema = (appUserSession.CurrentUser?.SystemCode ?? string.Empty).Trim().ToUpperInvariant();
            if (sistema.Length == 0)
                throw new InvalidOperationException("No se pudo determinar el sistema del usuario actual.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await using var tx = await cn.BeginTransactionAsync(token);

            // Solo se reemplazan los marcados a mano: quienes lo tienen por su perfil (IdPerfil con
            // valor, script 2026-11-18-001) se manejan desde Seguridad > Perfiles.
            const string sqlDelete = """
                IF COL_LENGTH(N'dbo.CONV_ADMINISTRADORES', N'IdPerfil') IS NULL
                    DELETE FROM dbo.CONV_ADMINISTRADORES
                    WHERE UPPER(LTRIM(RTRIM(Sistema))) = @Sistema;
                ELSE
                    EXEC sys.sp_executesql N'DELETE FROM dbo.CONV_ADMINISTRADORES
                        WHERE UPPER(LTRIM(RTRIM(Sistema))) = @Sistema AND IdPerfil IS NULL;',
                        N'@Sistema nvarchar(50)', @Sistema = @Sistema;
                """;
            await using (var cmd = new SqlCommand(sqlDelete, cn, (SqlTransaction)tx))
            {
                cmd.Parameters.AddWithValue("@Sistema", sistema);
                await cmd.ExecuteNonQueryAsync(token);
            }

            foreach (var usuario in usuarios.Select(u => (u ?? string.Empty).Trim()).Where(u => u.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                const string sqlInsert = """
                    INSERT INTO dbo.CONV_ADMINISTRADORES (Usuario, Sistema)
                    SELECT @Usuario, @Sistema
                    WHERE NOT EXISTS (
                        SELECT 1 FROM dbo.CONV_ADMINISTRADORES
                        WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Usuario)
                          AND UPPER(LTRIM(RTRIM(Sistema))) = UPPER(@Sistema));
                    """;
                await using var cmd = new SqlCommand(sqlInsert, cn, (SqlTransaction)tx);
                cmd.Parameters.AddWithValue("@Usuario", usuario);
                cmd.Parameters.AddWithValue("@Sistema", sistema);
                await cmd.ExecuteNonQueryAsync(token);
            }

            await tx.CommitAsync(token);

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "SaveConversacionAdministradores",
                "CONV_ADMINISTRADORES",
                sistema,
                "Lista de administradores de conversaciones actualizada.",
                new { Usuarios = usuarios },
                token);

            return true;
        }, "No se pudieron guardar los administradores de conversaciones.", ct);
    }

    public Task<ConversacionesInboxPreferenceDto> GetInboxPreferenceAsync(string userName, string? sistema, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "GetInboxPreference", async token =>
        {
            var key = BuildInboxPreferenceKey(userName, sistema);
            if (string.IsNullOrWhiteSpace(key))
                return new ConversacionesInboxPreferenceDto();

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);

            var sql = $"""
                SELECT TOP (1)
                    ISNULL(VALOR, N''),
                    ISNULL({detailColumn}, N'')
                FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
                """;

            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@Clave", key);
            await using var rd = await cmd.ExecuteReaderAsync(token);
            if (!await rd.ReadAsync(token))
                return new ConversacionesInboxPreferenceDto();

            var json = ResolveStoredValue(GetString(rd, 0), GetString(rd, 1));
            if (string.IsNullOrWhiteSpace(json))
                return new ConversacionesInboxPreferenceDto();

            try
            {
                return NormalizeInboxPreference(JsonSerializer.Deserialize<ConversacionesInboxPreferenceDto>(json));
            }
            catch
            {
                return new ConversacionesInboxPreferenceDto();
            }
        }, "No se pudo cargar la preferencia de bandeja de conversaciones.", ct);

    public Task SaveInboxPreferenceAsync(string userName, string? sistema, ConversacionesInboxPreferenceDto preference, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "SaveInboxPreference", async token =>
        {
            var key = BuildInboxPreferenceKey(userName, sistema);
            if (string.IsNullOrWhiteSpace(key))
                return true;

            var normalized = NormalizeInboxPreference(preference);
            var json = JsonSerializer.Serialize(normalized);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);

            var sql = $"""
                UPDATE dbo.TA_CONFIGURACION
                SET VALOR = N'',
                    {detailColumn} = @ValorAux,
                    GRUPO = @Grupo,
                    FechaHora_Modificacion = GETDATE()
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;

                IF @@ROWCOUNT = 0
                BEGIN
                    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
                    VALUES (@Clave, N'', @ValorAux, @Grupo, GETDATE(), GETDATE());
                END;
                """;

            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.AddWithValue("@Clave", key);
            cmd.Parameters.AddWithValue("@ValorAux", json);
            cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
            await cmd.ExecuteNonQueryAsync(token);
            return true;
        }, "No se pudo guardar la preferencia de bandeja de conversaciones.", ct);

    public Task<ConversacionAlfaKnowledgeConnectionTestResultDto> TestAlfaKnowledgeConnectionAsync(ConversacionAlfaKnowledgeConfigDto config, CancellationToken ct = default)
        => ExecuteLoggedAsync("Conversaciones", "TestAlfaKnowledgeConnection", async token =>
        {
            ArgumentNullException.ThrowIfNull(config);

            var normalized = Normalize(config);
            if (string.IsNullOrWhiteSpace(normalized.BaseUrl))
                throw new InvalidOperationException("Completá la Base URL de AlfaKnowledge antes de probar la conexión.");

            if (string.IsNullOrWhiteSpace(normalized.ApiKey))
                throw new InvalidOperationException("Completá la API Key de AlfaKnowledge antes de probar la conexión.");

            var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(Math.Max(normalized.TimeoutSeconds, 1));

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{normalized.BaseUrl}/api/health/db");
            request.Headers.Add("X-Api-Key", normalized.ApiKey);

            if (!string.IsNullOrWhiteSpace(normalized.KnowledgeBaseId))
                request.Headers.Add(KnowledgeBaseHeaderName, normalized.KnowledgeBaseId);

            using var response = await client.SendAsync(request, token);
            var body = await response.Content.ReadAsStringAsync(token);

            string service = string.Empty;
            string database = string.Empty;
            string dataSource = string.Empty;
            string knowledgeBase = string.Empty;
            string message = string.Empty;

            if (!string.IsNullOrWhiteSpace(body))
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                service = ReadJsonString(root, "service");
                database = ReadJsonString(root, "database");
                dataSource = ReadJsonString(root, "dataSource");
                knowledgeBase = ReadJsonString(root, "knowledgeBase");
                message = ReadJsonString(root, "message");
            }

            return new ConversacionAlfaKnowledgeConnectionTestResultDto
            {
                Success = response.IsSuccessStatusCode,
                StatusCode = (int)response.StatusCode,
                Service = service,
                Database = database,
                DataSource = dataSource,
                KnowledgeBase = knowledgeBase,
                Message = message
            };
        }, "No se pudo probar la conexión con AlfaKnowledge.", ct);

    private static async Task<string> ResolveDetailColumnAsync(SqlConnection cn, CancellationToken ct)
    {
        // Acepta ValorAux / VALOR_AUX / valor_aux y cae en DESCRIPCION solo como último recurso.
        const string sql = """
            SELECT TOP (1) name
            FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
              AND LOWER(name) IN (N'valoraux', N'valor_aux', N'descripcion')
            ORDER BY CASE WHEN LOWER(name) IN (N'valoraux', N'valor_aux') THEN 0 ELSE 1 END
            """;

        await using var cmd = new SqlCommand(sql, cn);
        var result = await cmd.ExecuteScalarAsync(ct);
        var column = Convert.ToString(result) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(column))
            throw new InvalidOperationException("TA_CONFIGURACION no tiene columna ValorAux ni DESCRIPCION disponibles para guardar la configuración extendida.");

        return column;
    }

    private static string BuildSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN
            (
                'CONV_WHATSAPP_PROVIDER_MODE',
                'CONV_WHATSAPP_DEFAULT_PROVIDER',
                'CONV_WHATSAPP_VERIFY_TOKEN',
                'CONV_WHATSAPP_ACCESS_TOKEN',
                'CONV_WHATSAPP_PHONE_NUMBER_ID',
                'CONV_WHATSAPP_BUSINESS_ACCOUNT_ID',
                'CONV_WHATSAPP_APP_SECRET',
                'CONV_WHATSAPP_API_VERSION',
                'CONV_WHATSAPP_PUBLIC_BASE_URL',
                'CONV_WHATSAPP_WEB_SESSION_MODE',
                'CONV_WHATSAPP_WEB_PHONE_NUMBER',
                'CONV_WHATSAPP_WEB_SESSION_STATUS',
                'CONV_WHATSAPP_WEB_DISPLAY_NAME',
                'CONV_WHATSAPP_WEB_INSTANCE_NAME',
                'CONV_WHATSAPP_WEB_PAIRING_TOKEN',
                'CONV_WHATSAPP_WEB_PAIRING_CODE',
                'CONV_WHATSAPP_WEB_PAIRING_QR_PAYLOAD',
                'CONV_WHATSAPP_WEB_PAIRING_QR_DATA_URL',
                'CONV_WHATSAPP_WEB_PAIRING_GENERATED_AT_UTC',
                'CONV_WHATSAPP_WEB_PAIRING_EXPIRES_AT_UTC',
                'CONV_WHATSAPP_WEBHOOK_PATH'
            )
            """;

    private static string BuildInstagramSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN
            (
                'CONV_INSTAGRAM_APP_ID',
                'CONV_INSTAGRAM_APP_SECRET',
                'CONV_INSTAGRAM_VERIFY_TOKEN',
                'CONV_INSTAGRAM_ACCESS_TOKEN',
                'CONV_INSTAGRAM_ACCOUNT_ID',
                'CONV_INSTAGRAM_FACEBOOK_PAGE_ID',
                'CONV_INSTAGRAM_API_VERSION',
                'CONV_INSTAGRAM_PUBLIC_BASE_URL',
                'CONV_INSTAGRAM_WEBHOOK_PATH'
            )
            """;

    private static string BuildFacebookSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN
            (
                'CONV_FACEBOOK_APP_ID',
                'CONV_FACEBOOK_APP_SECRET',
                'CONV_FACEBOOK_VERIFY_TOKEN',
                'CONV_FACEBOOK_ACCESS_TOKEN',
                'CONV_FACEBOOK_PAGE_ID',
                'CONV_FACEBOOK_PAGE_USERNAME',
                'CONV_FACEBOOK_API_VERSION',
                'CONV_FACEBOOK_PUBLIC_BASE_URL',
                'CONV_FACEBOOK_WEBHOOK_PATH'
            )
            """;

    private static string BuildWebChatSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN
            (
                'CONV_WEBCHAT_ACTIVO',
                'CONV_WEBCHAT_DOMINIOS_PERMITIDOS',
                'CONV_WEBCHAT_MENSAJE_BIENVENIDA',
                'CONV_WEBCHAT_TITULO',
                'CONV_WEBCHAT_COLOR',
                'CONV_WEBCHAT_IMAGENES',
                'CONV_WEBCHAT_AUDIOS',
                'CONV_WEBCHAT_SITE_KEY'
            )
            """;

    private static string BuildMercadoLibreSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN
            (
                'CONV_MELI_CLIENT_ID',
                'CONV_MELI_CLIENT_SECRET',
                'CONV_MELI_ACCESS_TOKEN',
                'CONV_MELI_REFRESH_TOKEN',
                'CONV_MELI_SELLER_ID',
                'CONV_MELI_SITE_ID',
                'CONV_MELI_PUBLIC_BASE_URL',
                'CONV_MELI_WEBHOOK_PATH',
                'CONV_MELI_OAUTH_CALLBACK_PATH',
                'CONV_MELI_API_BASE_URL'
            )
            """;

    private static string BuildAlfaKnowledgeSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN
            (
                'CONV_ALFAKNOWLEDGE_BASE_URL',
                'CONV_ALFAKNOWLEDGE_API_KEY',
                'CONV_ALFAKNOWLEDGE_KNOWLEDGE_BASE_ID',
                'CONV_ALFAKNOWLEDGE_INSTRUCCIONES',
                'CONV_ALFAKNOWLEDGE_TIMEOUT_SECONDS'
            )
            """;

    // Claves que se leen = exactamente las que se graban (BuildAutomatizacionesItems con Todas). Antes era
    // una lista escrita a mano y quedaron afuera CONV_BOT_CANALES, CONV_BOT_GENERA_TICKET,
    // CONV_BOT_WEB_PIDE_DATOS y la encuesta: se guardaban pero al leer siempre volvía el valor por
    // defecto (2026-10-20).
    private static readonly Lazy<string[]> _automatizacionesClavesLeidas = new(() =>
        BuildAutomatizacionesItems(new ConversacionAutomatizacionesConfigDto(), ConversacionAutomatizacionSeccion.Todas)
            .Select(x => x.Clave.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray());

    internal static IReadOnlyList<string> AutomatizacionesClavesLeidas => _automatizacionesClavesLeidas.Value;

    private static string AutomatizacionesClavesSqlList
        => string.Join(", ", AutomatizacionesClavesLeidas.Select(k => "'" + k.Replace("'", "''") + "'"));

    private static string BuildAutomatizacionesSelectSql(string detailColumn)
        => $"""
            SELECT
                UPPER(LTRIM(RTRIM(CLAVE))),
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN ({AutomatizacionesClavesSqlList})
            """;

    private static IEnumerable<(string Key, string Value)> BuildItems(ConversacionWhatsAppConfigDto config)
    {
        yield return ("CONV_WHATSAPP_PROVIDER_MODE", config.ProviderMode);
        yield return ("CONV_WHATSAPP_DEFAULT_PROVIDER", config.DefaultProvider);
        yield return ("CONV_WHATSAPP_VERIFY_TOKEN", config.VerifyToken);
        yield return ("CONV_WHATSAPP_ACCESS_TOKEN", config.AccessToken);
        yield return ("CONV_WHATSAPP_PHONE_NUMBER_ID", config.PhoneNumberId);
        yield return ("CONV_WHATSAPP_BUSINESS_ACCOUNT_ID", config.BusinessAccountId);
        yield return ("CONV_WHATSAPP_APP_SECRET", config.AppSecret);
        yield return ("CONV_WHATSAPP_API_VERSION", config.ApiVersion);
        yield return ("CONV_WHATSAPP_PUBLIC_BASE_URL", config.PublicBaseUrl);
        yield return ("CONV_WHATSAPP_WEBHOOK_PATH", config.WebhookPath);
        yield return ("CONV_WHATSAPP_WEB_SESSION_MODE", config.WebSessionMode);
        yield return ("CONV_WHATSAPP_WEB_PHONE_NUMBER", config.WebPhoneNumber);
        yield return ("CONV_WHATSAPP_WEB_SESSION_STATUS", config.WebSessionStatus);
        yield return ("CONV_WHATSAPP_WEB_DISPLAY_NAME", config.WebDisplayName);
        yield return ("CONV_WHATSAPP_WEB_INSTANCE_NAME", config.WebInstanceName);
        yield return ("CONV_WHATSAPP_WEB_PAIRING_TOKEN", config.WebPairingToken);
        yield return ("CONV_WHATSAPP_WEB_PAIRING_CODE", config.WebPairingCode);
        yield return ("CONV_WHATSAPP_WEB_PAIRING_QR_PAYLOAD", config.WebPairingQrPayload);
        yield return ("CONV_WHATSAPP_WEB_PAIRING_QR_DATA_URL", config.WebPairingQrDataUrl);
        yield return ("CONV_WHATSAPP_WEB_PAIRING_GENERATED_AT_UTC", FormatUtc(config.WebPairingGeneratedAtUtc));
        yield return ("CONV_WHATSAPP_WEB_PAIRING_EXPIRES_AT_UTC", FormatUtc(config.WebPairingExpiresAtUtc));
    }

    private static IEnumerable<(string Key, string Value)> BuildItems(ConversacionInstagramConfigDto config)
    {
        yield return ("CONV_INSTAGRAM_APP_ID", config.AppId);
        yield return ("CONV_INSTAGRAM_APP_SECRET", config.AppSecret);
        yield return ("CONV_INSTAGRAM_VERIFY_TOKEN", config.VerifyToken);
        yield return ("CONV_INSTAGRAM_ACCESS_TOKEN", config.AccessToken);
        yield return ("CONV_INSTAGRAM_ACCOUNT_ID", config.InstagramAccountId);
        yield return ("CONV_INSTAGRAM_FACEBOOK_PAGE_ID", config.FacebookPageId);
        yield return ("CONV_INSTAGRAM_API_VERSION", config.ApiVersion);
        yield return ("CONV_INSTAGRAM_PUBLIC_BASE_URL", config.PublicBaseUrl);
        yield return ("CONV_INSTAGRAM_WEBHOOK_PATH", config.WebhookPath);
    }

    private static IEnumerable<(string Key, string Value)> BuildItems(ConversacionFacebookConfigDto config)
    {
        yield return ("CONV_FACEBOOK_APP_ID", config.AppId);
        yield return ("CONV_FACEBOOK_APP_SECRET", config.AppSecret);
        yield return ("CONV_FACEBOOK_VERIFY_TOKEN", config.VerifyToken);
        yield return ("CONV_FACEBOOK_ACCESS_TOKEN", config.AccessToken);
        yield return ("CONV_FACEBOOK_PAGE_ID", config.PageId);
        yield return ("CONV_FACEBOOK_PAGE_USERNAME", config.PageUsername);
        yield return ("CONV_FACEBOOK_API_VERSION", config.ApiVersion);
        yield return ("CONV_FACEBOOK_PUBLIC_BASE_URL", config.PublicBaseUrl);
        yield return ("CONV_FACEBOOK_WEBHOOK_PATH", config.WebhookPath);
    }

    private static IEnumerable<(string Key, string Value)> BuildItems(ConversacionMercadoLibreConfigDto config)
    {
        yield return ("CONV_MELI_CLIENT_ID", config.ClientId);
        yield return ("CONV_MELI_CLIENT_SECRET", config.ClientSecret);
        yield return ("CONV_MELI_ACCESS_TOKEN", config.AccessToken);
        yield return ("CONV_MELI_REFRESH_TOKEN", config.RefreshToken);
        yield return ("CONV_MELI_SELLER_ID", config.SellerId);
        yield return ("CONV_MELI_SITE_ID", config.SiteId);
        yield return ("CONV_MELI_PUBLIC_BASE_URL", config.PublicBaseUrl);
        yield return ("CONV_MELI_WEBHOOK_PATH", config.WebhookPath);
        yield return ("CONV_MELI_OAUTH_CALLBACK_PATH", config.OAuthCallbackPath);
        yield return ("CONV_MELI_API_BASE_URL", config.ApiBaseUrl);
    }

    private static IEnumerable<(string Key, string Value)> BuildItems(ConversacionAlfaKnowledgeConfigDto config)
    {
        yield return ("CONV_ALFAKNOWLEDGE_BASE_URL", config.BaseUrl);
        yield return ("CONV_ALFAKNOWLEDGE_API_KEY", config.ApiKey);
        yield return ("CONV_ALFAKNOWLEDGE_KNOWLEDGE_BASE_ID", config.KnowledgeBaseId);
        yield return ("CONV_ALFAKNOWLEDGE_INSTRUCCIONES", config.Instrucciones);
        yield return ("CONV_ALFAKNOWLEDGE_TIMEOUT_SECONDS", config.TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static ConversacionWhatsAppConfigDto Normalize(ConversacionWhatsAppConfigDto config)
    {
        var path = string.IsNullOrWhiteSpace(config.WebhookPath) ? DefaultWebhookPath : config.WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return new ConversacionWhatsAppConfigDto
        {
            ProviderMode = NormalizeWhatsAppProviderMode(config.ProviderMode),
            DefaultProvider = NormalizeWhatsAppDefaultProvider(config.DefaultProvider),
            VerifyToken = (config.VerifyToken ?? string.Empty).Trim(),
            AccessToken = (config.AccessToken ?? string.Empty).Trim(),
            PhoneNumberId = (config.PhoneNumberId ?? string.Empty).Trim(),
            BusinessAccountId = (config.BusinessAccountId ?? string.Empty).Trim(),
            AppSecret = (config.AppSecret ?? string.Empty).Trim(),
            ApiVersion = string.IsNullOrWhiteSpace(config.ApiVersion) ? "v22.0" : config.ApiVersion.Trim(),
            PublicBaseUrl = NormalizeWhatsAppPublicBaseUrl(config.PublicBaseUrl),
            WebhookPath = path,
            WebSessionMode = NormalizeWhatsAppWebSessionMode(config.WebSessionMode),
            WebPhoneNumber = (config.WebPhoneNumber ?? string.Empty).Trim(),
            WebSessionStatus = NormalizeWhatsAppWebSessionStatus(config.WebSessionStatus),
            WebDisplayName = (config.WebDisplayName ?? string.Empty).Trim(),
            WebInstanceName = (config.WebInstanceName ?? string.Empty).Trim(),
            WebPairingToken = (config.WebPairingToken ?? string.Empty).Trim(),
            WebPairingCode = NormalizePairingCode(config.WebPairingCode),
            WebPairingQrPayload = (config.WebPairingQrPayload ?? string.Empty).Trim(),
            WebPairingQrDataUrl = (config.WebPairingQrDataUrl ?? string.Empty).Trim(),
            WebPairingGeneratedAtUtc = NormalizeUtc(config.WebPairingGeneratedAtUtc),
            WebPairingExpiresAtUtc = NormalizeUtc(config.WebPairingExpiresAtUtc),
            ConfigSource = string.Empty
        };
    }

    private static string NormalizeWhatsAppProviderMode(string? value)
        => value?.Trim().ToUpperInvariant() switch
        {
            ConversacionWhatsAppProviderModes.WebOnly => ConversacionWhatsAppProviderModes.WebOnly,
            ConversacionWhatsAppProviderModes.MetaAndWeb => ConversacionWhatsAppProviderModes.MetaAndWeb,
            _ => ConversacionWhatsAppProviderModes.MetaOnly
        };

    private static string NormalizeWhatsAppDefaultProvider(string? value)
        => value?.Trim().ToUpperInvariant() switch
        {
            ConversacionWhatsAppProviders.WhatsAppWeb => ConversacionWhatsAppProviders.WhatsAppWeb,
            _ => ConversacionWhatsAppProviders.MetaCloud
        };

    private static string NormalizeWhatsAppWebSessionMode(string? value)
        => value?.Trim().ToUpperInvariant() switch
        {
            ConversacionWhatsAppWebSessionModes.PhoneNumber => ConversacionWhatsAppWebSessionModes.PhoneNumber,
            _ => ConversacionWhatsAppWebSessionModes.Qr
        };

    private static string NormalizeWhatsAppWebSessionStatus(string? value)
        => value?.Trim().ToUpperInvariant() switch
        {
            ConversacionWhatsAppWebSessionStatuses.PendingQr => ConversacionWhatsAppWebSessionStatuses.PendingQr,
            ConversacionWhatsAppWebSessionStatuses.Connected => ConversacionWhatsAppWebSessionStatuses.Connected,
            _ => ConversacionWhatsAppWebSessionStatuses.Disconnected
        };

    private static ConversacionesInboxPreferenceDto NormalizeInboxPreference(ConversacionesInboxPreferenceDto? preference)
    {
        var canal = (preference?.Canal ?? string.Empty).Trim().ToUpperInvariant();
        canal = canal switch
        {
            "WHATSAPP" => "WHATSAPP",
            "INSTAGRAM" => "INSTAGRAM",
            "FACEBOOK" => "FACEBOOK",
            "MERCADOLIBRE" => "MERCADOLIBRE",
            "WEBCHAT" => "WEBCHAT",
            "INTERNO" => "INTERNO",
            _ => "SOCIAL"
        };

        return new ConversacionesInboxPreferenceDto
        {
            Canal = canal,
            IdNumeroWhatsApp = canal == "WHATSAPP" && preference?.IdNumeroWhatsApp is > 0
                ? preference.IdNumeroWhatsApp
                : null
        };
    }

    private static string BuildInboxPreferenceKey(string userName, string? sistema)
    {
        var normalizedUser = (userName ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalizedUser))
            return string.Empty;

        var normalizedSystem = (sistema ?? string.Empty).Trim().ToUpperInvariant();
        var hashInput = $"{normalizedSystem}|{normalizedUser}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));
        return $"USUPREF-CONV-INBOX-{hash[..24]}";
    }

    private static ConversacionInstagramConfigDto Normalize(ConversacionInstagramConfigDto config)
    {
        var path = string.IsNullOrWhiteSpace(config.WebhookPath) ? DefaultInstagramWebhookPath : config.WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return new ConversacionInstagramConfigDto
        {
            AppId = (config.AppId ?? string.Empty).Trim(),
            AppSecret = (config.AppSecret ?? string.Empty).Trim(),
            VerifyToken = (config.VerifyToken ?? string.Empty).Trim(),
            AccessToken = (config.AccessToken ?? string.Empty).Trim(),
            InstagramAccountId = (config.InstagramAccountId ?? string.Empty).Trim(),
            FacebookPageId = (config.FacebookPageId ?? string.Empty).Trim(),
            ApiVersion = string.IsNullOrWhiteSpace(config.ApiVersion) ? "v22.0" : config.ApiVersion.Trim(),
            PublicBaseUrl = NormalizePublicBaseUrl(config.PublicBaseUrl, "Instagram"),
            WebhookPath = path,
            ConfigSource = string.Empty
        };
    }

    private static ConversacionFacebookConfigDto Normalize(ConversacionFacebookConfigDto config)
    {
        var path = string.IsNullOrWhiteSpace(config.WebhookPath) ? DefaultFacebookWebhookPath : config.WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return new ConversacionFacebookConfigDto
        {
            AppId = (config.AppId ?? string.Empty).Trim(),
            AppSecret = (config.AppSecret ?? string.Empty).Trim(),
            VerifyToken = (config.VerifyToken ?? string.Empty).Trim(),
            AccessToken = (config.AccessToken ?? string.Empty).Trim(),
            PageId = (config.PageId ?? string.Empty).Trim(),
            PageUsername = (config.PageUsername ?? string.Empty).Trim().TrimStart('@'),
            ApiVersion = string.IsNullOrWhiteSpace(config.ApiVersion) ? "v22.0" : config.ApiVersion.Trim(),
            PublicBaseUrl = NormalizePublicBaseUrl(config.PublicBaseUrl, "Facebook"),
            WebhookPath = path,
            ConfigSource = string.Empty
        };
    }

    private static ConversacionMercadoLibreConfigDto Normalize(ConversacionMercadoLibreConfigDto config)
    {
        var webhookPath = string.IsNullOrWhiteSpace(config.WebhookPath) ? DefaultMercadoLibreWebhookPath : config.WebhookPath.Trim();
        if (!webhookPath.StartsWith('/'))
            webhookPath = "/" + webhookPath;

        var callbackPath = string.IsNullOrWhiteSpace(config.OAuthCallbackPath) ? DefaultMercadoLibreOAuthCallbackPath : config.OAuthCallbackPath.Trim();
        if (!callbackPath.StartsWith('/'))
            callbackPath = "/" + callbackPath;

        var apiBaseUrl = string.IsNullOrWhiteSpace(config.ApiBaseUrl)
            ? "https://api.mercadolibre.com"
            : NormalizeBaseUrl(config.ApiBaseUrl);

        return new ConversacionMercadoLibreConfigDto
        {
            ClientId = (config.ClientId ?? string.Empty).Trim(),
            ClientSecret = (config.ClientSecret ?? string.Empty).Trim(),
            AccessToken = (config.AccessToken ?? string.Empty).Trim(),
            RefreshToken = (config.RefreshToken ?? string.Empty).Trim(),
            SellerId = (config.SellerId ?? string.Empty).Trim(),
            SiteId = string.IsNullOrWhiteSpace(config.SiteId) ? "MLA" : config.SiteId.Trim().ToUpperInvariant(),
            PublicBaseUrl = NormalizePublicBaseUrl(config.PublicBaseUrl, "Mercado Libre"),
            WebhookPath = webhookPath,
            OAuthCallbackPath = callbackPath,
            ApiBaseUrl = apiBaseUrl,
            ConfigSource = string.Empty
        };
    }

    private static ConversacionAlfaKnowledgeConfigDto Normalize(ConversacionAlfaKnowledgeConfigDto config)
    {
        var timeoutSeconds = config.TimeoutSeconds <= 0 ? 15 : config.TimeoutSeconds;

        return new ConversacionAlfaKnowledgeConfigDto
        {
            BaseUrl = NormalizeBaseUrl(config.BaseUrl),
            ApiKey = (config.ApiKey ?? string.Empty).Trim(),
            KnowledgeBaseId = (config.KnowledgeBaseId ?? string.Empty).Trim(),
            Instrucciones = (config.Instrucciones ?? string.Empty).Trim(),
            TimeoutSeconds = timeoutSeconds,
            ConfigSource = string.Empty
        };
    }

    private static string NormalizeBaseUrl(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().TrimEnd('/');

    private static string NormalizePublicBaseUrl(string? value, string channelName)
    {
        var normalized = NormalizeBaseUrl(value);
        if (string.IsNullOrWhiteSpace(normalized))
            return string.Empty;

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new InvalidOperationException($"La base pública de {channelName} debe ser una URL absoluta http/https. Ejemplo: https://midominio.com");
        }

        if (normalized == "." || normalized == "/" || normalized.Contains(' '))
            throw new InvalidOperationException($"La base pública de {channelName} no parece válida. Revisala antes de guardar la configuración del canal.");

        return normalized;
    }

    internal static string NormalizeWhatsAppPublicBaseUrl(string? value)
    {
        var normalized = NormalizeBaseUrl(value);
        if (string.IsNullOrWhiteSpace(normalized))
            return string.Empty;

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrWhiteSpace(uri.Host)
            || IsLocalHost(uri.Host)
            || normalized.Contains(' '))
        {
            throw new InvalidOperationException("La base pública de WhatsApp debe estar vacía para usar el fallback global o ser una URL pública HTTPS. No uses localhost, HTTP ni rutas relativas.");
        }

        return normalized;
    }

    private static bool IsLocalHost(string host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
           || string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
           || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);

    private static string ResolveConfigSource(Dictionary<string, string> values, int expectedKeys = 8)
    {
        if (values.Count == 0)
            return "appsettings";

        var hasFallback = values.Count < expectedKeys;
        return hasFallback ? "mixta" : "TA_CONFIGURACION";
    }

    /// <summary>
    /// Precedencia tenant -&gt; fallback global -&gt; default. Un valor de tenant presente pero en blanco
    /// (clave existe con VALOR vacío/espacios) se trata igual que ausente: cae al fallback. Visibilidad
    /// internal (en vez de private) a propósito para poder testear directamente esta precedencia sin
    /// una conexión SQL real -- ver WhatsAppVerifyTokenPrecedenceTests (incidente Base4271/Base4264,
    /// 2026-09).
    /// </summary>
    internal static string ReadValue(Dictionary<string, string> values, string key, string fallback, string defaultValue = "")
    {
        if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            return value.Trim();

        if (!string.IsNullOrWhiteSpace(fallback))
            return fallback.Trim();

        return defaultValue;
    }

    private static int ReadIntValue(Dictionary<string, string> values, string key, int fallback, int defaultValue)
    {
        if (values.TryGetValue(key, out var value)
            && int.TryParse(value, out var parsed)
            && parsed > 0)
        {
            return parsed;
        }

        return fallback > 0 ? fallback : defaultValue;
    }

    private static DateTime? ReadDateTimeValue(Dictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            return null;

        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
    }

    private static string ResolveStoredValue(string value, string auxValue)
    {
        if (!string.IsNullOrWhiteSpace(value))
            return value.Trim();

        return string.IsNullOrWhiteSpace(auxValue) ? string.Empty : auxValue.Trim();
    }

    // CONV_BOT_CANALES: lista de canales separada por coma. Sin valor = todos (compatibilidad con
    // bases que ya tenían el bot activo); "NINGUNO" = el bot no responde en ningún canal.
    internal const string BotCanalesNinguno = "NINGUNO";

    /// <summary>Sólo los modelos de la lista (tienen precio cargado); cualquier otro valor = el del servidor.</summary>
    internal static string NormalizarModeloAsistente(string? value)
    {
        var v = (value ?? string.Empty).Trim();
        return ConversacionAutomatizacionesConfigDto.AsistenteModelosDisponibles
            .FirstOrDefault(m => string.Equals(m.Codigo, v, StringComparison.OrdinalIgnoreCase))?.Codigo ?? string.Empty;
    }

    internal static List<string> ParseBotCanales(string? value)
    {
        var raw = (value ?? string.Empty).Trim();
        if (raw.Length == 0)
            return [.. ConversacionAutomatizacionesConfigDto.BotCanalesDisponibles.Select(x => x.Codigo)];
        if (string.Equals(raw, BotCanalesNinguno, StringComparison.OrdinalIgnoreCase))
            return [];

        var validos = ConversacionAutomatizacionesConfigDto.BotCanalesDisponibles.Select(x => x.Codigo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToUpperInvariant())
            .Where(validos.Contains)
            .Distinct()
            .ToList();
    }

    internal static string FormatBotCanales(IEnumerable<string>? canales)
    {
        var lista = ParseBotCanales(string.Join(',', canales ?? []) is { Length: > 0 } joined ? joined : BotCanalesNinguno);
        return lista.Count == 0 ? BotCanalesNinguno : string.Join(',', lista);
    }

    private static List<string> ParseDelimitedList(string? value)
        => NormalizeDelimitedList((value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static List<string> NormalizeDelimitedList(IEnumerable<string>? values)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in values ?? [])
        {
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0 || !seen.Add(value))
                continue;

            result.Add(value);
        }

        return result;
    }

    private static (string Value, string AuxValue) SplitStoredValue(string? value)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        if (normalized.Length > 150)
            return (string.Empty, normalized);

        return (normalized, string.Empty);
    }

    private static object DbNullable(string? value)
        => string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private static string FormatUtc(DateTime? value)
        => value.HasValue
            ? value.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            : string.Empty;

    private static DateTime? NormalizeUtc(DateTime? value)
        => value.HasValue
            ? DateTime.SpecifyKind(value.Value.ToUniversalTime(), DateTimeKind.Utc)
            : null;

    private static string NormalizePairingCode(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToUpperInvariant();

    private static string BuildPairingCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<char> buffer = stackalloc char[8];
        var bytes = RandomNumberGenerator.GetBytes(buffer.Length);
        for (var i = 0; i < buffer.Length; i++)
            buffer[i] = alphabet[bytes[i] % alphabet.Length];

        return $"{new string(buffer[..4])}-{new string(buffer[4..])}";
    }

    private static string BuildWhatsAppWebPairingPayload(string instanceName, string sessionMode, string phone, string pairingToken, string pairingCode, DateTime expiresUtc)
    {
        var payload = new
        {
            provider = ConversacionWhatsAppProviders.WhatsAppWeb,
            instance = instanceName,
            mode = sessionMode,
            phone = string.IsNullOrWhiteSpace(phone) ? null : phone,
            token = pairingToken,
            code = string.IsNullOrWhiteSpace(pairingCode) ? null : pairingCode,
            expiresAtUtc = expiresUtc.ToString("O", CultureInfo.InvariantCulture)
        };

        return JsonSerializer.Serialize(payload);
    }

    private static ConversacionWhatsAppNumeroDto MapWhatsAppNumero(SqlDataReader rd)
    {
        var qrPayload = GetString(rd, 11);
        return new ConversacionWhatsAppNumeroDto
        {
            IdNumero = rd.GetInt32(0),
            PhoneNumberId = GetString(rd, 1),
            Nombre = GetString(rd, 2),
            Activo = rd.GetBoolean(3),
            WebSessionMode = NormalizeWhatsAppWebSessionMode(GetString(rd, 4)),
            WebPhoneNumber = GetString(rd, 5),
            WebSessionStatus = NormalizeWhatsAppWebSessionStatus(GetString(rd, 6)),
            WebDisplayName = GetString(rd, 7),
            WebInstanceName = GetString(rd, 8),
            WebPairingToken = GetString(rd, 9),
            WebPairingCode = GetString(rd, 10),
            WebPairingQrPayload = qrPayload,
            WebPairingQrDataUrl = string.IsNullOrWhiteSpace(qrPayload) ? string.Empty : BuildQrCodeDataUrl(qrPayload),
            WebRuntimeState = GetString(rd, 12),
            WebLastError = GetString(rd, 13),
            WebWorkerProcessId = rd.IsDBNull(14) ? null : rd.GetInt32(14),
            WebPairingGeneratedAtUtc = rd.IsDBNull(15) ? null : rd.GetDateTime(15),
            WebPairingExpiresAtUtc = rd.IsDBNull(16) ? null : rd.GetDateTime(16),
            WebRuntimeUpdatedAtUtc = rd.IsDBNull(17) ? null : rd.GetDateTime(17),
            MetaBusinessId = GetString(rd, 18),
            WabaId = GetString(rd, 19)
        };
    }

    private static void FillWhatsAppNumeroParameters(
        SqlCommand cmd,
        ConversacionWhatsAppNumeroDto numero,
        string phoneNumberId,
        string nombre,
        bool includeMetaFields = true,
        bool includeWebFields = true)
    {
        if (includeMetaFields)
        {
            cmd.Parameters.AddWithValue("@PhoneNumberId", phoneNumberId);
            cmd.Parameters.AddWithValue("@Nombre", nombre);
            cmd.Parameters.AddWithValue("@Activo", numero.Activo);
        }

        if (includeWebFields)
        {
            cmd.Parameters.AddWithValue("@WebSessionMode", NormalizeWhatsAppWebSessionMode(numero.WebSessionMode));
            cmd.Parameters.AddWithValue("@WebPhoneNumber", DbNullable((numero.WebPhoneNumber ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebSessionStatus", NormalizeWhatsAppWebSessionStatus(numero.WebSessionStatus));
            cmd.Parameters.AddWithValue("@WebDisplayName", DbNullable((numero.WebDisplayName ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebInstanceName", DbNullable((numero.WebInstanceName ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebPairingToken", DbNullable((numero.WebPairingToken ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebPairingCode", DbNullable((numero.WebPairingCode ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebPairingQrPayload", DbNullable((numero.WebPairingQrPayload ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebPairingGeneratedAtUtc", numero.WebPairingGeneratedAtUtc.HasValue ? numero.WebPairingGeneratedAtUtc.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("@WebPairingExpiresAtUtc", numero.WebPairingExpiresAtUtc.HasValue ? numero.WebPairingExpiresAtUtc.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("@WebRuntimeState", DbNullable((numero.WebRuntimeState ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebLastError", DbNullable((numero.WebLastError ?? string.Empty).Trim()));
            cmd.Parameters.AddWithValue("@WebWorkerProcessId", numero.WebWorkerProcessId.HasValue ? numero.WebWorkerProcessId.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("@WebRuntimeUpdatedAtUtc", numero.WebRuntimeUpdatedAtUtc.HasValue ? numero.WebRuntimeUpdatedAtUtc.Value : DBNull.Value);
        }
    }

    private static async Task<HashSet<string>> GetTableColumnsAsync(SqlConnection cn, string tableName, CancellationToken ct)
    {
        const string sql = """
            SELECT c.name
            FROM sys.columns c
            WHERE c.object_id = OBJECT_ID(@TableName);
            """;

        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@TableName", tableName);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (await rd.ReadAsync(ct))
            result.Add(GetString(rd, 0));

        return result;
    }

    private static bool HasColumn(HashSet<string> columns, string columnName)
        => columns.Contains(columnName);

    /// <summary>
    /// Guardas de esquema para Portfolio -- puras y testeables sin DB real (ver
    /// WhatsAppPortfolioSchemaGuardTests). "La tabla existe" NO alcanza: un tenant podría quedar en un
    /// estado parcial si el motor de actualizaciones se interrumpe entre el CREATE TABLE y el ALTER
    /// TABLE ADD LastResolutionAttemptUtc del mismo script (cada batch se ejecuta por separado, no todo
    /// en una transacción) -- estas guardas verifican cada columna que la sentencia SQL va a referenciar
    /// explícitamente, no sólo "¿hay alguna columna?".
    /// </summary>
    internal static bool CanReadPortfolioCache(HashSet<string> portfolioColumns)
        => HasColumn(portfolioColumns, "MetaBusinessId") && HasColumn(portfolioColumns, "PortfolioName");

    internal static bool CanWritePortfolioCache(HashSet<string> portfolioColumns)
        => HasColumn(portfolioColumns, "MetaBusinessId")
           && HasColumn(portfolioColumns, "PortfolioName")
           && HasColumn(portfolioColumns, "ModifiedAtUtc")
           && HasColumn(portfolioColumns, "LastResolutionAttemptUtc");

    internal static bool CanWriteNumeroMetaIdentity(HashSet<string> numeroColumns)
        => HasColumn(numeroColumns, "MetaBusinessId") && HasColumn(numeroColumns, "WabaId");

    /// <summary>Mismo criterio que CanReadPortfolioCache/CanWritePortfolioCache, para la caché WABA-&gt;Business
    /// de números manuales (CONV_WHATSAPP_WABA_BUSINESS_MAP).</summary>
    internal static bool CanReadWabaBusinessMap(HashSet<string> columns)
        => HasColumn(columns, "WabaId") && HasColumn(columns, "MetaBusinessId");

    internal static bool CanWriteWabaBusinessMap(HashSet<string> columns)
        => HasColumn(columns, "WabaId")
           && HasColumn(columns, "MetaBusinessId")
           && HasColumn(columns, "ModifiedAtUtc")
           && HasColumn(columns, "LastResolutionAttemptUtc");

    private static bool HasAnyWhatsAppWebColumns(HashSet<string> columns)
        => HasColumn(columns, "WebSessionMode");

    private static bool IsWhatsAppWebManagedNumero(ConversacionWhatsAppNumeroDto numero)
    {
        if ((numero.PhoneNumberId ?? string.Empty).Trim().StartsWith("WEBPENDING-", StringComparison.OrdinalIgnoreCase))
            return true;

        if (numero.WebWorkerProcessId.HasValue
            || numero.WebPairingGeneratedAtUtc.HasValue
            || numero.WebPairingExpiresAtUtc.HasValue
            || numero.WebRuntimeUpdatedAtUtc.HasValue)
            return true;

        if (!string.IsNullOrWhiteSpace(numero.WebPhoneNumber)
            || !string.IsNullOrWhiteSpace(numero.WebDisplayName)
            || !string.IsNullOrWhiteSpace(numero.WebInstanceName)
            || !string.IsNullOrWhiteSpace(numero.WebPairingToken)
            || !string.IsNullOrWhiteSpace(numero.WebPairingCode)
            || !string.IsNullOrWhiteSpace(numero.WebPairingQrPayload)
            || !string.IsNullOrWhiteSpace(numero.WebRuntimeState)
            || !string.IsNullOrWhiteSpace(numero.WebLastError))
            return true;

        return string.Equals(numero.WebSessionStatus, ConversacionWhatsAppWebSessionStatuses.PendingQr, StringComparison.OrdinalIgnoreCase)
            || string.Equals(numero.WebSessionStatus, ConversacionWhatsAppWebSessionStatuses.Connected, StringComparison.OrdinalIgnoreCase);
    }

    private static string SelectStringColumn(HashSet<string> columns, string columnName)
        => HasColumn(columns, columnName) ? $"ISNULL({columnName}, '')" : "N''";

    private static string SelectNullableIntColumn(HashSet<string> columns, string columnName)
        => HasColumn(columns, columnName) ? columnName : "CAST(NULL AS int)";

    private static string SelectNullableDateColumn(HashSet<string> columns, string columnName)
        => HasColumn(columns, columnName) ? columnName : "CAST(NULL AS datetime)";

    private static string BuildWhatsAppNumeroWebUpdateAssignments(HashSet<string> columns)
    {
        var assignments = new List<string>();
        AddWebAssignment(columns, assignments, "WebSessionMode");
        AddWebAssignment(columns, assignments, "WebPhoneNumber");
        AddWebAssignment(columns, assignments, "WebSessionStatus");
        AddWebAssignment(columns, assignments, "WebDisplayName");
        AddWebAssignment(columns, assignments, "WebInstanceName");
        AddWebAssignment(columns, assignments, "WebPairingToken");
        AddWebAssignment(columns, assignments, "WebPairingCode");
        AddWebAssignment(columns, assignments, "WebPairingQrPayload");
        AddWebAssignment(columns, assignments, "WebPairingGeneratedAtUtc");
        AddWebAssignment(columns, assignments, "WebPairingExpiresAtUtc");
        AddWebAssignment(columns, assignments, "WebRuntimeState");
        AddWebAssignment(columns, assignments, "WebLastError");
        AddWebAssignment(columns, assignments, "WebWorkerProcessId");
        AddWebAssignment(columns, assignments, "WebRuntimeUpdatedAtUtc");
        return assignments.Count == 0 ? string.Empty : ",\n                        " + string.Join(",\n                        ", assignments);
    }

    private static string BuildWhatsAppNumeroWebInsertColumns(HashSet<string> columns)
    {
        var names = GetWhatsAppNumeroWebColumnNames(columns);
        return names.Count == 0 ? string.Empty : ",\n                        " + string.Join(",\n                        ", names);
    }

    private static string BuildWhatsAppNumeroWebInsertValues(HashSet<string> columns)
    {
        var names = GetWhatsAppNumeroWebColumnNames(columns);
        return names.Count == 0 ? string.Empty : ",\n                        @" + string.Join(",\n                        @", names);
    }

    private static List<string> GetWhatsAppNumeroWebColumnNames(HashSet<string> columns)
    {
        var names = new List<string>();
        AddWebColumnName(columns, names, "WebSessionMode");
        AddWebColumnName(columns, names, "WebPhoneNumber");
        AddWebColumnName(columns, names, "WebSessionStatus");
        AddWebColumnName(columns, names, "WebDisplayName");
        AddWebColumnName(columns, names, "WebInstanceName");
        AddWebColumnName(columns, names, "WebPairingToken");
        AddWebColumnName(columns, names, "WebPairingCode");
        AddWebColumnName(columns, names, "WebPairingQrPayload");
        AddWebColumnName(columns, names, "WebPairingGeneratedAtUtc");
        AddWebColumnName(columns, names, "WebPairingExpiresAtUtc");
        AddWebColumnName(columns, names, "WebRuntimeState");
        AddWebColumnName(columns, names, "WebLastError");
        AddWebColumnName(columns, names, "WebWorkerProcessId");
        AddWebColumnName(columns, names, "WebRuntimeUpdatedAtUtc");
        return names;
    }

    private static void AddWebAssignment(HashSet<string> columns, List<string> assignments, string columnName)
    {
        if (HasColumn(columns, columnName))
            assignments.Add($"{columnName} = @{columnName}");
    }

    private static void AddWebColumnName(HashSet<string> columns, List<string> names, string columnName)
    {
        if (HasColumn(columns, columnName))
            names.Add(columnName);
    }

    private static string BuildQrCodeDataUrl(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(qrData).GetGraphic(8);
        var bytes = System.Text.Encoding.UTF8.GetBytes(svg);
        return $"data:image/svg+xml;base64,{Convert.ToBase64String(bytes)}";
    }

    private static string GetString(SqlDataReader rd, int index)
        => rd.IsDBNull(index) ? string.Empty : Convert.ToString(rd.GetValue(index)) ?? string.Empty;

    // Convert.ToBoolean (no rd.GetBoolean) a propósito: TA_USUARIOS es una tabla legacy y en
    // algunas bases (ej. ALFANET2007) Administrador/EsGrupo/Activo están guardadas como int, no
    // bit -- GetBoolean tira InvalidCastException ahí, Convert.ToBoolean tolera ambos.
    private static bool GetBool(SqlDataReader rd, int index)
        => !rd.IsDBNull(index) && Convert.ToBoolean(rd.GetValue(index), CultureInfo.InvariantCulture);

    private static string ReadJsonString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var property))
            return string.Empty;

        return property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty
            : property.ToString();
    }

    private async Task<T> ExecuteLoggedAsync<T>(
        string module,
        string action,
        Func<CancellationToken, Task<T>> operation,
        string userMessage,
        CancellationToken ct)
    {
        try
        {
            return await operation(ct);
        }
        catch (SqlException ex) when (ex.Number == 208)
        {
            throw new InvalidOperationException("La tabla TA_CONFIGURACION no está disponible en la base activa.");
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var incidentId = await appEvents.LogErrorAsync(module, action, ex, userMessage, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(userMessage, incidentId, ex);
        }
    }

    private sealed record TenantConnectionContext(int? BaseId, string ConnectionString);
}
