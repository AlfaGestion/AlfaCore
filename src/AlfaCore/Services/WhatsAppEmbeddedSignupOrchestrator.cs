using AlfaCore.Configuration;
using AlfaCore.Models;
using Microsoft.Extensions.Options;

namespace AlfaCore.Services;

public sealed class WhatsAppEmbeddedSignupOrchestrator(
    IWhatsAppEmbeddedSignupStore store,
    IWhatsAppEmbeddedSignupStateProtector stateProtector,
    IMetaOAuthClient metaOAuthClient,
    IWhatsAppCredentialVault credentialVault,
    IWhatsAppPhonePinVault phonePinVault,
    IMetaWhatsAppManagementClient managementClient,
    IWhatsAppAssetOwnershipStore ownershipStore,
    IWhatsAppEmbeddedSignupErrorLogger errorLogger,
    IOptions<WhatsAppEmbeddedSignupOptions> options) : IWhatsAppEmbeddedSignupOrchestrator
{
    private readonly WhatsAppEmbeddedSignupOptions _options = options.Value;

    public WhatsAppEmbeddedSignupOrchestrator(
        IWhatsAppEmbeddedSignupStore store,
        IWhatsAppEmbeddedSignupStateProtector stateProtector,
        IMetaOAuthClient metaOAuthClient,
        IWhatsAppCredentialVault credentialVault,
        IOptions<WhatsAppEmbeddedSignupOptions> options)
        : this(store, stateProtector, metaOAuthClient, credentialVault, new UnsupportedPhonePinVault(), new UnsupportedManagementClient(), new UnsupportedOwnershipStore(), new NullErrorLogger(), options)
    {
    }

    public async Task<WhatsAppEmbeddedStartResult> StartAsync(WhatsAppEmbeddedStartRequest request, CancellationToken ct = default)
    {
        EnsureCanStart(request.IdBase);
        if (request.IdBase <= 0 || string.IsNullOrWhiteSpace(request.UsuarioIniciador))
            throw new ArgumentException("La base y el usuario iniciador son obligatorios.", nameof(request));
        _options.EnsureOnboardingGraphConfiguration();

        if (request.ReconnectNumeroId.HasValue)
        {
            if (request.ReconnectNumeroId <= 0 || request.OnboardingMode != WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence
                || string.IsNullOrWhiteSpace(request.ReconnectPhoneNumberId) || string.IsNullOrWhiteSpace(request.ReconnectWabaId))
                throw new ArgumentException("La reconexión requiere identificar el mismo número de Coexistence.");
            var owner = await ownershipStore.GetPhoneOwnershipAsync(request.ReconnectPhoneNumberId.Trim(), ct);
            if (owner is null || owner.IdBase != request.IdBase || owner.WabaId != request.ReconnectWabaId.Trim())
                throw new UnauthorizedAccessException("El número a recuperar no pertenece a esta base y cuenta de WhatsApp.");
        }
        else if (!string.IsNullOrWhiteSpace(request.ReconnectPhoneNumberId) || !string.IsNullOrWhiteSpace(request.ReconnectWabaId))
            throw new ArgumentException("La identidad de reconexión está incompleta.");

        var now = DateTime.UtcNow;
        var latest = await store.GetLatestForBaseAsync(request.IdBase, ct);
        if (latest is not null)
            await ReconcileExpiredAsync(latest, ct);
        if (latest is not null
            && latest.IdBase == request.IdBase
            && latest.ExpiresAtUtc > now
            && WhatsAppEmbeddedSignupCtaPolicy.IsActiveInProgress(latest.Status))
            throw new InvalidOperationException("Ya hay una configuración de WhatsApp en curso para esta base.");

        if (latest is not null
            && latest.IdBase == request.IdBase
            && latest.Status == WhatsAppEmbeddedOnboardingStatus.FailedRetryable)
            throw new InvalidOperationException("Ya hay una configuración de WhatsApp pendiente de reintento para esta base. Reintentala o usa \"Volver a conectar con Meta\" antes de iniciar otra.");

        var (state, hash) = stateProtector.Create();
        var item = new WhatsAppEmbeddedOnboardingDto
        {
            IdOnboarding = Guid.NewGuid(),
            IdBase = request.IdBase,
            IdCliente = request.IdCliente.Trim(),
            UsuarioIniciador = request.UsuarioIniciador.Trim(),
            CorrelationId = string.IsNullOrWhiteSpace(request.CorrelationId)
                ? Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))
                : request.CorrelationId.Trim(),
            StateHash = hash,
            ReconnectNumeroId = request.ReconnectNumeroId,
            ReconnectPhoneNumberId = request.ReconnectPhoneNumberId.Trim(),
            ReconnectWabaId = request.ReconnectWabaId.Trim(),
            OnboardingMode = request.OnboardingMode,
            Status = WhatsAppEmbeddedOnboardingStatus.Started,
            CurrentStep = "STARTED",
            StartedAtUtc = now,
            ModifiedAtUtc = now,
            ExpiresAtUtc = now.AddMinutes(_options.OnboardingExpirationMinutes)
        };
        await store.CreateAsync(item, ct);
        var persisted = await store.GetAsync(item.IdOnboarding, ct)
            ?? throw new InvalidOperationException("No se pudo verificar el onboarding recién creado.");
        if (persisted.OnboardingMode != request.OnboardingMode)
            throw new InvalidOperationException("El modo persistido del onboarding no coincide con el modo seleccionado.");
        return new(item.IdOnboarding, state, item.ExpiresAtUtc, persisted.OnboardingMode, persisted.CorrelationId);
    }

    public async Task HandleAuthorizationCallbackAsync(WhatsAppEmbeddedAuthorizationCallback callback, CancellationToken ct = default)
    {
        EnsureFeatureEnabled();
        if (callback.IdOnboarding == Guid.Empty || callback.IdBase <= 0 || string.IsNullOrWhiteSpace(callback.Usuario))
            throw new UnauthorizedAccessException("La sesión de autorización no es válida.");
        _options.EnsureOnboardingGraphConfiguration();
        if (string.IsNullOrWhiteSpace(callback.State) || string.IsNullOrWhiteSpace(callback.AuthorizationCode))
            throw new ArgumentException("La autorización de Meta está incompleta.", nameof(callback));

        var onboarding = await store.GetAsync(callback.IdOnboarding, ct)
            ?? throw new UnauthorizedAccessException("La sesión de autorización no existe.");
        if (onboarding.IdBase != callback.IdBase || !string.Equals(onboarding.UsuarioIniciador.Trim(), callback.Usuario.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("La sesión de autorización no pertenece a esta base o usuario.");
        if (!string.Equals(onboarding.StateHash, stateProtector.Hash(callback.State), StringComparison.Ordinal))
            throw new UnauthorizedAccessException("El state de autorización no es válido.");

        var consumed = await store.ConsumeStateAsync(onboarding.StateHash, callback.IdBase, callback.Usuario.Trim(), DateTime.UtcNow, ct);
        if (consumed is null || consumed.IdOnboarding != callback.IdOnboarding)
            throw new UnauthorizedAccessException("La autorización venció o ya fue utilizada.");

        if (onboarding.ReconnectNumeroId.HasValue
            && (callback.PhoneNumberId.Trim() != onboarding.ReconnectPhoneNumberId || callback.WabaId.Trim() != onboarding.ReconnectWabaId))
        {
            await store.MarkFinalFailureAsync(onboarding.IdOnboarding, "RECONNECT_ACCOUNT_MISMATCH",
                "Elegí el mismo WhatsApp que querés recuperar. No se modificaron el número ni sus conversaciones.", "", "RECONNECT_IDENTITY_CHECK", ct);
            throw new InvalidOperationException("Meta devolvió otra cuenta o una identidad incompleta. No se modificó el WhatsApp original.");
        }

        var context = new WhatsAppVaultSecretContext(
            callback.IdBase, callback.IdOnboarding, string.Empty, callback.WabaId.Trim(), callback.PhoneNumberId.Trim(),
            "META_EMBEDDED_SIGNUP_BUSINESS_AUTHORIZATION", null);
        var token = await metaOAuthClient.ExchangeCodeAsync(callback.AuthorizationCode, context, ct);
        try
        {
            await store.MarkAuthorizedAsync(callback.IdOnboarding, token.TokenReference.Value, string.Empty, ct);
        }
        catch
        {
            await credentialVault.RemoveAsync(token.TokenReference, ct);
            throw;
        }
    }

    /// <summary>
    /// Cancelación explícita de un onboarding STARTED (p. ej. el usuario cierra el popup de Meta y el
    /// propio SDK notifica la cancelación). Regresión Base4264 (2026-09-14, IdOnboarding
    /// d23ddd26-393b-4334-a0b9-87b1bb6e2098): esto SOLÍA hacer ConsumeStateAsync + UpdateStatusAsync en
    /// dos pasos separados -- si un callback real de autorización llegaba concurrentemente (p. ej.
    /// disparado por el watchdog visual del browser al mismo tiempo que Meta terminaba de verdad, ~90s
    /// después de iniciar), ambos caminos competían por consumir el MISMO state de un solo uso, y
    /// cualquiera de los dos podía ganar -- si ganaba éste, la autorización real quedaba CANCELLED sin
    /// ningún ErrorCode/ErrorSummary que lo explicara. Ahora es un único UPDATE atómico
    /// (CancelStartedIfNotConsumedAsync): si el state ya fue consumido por otra vía (en curso o
    /// completada), esto es un no-op silencioso -- nunca pisa una autorización real.
    /// </summary>
    public async Task HandleCancellationAsync(Guid idOnboarding, int idBase, string state, string usuario, CancellationToken ct = default)
    {
        EnsureFeatureEnabled();
        var item = await store.GetAsync(idOnboarding, ct) ?? throw new UnauthorizedAccessException("La sesión de autorización no existe.");
        if (item.IdBase != idBase || !string.Equals(item.UsuarioIniciador.Trim(), usuario.Trim(), StringComparison.OrdinalIgnoreCase) || !string.Equals(item.StateHash, stateProtector.Hash(state), StringComparison.Ordinal))
            throw new UnauthorizedAccessException("La sesión de autorización no pertenece a esta base o usuario.");
        await store.CancelStartedIfNotConsumedAsync(idOnboarding, idBase, item.StateHash, DateTime.UtcNow, ct);
    }

    public async Task<WhatsAppEmbeddedStatusView?> GetStatusAsync(Guid idOnboarding, CancellationToken ct = default)
    {
        var item = await store.GetAsync(idOnboarding, ct);
        if (item is null || !_options.Enabled) return null;
        await ReconcileExpiredAsync(item, ct);
        return WhatsAppEmbeddedSignupProgressMapper.Map(item);
    }

    public async Task<WhatsAppEmbeddedStatusView?> GetLatestStatusForBaseAsync(int idBase, CancellationToken ct = default)
    {
        if (!_options.Enabled) return null;
        var item = await store.GetLatestForBaseAsync(idBase, ct);
        if (item is null) return null;
        await ReconcileExpiredAsync(item, ct);
        return WhatsAppEmbeddedSignupProgressMapper.Map(item);
    }

    /// <summary>
    /// Transición de dominio automática STARTED → EXPIRED (distinta de HandleCancellationAsync:
    /// no requiere state/usuario). Sólo actúa cuando el onboarding sigue STARTED, no fue consumido
    /// y ya venció. Es la red de seguridad para popups abandonados, sesión Blazor perdida,
    /// servidor reiniciado o callback nunca recibido. Muta el <paramref name="item"/> en memoria
    /// únicamente si la transición atómica en el store realmente afectó la fila.
    /// </summary>
    private async Task ReconcileExpiredAsync(WhatsAppEmbeddedOnboardingDto item, CancellationToken ct)
    {
        if (item.Status != WhatsAppEmbeddedOnboardingStatus.Started
            || item.StateConsumedAtUtc is not null
            || item.ExpiresAtUtc > DateTime.UtcNow)
            return;
        if (await store.ExpireStaleStartedAsync(item.IdOnboarding, item.IdBase, ct))
        {
            item.Status = WhatsAppEmbeddedOnboardingStatus.Expired;
            item.CurrentStep = "EXPIRED";
        }
    }

    /// <summary>
    /// "Cancelar configuración": salida explícita de UX para abandonar un onboarding atascado en
    /// ACTION_REQUIRED (p. ej. el modo elegido no correspondía al asset real de Meta). Atómica por
    /// IdOnboarding + IdBase + Estado=ACTION_REQUIRED -- nunca cancela onboardings de otra Base, nunca
    /// toca ownership/Vault/Meta/subscribed_apps/callback. La fila queda preservada como historial
    /// (Estado=CANCELLED); la Base vuelve a poder iniciar una configuración nueva.
    /// </summary>
    public async Task<bool> CancelActionRequiredConfigurationAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
    {
        EnsureFeatureEnabled();
        if (idOnboarding == Guid.Empty || idBase <= 0) return false;
        return await store.CancelActionRequiredAsync(idOnboarding, idBase, ct);
    }

    public async Task<bool> CancelStartedConfigurationAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
    {
        EnsureFeatureEnabled();
        if (idOnboarding == Guid.Empty || idBase <= 0) return false;
        var item = await store.GetAsync(idOnboarding, ct);
        if (item is null || item.IdBase != idBase || item.Status != WhatsAppEmbeddedOnboardingStatus.Started)
            return false;
        if (await store.CancelStartedIfNotConsumedAsync(idOnboarding, idBase, item.StateHash, DateTime.UtcNow, ct))
            return true;
        // Si justo venció, la misma salida es pasarlo a EXPIRED (también libera la base).
        return await store.ExpireStaleStartedAsync(idOnboarding, idBase, ct);
    }

    public async Task<bool> SupersedeForReconnectAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
    {
        EnsureFeatureEnabled();
        if (idOnboarding == Guid.Empty || idBase <= 0) return false;
        return await store.SupersedeFailedForReconnectAsync(idOnboarding, idBase, DateTime.UtcNow, ct);
    }

    public async Task ProcessNextStepAsync(Guid idOnboarding, CancellationToken ct = default)
    {
        var item = await store.GetAsync(idOnboarding, ct)
            ?? throw new InvalidOperationException("El onboarding no existe.");
        EnsureFeatureEnabled();
        if (string.IsNullOrWhiteSpace(item.TokenReference))
            throw new InvalidOperationException("El onboarding no tiene una referencia de credencial autorizada.");

        var tokenReference = new WhatsAppCredentialReference(item.TokenReference.Trim());
        try
        {
            var inspection = await metaOAuthClient.InspectTokenAsync(tokenReference, ct);
            if (!inspection.IsValid)
            {
                await MarkReauthorizationRequiredAsync(item, ct);
                return;
            }

            switch (item.Status)
            {
                case WhatsAppEmbeddedOnboardingStatus.Authorized:
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.DiscoveringAssets, "DISCOVERING_ASSETS", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.DiscoveringAssets:
                    var discovered = await DiscoverAssetsAsync(item, tokenReference, ct);
                    if (discovered.Count == 0)
                    {
                        await MarkCustomerActionRequiredAsync(item, "Meta no devolvió números de WhatsApp autorizados.", ct);
                        return;
                    }
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.ValidatingOwnership, "VALIDATING_OWNERSHIP", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.ValidatingOwnership:
                    var ownedAssets = await DiscoverAssetsAsync(item, tokenReference, ct);
                    foreach (var waba in ownedAssets.GroupBy(x => new { x.BusinessId, x.WabaId }).Select(x => x.Key))
                    {
                        var decision = await ownershipStore.ReserveWabaAsync(waba.WabaId, item.IdBase, waba.BusinessId, ct);
                        if (decision.Result == WhatsAppAssetOwnershipResult.Conflict)
                        {
                            await MarkOwnershipConflictAsync(item, WhatsAppEmbeddedActionRequiredReason.WabaCrossTenantConflict, WhatsAppEmbeddedErrorCodes.WabaCrossTenantConflict, waba.WabaId, null, ct);
                            return;
                        }
                    }
                    foreach (var asset in ownedAssets)
                    {
                        var decision = await ownershipStore.ReservePhoneAsync(asset.PhoneNumberId, asset.WabaId, item.IdBase, ct);
                        if (decision.Result == WhatsAppAssetOwnershipResult.Conflict)
                        {
                            await MarkOwnershipConflictAsync(item, WhatsAppEmbeddedActionRequiredReason.PhoneCrossTenantConflict, WhatsAppEmbeddedErrorCodes.PhoneCrossTenantConflict, asset.WabaId, asset.PhoneNumberId, ct);
                            return;
                        }
                    }
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.ConfiguringAccess, "CONFIGURING_ACCESS", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.ConfiguringAccess:
                    foreach (var wabaId in (await DiscoverAssetsAsync(item, tokenReference, ct)).Select(x => x.WabaId).Distinct(StringComparer.Ordinal))
                        await managementClient.EnsureSystemUserAssignmentAsync(wabaId, tokenReference, ct);
                    await store.UpdateStatusAsync(
                        item.IdOnboarding,
                        item.Status,
                        _options.WebhookRoutingEnabled
                            ? WhatsAppEmbeddedOnboardingStatus.SubscribingWabas
                            : WhatsAppEmbeddedOnboardingStatus.CheckingCustomerPayment,
                        _options.WebhookRoutingEnabled ? "SUBSCRIBING_WABAS" : "ROUTING_PENDING",
                        ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.SubscribingWabas:
                    foreach (var wabaId in (await DiscoverAssetsAsync(item, tokenReference, ct)).Select(x => x.WabaId).Distinct(StringComparer.Ordinal))
                        await managementClient.EnsureWabaSubscriptionAsync(wabaId, item.IdBase, tokenReference, ct);
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.CheckingCustomerPayment, "CHECKING_CUSTOMER_PAYMENT", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.CheckingCustomerPayment:
                    foreach (var wabaId in (await DiscoverAssetsAsync(item, tokenReference, ct)).Select(x => x.WabaId).Distinct(StringComparer.Ordinal))
                    {
                        if (await managementClient.GetCustomerPaymentReadinessAsync(wabaId, tokenReference, ct) == MetaCustomerPaymentReadiness.CustomerActionRequired)
                        {
                            await store.MarkActionRequiredAsync(item.IdOnboarding, WhatsAppEmbeddedActionRequiredReason.CustomerPaymentSetupRequired,
                                "El cliente debe completar el método de pago directamente en Meta.", string.Empty, ct: ct);
                            return;
                        }
                    }
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.DiscoveringPhones, "DISCOVERING_PHONES", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.DiscoveringPhones:
                    var readyAssets = await DiscoverAssetsAsync(item, tokenReference, ct);
                    var requiresRegistration = readyAssets.Any(x => x.RegistrationStatus == MetaPhoneRegistrationStatus.RegistrationRequired);
                    if (requiresRegistration)
                    {
                        if (item.OnboardingMode == WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence)
                        {
                            await MarkCustomerActionRequiredAsync(item, "WhatsApp Business App no puede pasar por el registro Cloud API.", ct);
                            return;
                        }
                        await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.RegisteringPhones, "REGISTRATION_REQUIRED", ct);
                        return;
                    }
                    if (readyAssets.Any(x => x.RegistrationStatus is MetaPhoneRegistrationStatus.Unknown or MetaPhoneRegistrationStatus.Pending))
                    {
                        await MarkCustomerActionRequiredAsync(item, "Meta todavía no informa el número como utilizable.", ct);
                        return;
                    }
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.Importing, "READY_FOR_OPERATIONAL_UPSERT", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.RegisteringPhones:
                    if (item.OnboardingMode != WhatsAppEmbeddedOnboardingMode.Standard)
                        throw new InvalidOperationException("Coexistence no admite registro Cloud API.");
                    var registrationAssets = await DiscoverAssetsAsync(item, tokenReference, ct);
                    foreach (var asset in registrationAssets)
                    {
                        if (asset.RegistrationStatus == MetaPhoneRegistrationStatus.Registered)
                            continue;
                        if (asset.RegistrationStatus != MetaPhoneRegistrationStatus.RegistrationRequired)
                        {
                            await MarkCustomerActionRequiredAsync(item, "Meta no informa un estado registrable para el número.", ct);
                            return;
                        }
                        var pinReference = await phonePinVault.GetOrCreateAsync(new WhatsAppVaultSecretContext(
                            item.IdBase, item.IdOnboarding, asset.BusinessId, asset.WabaId, asset.PhoneNumberId,
                            "CLOUD_API_REGISTRATION_PIN", null), ct);
                        await managementClient.RegisterPhoneAsync(asset.PhoneNumberId, pinReference, tokenReference, ct);
                        if (await managementClient.GetPhoneRegistrationStatusAsync(asset.PhoneNumberId, tokenReference, ct) != MetaPhoneRegistrationStatus.Registered)
                            throw new MetaWhatsAppManagementException("META_PHONE_NOT_REGISTERED", true, false, "Meta todavía no confirmó el registro del número.");
                    }
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.Importing, "READY_FOR_OPERATIONAL_UPSERT", ct);
                    break;

                case WhatsAppEmbeddedOnboardingStatus.FailedRetryable:
                    await store.UpdateStatusAsync(item.IdOnboarding, item.Status, WhatsAppEmbeddedOnboardingStatus.Authorized, "RETRYING", ct);
                    break;

                default:
                    throw new InvalidOperationException($"El estado {item.Status} no admite avance manual en esta etapa.");
            }
        }
        catch (MetaWhatsAppManagementException ex)
        {
            var incident = await errorLogger.LogAsync(item.IdOnboarding, item.IdBase, item.CurrentStep, ex.ErrorCode, null, null, item.RetryCount, ct);
            if (ex.RequiresReauthorization)
                await store.MarkActionRequiredAsync(item.IdOnboarding, WhatsAppEmbeddedActionRequiredReason.ReauthorizationRequired, "La autorización de Meta debe renovarse.", incident, ct: ct);
            else if (ex.ErrorCode == "CALLBACK_VERIFICATION_FAILED")
                // Determinístico/config-driven, no un rechazo de Meta: nuestro propio callback no pasó
                // su autoverificación (ver MetaWhatsAppManagementClient.VerifyCallbackAsync). Reintentar
                // no lo resuelve solo -- siempre va a volver a fallar igual hasta que un administrador
                // corrija la configuración del servidor. Mismo tratamiento (ACTION_REQUIRED, sin
                // consumir reintento, NextAttemptUtc limpio) que WhatsAppCallbackRoutingConfigurationException
                // ya recibe en WhatsAppEmbeddedSignupHostedService para el caso estático (config
                // ausente/inválida resuelta ANTES de llamar a Meta) -- éste es el caso dinámico (la
                // config resuelve pero el GET de autoverificación real falla). Incidente
                // Base4271/Base4264, 2026-09: antes caía al "else" genérico y quedaba FAILED_FINAL en
                // el primer intento, sin reintentar ni una vez y sin indicarle a nadie que había que
                // revisar el servidor.
                await store.MarkActionRequiredAsync(item.IdOnboarding, WhatsAppEmbeddedActionRequiredReason.CallbackRoutingConfigurationInvalid,
                    "No se pudo completar la configuración pública de WhatsApp. Un administrador debe revisar la configuración de conexión.",
                    incident, WhatsAppEmbeddedErrorCodes.CallbackRoutingConfigurationInvalid, ct);
            else if (ex.IsTransient && item.RetryCount < _options.MaxRetryCount)
            {
                var now = DateTime.UtcNow;
                var nextAttempt = ex.IsRateLimit
                    ? WhatsAppEmbeddedSignupStateMachine.ScheduleRateLimitRetry(now, item.RetryCount, ex.RetryAfter, ex.EstimatedTimeToRegainAccess)
                    : WhatsAppEmbeddedSignupStateMachine.ScheduleRetry(now, item.RetryCount, _options.RetryInitialDelaySeconds, _options.RetryMaxDelaySeconds);
                await store.MarkRetryableFailureAsync(item.IdOnboarding, ex.ErrorCode, "Meta no pudo completar temporalmente la configuración.", incident, nextAttempt, ct);
            }
            else
                await store.MarkFinalFailureAsync(item.IdOnboarding, ex.ErrorCode, "No se pudo completar la configuración con Meta.", incident, item.CurrentStep, ct);
        }
    }

    /// <summary>
    /// Reintento MANUAL (botón "Reintentar" en la UI). Máximo <see cref="WhatsAppEmbeddedSignupOptions.MaxManualRetryCount"/>
    /// veces -- política UX explícita, auditada sobre el RetryCount que YA existe en el dominio (lo
    /// incrementa también el worker automático para fallas transitorias, ver ProcessNextStepAsync) --
    /// no es un contador paralelo. El guard real (Estado='FAILED_RETRYABLE' AND RetryCount &lt; máximo)
    /// vive en UN SOLO UPDATE atómico (RetryStartedByUserAsync) -- nunca dos pasos separados, para que
    /// no haya ventana entre "leer el estado" y "escribir el nuevo estado" donde el worker automático
    /// pueda intercalarse.
    /// </summary>
    public async Task RetryAsync(WhatsAppEmbeddedRetryRequest request, CancellationToken ct = default)
    {
        var item = await store.GetAsync(request.IdOnboarding, ct)
            ?? throw new InvalidOperationException("El onboarding no existe.");
        EnsureFeatureEnabled();
        if (item.IdBase != request.IdBase)
            throw new UnauthorizedAccessException("El onboarding no pertenece a esta base.");
        if (!string.Equals(item.UsuarioIniciador.Trim(), request.Usuario.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("El onboarding no pertenece al usuario actual.");

        var retried = await store.RetryStartedByUserAsync(request.IdOnboarding, request.IdBase, _options.MaxManualRetryCount, DateTime.UtcNow, ct);
        if (!retried)
            throw new InvalidOperationException("El onboarding no está disponible para reintentar (se alcanzó el máximo de reintentos, o ya cambió de estado).");
    }

    // Iniciar un onboarding NUEVO: exige elegibilidad administrativa (Enabled + AllowAllTenants o lista).
    private void EnsureCanStart(int idBase)
    {
        if (!_options.Enabled)
            throw new InvalidOperationException("Embedded Signup todavía no está habilitado.");
        if (!_options.CanStartEmbeddedSignup(idBase))
            throw new UnauthorizedAccessException("No se pueden iniciar nuevas conexiones de WhatsApp Embedded Signup para esta base.");
    }

    // Operar sobre un onboarding YA existente (callback, cancelación, avance, retry): sólo exige que
    // la feature esté encendida. No se degrada por AllowedBaseIds/AllowAllTenants a mitad de vuelo.
    private void EnsureFeatureEnabled()
    {
        if (!_options.Enabled)
            throw new InvalidOperationException("Embedded Signup no está habilitado en este proceso.");
    }

    private async Task<IReadOnlyList<AuthorizedWhatsAppAsset>> DiscoverAssetsAsync(WhatsAppEmbeddedOnboardingDto item, WhatsAppCredentialReference tokenReference, CancellationToken ct)
    {
        var result = new List<AuthorizedWhatsAppAsset>();
        IReadOnlyList<MetaAuthorizedBusiness> businesses;
        try
        {
            businesses = await managementClient.DiscoverAuthorizedBusinessesAsync(tokenReference, ct);
        }
        catch (MetaWhatsAppManagementException ex) when (ex.ErrorCode is "100" or "2500")
        {
            businesses = [];
        }
        foreach (var business in businesses)
        {
            var wabas = await managementClient.DiscoverWabasAsync(business.BusinessId, tokenReference, ct);
            foreach (var waba in wabas)
            {
                var phones = await managementClient.DiscoverPhoneNumbersAsync(waba.WabaId, tokenReference, ct);
                result.AddRange(phones.Select(phone => new AuthorizedWhatsAppAsset(
                    business.BusinessId, waba.WabaId, phone.PhoneNumberId, phone.DisplayPhoneNumber, phone.VerifiedName,
                    phone.RegistrationStatus, phone.QualityRating, item.OnboardingMode)));
            }
        }
        if (result.Count == 0 && await credentialVault.GetContextAsync(tokenReference, ct) is { } hint && !string.IsNullOrWhiteSpace(hint.WabaId))
        {
            var phones = await managementClient.DiscoverPhoneNumbersAsync(hint.WabaId, tokenReference, ct);
            result.AddRange(phones.Select(phone => new AuthorizedWhatsAppAsset(
                hint.MetaBusinessId, hint.WabaId, phone.PhoneNumberId, phone.DisplayPhoneNumber, phone.VerifiedName,
                phone.RegistrationStatus, phone.QualityRating, item.OnboardingMode)));
        }
        if (item.ReconnectNumeroId.HasValue)
        {
            result = result.Where(x => x.PhoneNumberId == item.ReconnectPhoneNumberId && x.WabaId == item.ReconnectWabaId).ToList();
            if (result.Count == 0)
                throw new MetaWhatsAppManagementException("RECONNECT_ACCOUNT_MISMATCH", false, false, "Meta no autorizó el mismo WhatsApp que se intenta recuperar.");
        }
        return result.GroupBy(x => x.PhoneNumberId, StringComparer.Ordinal).Select(x => x.First()).ToArray();
    }

    private async Task MarkReauthorizationRequiredAsync(WhatsAppEmbeddedOnboardingDto item, CancellationToken ct)
        => await store.MarkActionRequiredAsync(item.IdOnboarding, WhatsAppEmbeddedActionRequiredReason.ReauthorizationRequired, "La autorización de Meta venció o fue revocada.", string.Empty, ct: ct);

    private async Task MarkCustomerActionRequiredAsync(WhatsAppEmbeddedOnboardingDto item, string summary, CancellationToken ct)
        => await store.MarkActionRequiredAsync(item.IdOnboarding, WhatsAppEmbeddedActionRequiredReason.CustomerActionRequired, summary, string.Empty, ct: ct);

    private async Task MarkOwnershipConflictAsync(WhatsAppEmbeddedOnboardingDto item, WhatsAppEmbeddedActionRequiredReason reason, string errorCode, string? wabaId, string? phoneNumberId, CancellationToken ct)
    {
        var incident = await errorLogger.LogAsync(item.IdOnboarding, item.IdBase, "VALIDATING_OWNERSHIP", errorCode, wabaId, phoneNumberId, item.RetryCount, ct);
        await store.MarkActionRequiredAsync(item.IdOnboarding, reason, "El recurso de WhatsApp ya pertenece a otra base.", incident, ct: ct);
    }

    private sealed class UnsupportedManagementClient : IMetaWhatsAppManagementClient
    {
        private static Task<T> Unsupported<T>() => Task.FromException<T>(new NotSupportedException());
        public Task<IReadOnlyList<MetaAuthorizedBusiness>> DiscoverAuthorizedBusinessesAsync(WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<IReadOnlyList<MetaAuthorizedBusiness>>();
        public Task<IReadOnlyList<MetaWabaAsset>> DiscoverWabasAsync(string businessId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<IReadOnlyList<MetaWabaAsset>>();
        public Task EnsureSystemUserAssignmentAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<object>();
        public Task EnsureWabaSubscriptionAsync(string wabaId, int idBase, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<object>();
        public Task<IReadOnlyList<MetaPhoneAsset>> DiscoverPhoneNumbersAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<IReadOnlyList<MetaPhoneAsset>>();
        public Task<IReadOnlyList<MetaMessageTemplate>> DiscoverTemplatesAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<IReadOnlyList<MetaMessageTemplate>>();
        public Task<MetaPhoneRegistrationStatus> GetPhoneRegistrationStatusAsync(string phoneNumberId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<MetaPhoneRegistrationStatus>();
        public Task RegisterPhoneAsync(string phoneNumberId, WhatsAppPhonePinReference pinReference, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<object>();
        public Task<MetaCustomerPaymentReadiness> GetCustomerPaymentReadinessAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => Unsupported<MetaCustomerPaymentReadiness>();
    }

    private sealed class UnsupportedPhonePinVault : IWhatsAppPhonePinVault
    {
        public Task<WhatsAppPhonePinReference> StoreAsync(WhatsAppVaultSecretContext context, ReadOnlyMemory<char> pin, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ReadOnlyMemory<char>> GetAsync(WhatsAppPhonePinReference reference, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveAsync(WhatsAppPhonePinReference reference, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class UnsupportedOwnershipStore : IWhatsAppAssetOwnershipStore
    {
        private static Task<T> Unsupported<T>() => Task.FromException<T>(new NotSupportedException());
        public Task<WhatsAppAssetOwnershipDecision> ReserveWabaAsync(string wabaId, int idBase, string metaBusinessId, CancellationToken ct = default) => Unsupported<WhatsAppAssetOwnershipDecision>();
        public Task<WhatsAppAssetOwnershipDecision> ReservePhoneAsync(string phoneNumberId, string wabaId, int idBase, CancellationToken ct = default) => Unsupported<WhatsAppAssetOwnershipDecision>();
        public Task<WhatsAppWabaOwnership?> GetWabaOwnershipAsync(string wabaId, CancellationToken ct = default) => Unsupported<WhatsAppWabaOwnership?>();
        public Task<WhatsAppPhoneOwnership?> GetPhoneOwnershipAsync(string phoneNumberId, CancellationToken ct = default) => Unsupported<WhatsAppPhoneOwnership?>();
    }

    private sealed class NullErrorLogger : IWhatsAppEmbeddedSignupErrorLogger
    {
        public Task<string> LogAsync(Guid idOnboarding, int idBase, string step, string errorCode, string? wabaId, string? phoneNumberId, int retryCount, CancellationToken ct = default)
            => Task.FromResult(string.Empty);
    }
}

public static class WhatsAppEmbeddedSignupProgressMapper
{
    private static readonly (string Key, string Label, WhatsAppEmbeddedOnboardingStatus Status)[] Steps =
    [
        ("authorized", "Cuenta autorizada", WhatsAppEmbeddedOnboardingStatus.Authorized),
        ("assets", "Cuenta de WhatsApp encontrada", WhatsAppEmbeddedOnboardingStatus.DiscoveringAssets),
        ("access", "Configurando permisos", WhatsAppEmbeddedOnboardingStatus.ConfiguringAccess),
        ("numbers", "Importando números", WhatsAppEmbeddedOnboardingStatus.Importing),
    ];

    public static WhatsAppEmbeddedStatusView Map(WhatsAppEmbeddedOnboardingDto item)
    {
        var current = item.Status switch
        {
            WhatsAppEmbeddedOnboardingStatus.Authorized => 0,
            WhatsAppEmbeddedOnboardingStatus.DiscoveringAssets or WhatsAppEmbeddedOnboardingStatus.ValidatingOwnership => 1,
            WhatsAppEmbeddedOnboardingStatus.ConfiguringAccess or WhatsAppEmbeddedOnboardingStatus.SubscribingWabas
                or WhatsAppEmbeddedOnboardingStatus.CheckingCustomerPayment or WhatsAppEmbeddedOnboardingStatus.DiscoveringPhones
                or WhatsAppEmbeddedOnboardingStatus.RegisteringPhones => 2,
            WhatsAppEmbeddedOnboardingStatus.Importing => 3,
            WhatsAppEmbeddedOnboardingStatus.Ready => Steps.Length,
            _ => -1
        };
        var terminalReady = item.Status == WhatsAppEmbeddedOnboardingStatus.Ready;
        return new WhatsAppEmbeddedStatusView
        {
            IdOnboarding = item.IdOnboarding,
            Status = item.Status,
            OnboardingMode = item.OnboardingMode,
            ActionRequiredReason = item.ActionRequiredReason,
            Title = terminalReady ? "Listo" : item.Status == WhatsAppEmbeddedOnboardingStatus.Importing ? "Activación en proceso" : "Conectando WhatsApp",
            Message = item.Status switch
            {
                WhatsAppEmbeddedOnboardingStatus.ActionRequired when item.ActionRequiredReason == WhatsAppEmbeddedActionRequiredReason.CustomerPaymentSetupRequired => "Para terminar de activar WhatsApp, agregá un método de pago en tu cuenta de Meta. Los cargos de WhatsApp se pagan directamente a Meta.",
                WhatsAppEmbeddedOnboardingStatus.ActionRequired when !string.IsNullOrWhiteSpace(item.ErrorSummary) => item.ErrorSummary,
                WhatsAppEmbeddedOnboardingStatus.ActionRequired => "Necesitamos que completes un paso en tu cuenta Meta para continuar.",
                WhatsAppEmbeddedOnboardingStatus.FailedRetryable => "No pudimos completar la configuración. Podrás reintentar.",
                WhatsAppEmbeddedOnboardingStatus.FailedFinal => string.IsNullOrWhiteSpace(item.ErrorSummary)
                    ? "No se pudo completar la configuración."
                    : item.ErrorSummary,
                WhatsAppEmbeddedOnboardingStatus.Importing => "Meta está demorando temporalmente la activación. AlfaCore continuará automáticamente en unos minutos. No necesitás hacer nada.",
                WhatsAppEmbeddedOnboardingStatus.Authorized => "Autorización recibida correctamente. La conexión requiere completar las siguientes etapas.",
                WhatsAppEmbeddedOnboardingStatus.Cancelled => "Conexión cancelada. Podés intentarlo nuevamente.",
                WhatsAppEmbeddedOnboardingStatus.Expired => "La autorización no se completó a tiempo.",
                _ => string.Empty
            },
            IncidentId = item.IncidentId,
            Step = item.CurrentStep,
            Progress = Steps.Select((step, index) => new WhatsAppEmbeddedProgressItem(
                step.Key,
                step.Label,
                terminalReady || (current >= 0 && index < current) ? WhatsAppEmbeddedProgressState.Completed
                    : index == current ? WhatsAppEmbeddedProgressState.InProgress
                    : WhatsAppEmbeddedProgressState.Pending)).ToArray()
        };
    }
}
