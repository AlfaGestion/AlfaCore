using AlfaCore.Models;

namespace AlfaCore.Services;

public interface IWhatsAppEmbeddedSignupStore
{
    Task CreateAsync(WhatsAppEmbeddedOnboardingDto onboarding, CancellationToken ct = default);
    Task<WhatsAppEmbeddedOnboardingDto?> GetAsync(Guid idOnboarding, CancellationToken ct = default);
    Task<WhatsAppEmbeddedOnboardingDto?> GetLatestForBaseAsync(int idBase, CancellationToken ct = default);
    Task<IReadOnlyList<WhatsAppEmbeddedOnboardingDto>> GetPendingForBaseAsync(int idBase, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<WhatsAppEmbeddedOnboardingDto>>([]);
    Task<WhatsAppEmbeddedOnboardingDto?> GetLatestReadyForBaseAsync(int idBase, CancellationToken ct = default)
        => Task.FromResult<WhatsAppEmbeddedOnboardingDto?>(null);
    Task<WhatsAppEmbeddedOnboardingDto?> ConsumeStateAsync(string stateHash, int idBase, string usuario, DateTime nowUtc, CancellationToken ct = default);
    Task UpdateStatusAsync(Guid idOnboarding, WhatsAppEmbeddedOnboardingStatus expectedStatus, WhatsAppEmbeddedOnboardingStatus nextStatus, string currentStep, CancellationToken ct = default);

    /// <summary>
    /// Cancelación atómica de un onboarding STARTED en UN SOLO UPDATE guardado -- reemplaza la
    /// secuencia histórica ConsumeStateAsync + UpdateStatusAsync, que dejaba una ventana entre esos
    /// dos pasos donde otra llamada (típicamente el callback real de autorización, corriendo
    /// concurrentemente) podía intercalarse. Sólo cancela si, en el mismo instante:
    /// Estado='STARTED' AND StateConsumedAtUtc IS NULL AND StateHash coincide AND no venció. Si
    /// cualquiera de esas condiciones ya no se cumple -- en particular, si un callback real ya
    /// consumió el state un instante antes -- esto es un no-op silencioso: NUNCA pisa una
    /// autorización que ya está en curso o ya se completó. Devuelve true únicamente si esta llamada
    /// efectivamente canceló la fila.
    /// </summary>
    Task<bool> CancelStartedIfNotConsumedAsync(Guid idOnboarding, int idBase, string expectedStateHash, DateTime nowUtc, CancellationToken ct = default)
        => Task.FromResult(false);

    /// <summary>
    /// Reintento MANUAL disparado por el usuario desde la UI (botón "Reintentar") -- UN SOLO UPDATE
    /// atómico y guardado, mismo patrón que CancelStartedIfNotConsumedAsync: sólo continúa si, en el
    /// mismo instante, Estado='FAILED_RETRYABLE' AND RetryCount &lt; maxManualRetryCount. Si cualquiera
    /// de esas condiciones ya no se cumple (ya se reintentó el máximo de veces, o el estado cambió
    /// concurrentemente -- p. ej. el worker automático ya lo re-procesó), esto es un no-op: devuelve
    /// false y la UI debe ofrecer "Volver a conectar con Meta" en vez de reintentar de nuevo. Reusa el
    /// mismo RetryCount que ya incrementa el worker automático (MarkRetryableFailureAsync) -- no es un
    /// contador paralelo: cuenta "cuántas veces se intentó continuar este onboarding", sin importar si
    /// lo disparó el usuario o el worker.
    /// </summary>
    Task<bool> RetryStartedByUserAsync(Guid idOnboarding, int idBase, int maxManualRetryCount, DateTime nowUtc, CancellationToken ct = default)
        => Task.FromResult(false);

    /// <summary>
    /// El usuario agotó los reintentos manuales y eligió "Volver a conectar con Meta": el onboarding
    /// viejo (FAILED_RETRYABLE) pasa a un estado terminal apropiado (FAILED_FINAL) en vez de quedar
    /// reapareciendo en la lista de conexiones pendientes para siempre. UN SOLO UPDATE atómico y
    /// guardado -- sólo actúa si, en el mismo instante, Estado='FAILED_RETRYABLE'. Nunca hace DELETE:
    /// el onboarding queda como historial/evidencia, igual que ya se preserva d23ddd26-393b-4334-a0b9-87b1bb6e2098.
    /// No toca ownership/Vault/token -- sólo el estado de ESTE onboarding.
    /// </summary>
    Task<bool> SupersedeFailedForReconnectAsync(Guid idOnboarding, int idBase, DateTime nowUtc, CancellationToken ct = default)
        => Task.FromResult(false);

    Task MarkAuthorizedAsync(Guid idOnboarding, string tokenReference, string metaBusinessId, CancellationToken ct = default);
    /// <summary>
    /// <paramref name="errorCode"/> es opcional -- las razones que ya se explican solas por
    /// <paramref name="reason"/> (pago pendiente, reautorización, conflicto de ownership) lo dejan
    /// vacío como siempre. Existe para los casos donde además hay un código de error estable y
    /// consultable (p. ej. CALLBACK_ROUTING_CONFIGURATION_INVALID) que debe quedar en el registro del
    /// onboarding, no sólo en el incidente de auditoría.
    /// </summary>
    Task MarkActionRequiredAsync(Guid idOnboarding, WhatsAppEmbeddedActionRequiredReason reason, string summary, string incidentId, string errorCode = "", CancellationToken ct = default);
    Task MarkRetryableFailureAsync(Guid idOnboarding, string errorCode, string summary, string incidentId, DateTime nextAttemptUtc, CancellationToken ct = default);
    Task ScheduleRetryAsync(Guid idOnboarding, WhatsAppEmbeddedOnboardingStatus resumeStatus, string resumeStep, string errorCode, string summary, string incidentId, DateTime nextAttemptUtc, CancellationToken ct = default)
        => MarkRetryableFailureAsync(idOnboarding, errorCode, summary, incidentId, nextAttemptUtc, ct);
    /// <summary>
    /// <paramref name="failedStep"/> es el último paso real alcanzado (p. ej. "SUBSCRIBING_WABAS") para
    /// que la UI pueda mostrarlo. Si se omite, se conserva el comportamiento histórico (PasoActual="FAILED").
    /// </summary>
    Task MarkFinalFailureAsync(Guid idOnboarding, string errorCode, string summary, string incidentId, string? failedStep = null, CancellationToken ct = default);
    Task MarkReadyAsync(Guid idOnboarding, CancellationToken ct = default);
    Task<WhatsAppEmbeddedOnboardingDto?> ClaimNextAsync(string workerId, DateTime nowUtc, DateTime claimExpiresAtUtc, CancellationToken ct = default);
    Task<WhatsAppEmbeddedOnboardingDto?> ClaimNextForBasesAsync(string workerId, IReadOnlyCollection<int> allowedBaseIds, DateTime nowUtc, DateTime claimExpiresAtUtc, CancellationToken ct = default)
        => ClaimNextAsync(workerId, nowUtc, claimExpiresAtUtc, ct);
    Task ReleaseClaimAsync(Guid idOnboarding, string workerId, DateTime? nextAttemptUtc, CancellationToken ct = default);

    /// <summary>
    /// Transición de dominio automática STARTED → EXPIRED, distinta de HandleCancellationAsync
    /// (no requiere state/usuario). Atómica: sólo afecta la fila si TODAS se cumplen:
    /// Estado == STARTED, StateConsumedAtUtc IS NULL, FechaExpiracionUtc &lt;= ahora, IdBase coincide.
    /// Devuelve true únicamente si esta llamada efectivamente realizó la transición.
    /// </summary>
    Task<bool> ExpireStaleStartedAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
        => Task.FromResult(false);

    /// <summary>
    /// Salida segura de UX para abandonar una configuración incompleta atascada en ACTION_REQUIRED
    /// (p. ej. la elección de modo de onboarding fue incorrecta y no hay forma de continuar). Distinta
    /// de HandleCancellationAsync (que exige state/usuario/StateHash de un STARTED activo). Atómica:
    /// sólo afecta la fila si IdOnboarding + IdBase + Estado=ACTION_REQUIRED coinciden exactamente
    /// (nunca cancela onboardings de otra Base). Nunca toca ownership/Vault/Meta/subscribed_apps/
    /// callback -- sólo cambia Estado/PasoActual de la fila, que queda preservada como historial.
    /// Devuelve true únicamente si esta llamada efectivamente realizó la transición.
    /// </summary>
    Task<bool> CancelActionRequiredAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
        => Task.FromResult(false);
}

public interface IWhatsAppAssetOwnershipStore
{
    Task<bool> IsSchemaAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);
    Task<WhatsAppAssetOwnershipDecision> ReserveWabaAsync(string wabaId, int idBase, string metaBusinessId, CancellationToken ct = default);
    Task<WhatsAppAssetOwnershipDecision> ReservePhoneAsync(string phoneNumberId, string wabaId, int idBase, CancellationToken ct = default);
    Task<WhatsAppWabaOwnership?> GetWabaOwnershipAsync(string wabaId, CancellationToken ct = default);
    Task<WhatsAppPhoneOwnership?> GetPhoneOwnershipAsync(string phoneNumberId, CancellationToken ct = default);

    /// <summary>
    /// ¿La base tiene "footprint" Embedded Signup en el central: ownership de WABA/phone o un
    /// onboarding no terminal? Read-only. Se usa para decidir fail-closed vs legacy passthrough
    /// cuando llega un webhook para un phone_number_id sin ownership.
    /// </summary>
    Task<bool> HasEmbeddedSignupFootprintAsync(int idBase, CancellationToken ct = default) => Task.FromResult(false);

    /// <summary>
    /// Repara (NUNCA sobrescribe) un WhatsAppWabaOwnership.MetaBusinessId vacío una vez que algo (hoy:
    /// WhatsAppPortfolioResolutionService, después de un GET /{wabaId}?fields=owner_business_info
    /// exitoso) lo resolvió -- "ownership central incompleto" (WabaId conocido, MetaBusinessId vacío)
    /// es un estado real que puede quedar así para siempre si nadie lo completa; sin esto, cada tenant
    /// reencontraría el mismo dato para siempre en vez de que el central quede como fuente autoritativa.
    /// Atómico (WITH (UPDLOCK, HOLDLOCK), misma guardia que ReserveWabaAsync): WabaId + IdBase deben
    /// coincidir con el ownership ya reservado. Si el MetaBusinessId actual ya es exactamente el mismo
    /// valor, no-op idempotente. Si ya tiene OTRO valor no vacío, fail-closed -- nunca se pisa: eso
    /// sería una inconsistencia real que hay que investigar, no resolver a ciegas sobrescribiendo.
    /// </summary>
    Task<WhatsAppWabaMetaBusinessRepairResult> TryRepairWabaMetaBusinessIdAsync(string wabaId, int idBase, string resolvedMetaBusinessId, CancellationToken ct = default)
        => Task.FromResult(WhatsAppWabaMetaBusinessRepairResult.NotFound);
}

public enum WhatsAppWabaMetaBusinessRepairResult
{
    /// <summary>Estaba vacío, ahora quedó con el valor resuelto.</summary>
    Repaired,
    /// <summary>Ya tenía exactamente ese valor -- no se tocó nada, pero no es un error.</summary>
    AlreadyMatches,
    /// <summary>Ya tenía un valor NO vacío y DISTINTO -- fail closed, no se tocó nada.</summary>
    Conflict,
    /// <summary>No hay ownership para ese WabaId+IdBase -- nada que reparar.</summary>
    NotFound,
}

public interface IWhatsAppEmbeddedSignupStateProtector
{
    (string State, string Hash) Create();
    string Hash(string state);
}

public interface IWhatsAppEmbeddedSignupOrchestrator
{
    Task<WhatsAppEmbeddedStartResult> StartAsync(WhatsAppEmbeddedStartRequest request, CancellationToken ct = default);
    Task HandleAuthorizationCallbackAsync(WhatsAppEmbeddedAuthorizationCallback callback, CancellationToken ct = default);
    Task HandleCancellationAsync(Guid idOnboarding, int idBase, string state, string usuario, CancellationToken ct = default);
    Task<WhatsAppEmbeddedStatusView?> GetStatusAsync(Guid idOnboarding, CancellationToken ct = default);
    Task<WhatsAppEmbeddedStatusView?> GetLatestStatusForBaseAsync(int idBase, CancellationToken ct = default);
    Task ProcessNextStepAsync(Guid idOnboarding, CancellationToken ct = default);
    Task RetryAsync(WhatsAppEmbeddedRetryRequest request, CancellationToken ct = default);

    /// <summary>
    /// "Cancelar configuración": abandona explícitamente una configuración incompleta atascada en
    /// ACTION_REQUIRED para esa Base (p. ej. el modo de onboarding elegido fue incorrecto). Nunca
    /// toca ownership/Vault/Meta -- sólo transiciona el onboarding a CANCELLED, preservado como
    /// historial, para que la Base pueda iniciar una configuración nueva. Devuelve true únicamente si
    /// efectivamente canceló la fila esperada (IdOnboarding + IdBase + Estado=ACTION_REQUIRED).
    /// </summary>
    Task<bool> CancelActionRequiredConfigurationAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
        => Task.FromResult(false);

    /// <summary>
    /// "Cancelar" desde el cartel "Configuración en curso": abandona un onboarding STARTED cuya
    /// ventana de Meta se cerró, se minimizó o terminó en "cancel" sin avisarle a AlfaCore (si no,
    /// la base queda bloqueada hasta que vence a los 30 minutos). Sólo cancela si Meta todavía NO
    /// autorizó (mismo UPDATE atómico que HandleCancellationAsync): nunca pisa una autorización en
    /// curso ni toca ownership/Vault/Meta. Devuelve true si la base quedó liberada.
    /// </summary>
    Task<bool> CancelStartedConfigurationAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
        => Task.FromResult(false);

    /// <summary>
    /// "Volver a conectar con Meta" después de agotar los reintentos manuales: el onboarding viejo
    /// (FAILED_RETRYABLE) pasa a FAILED_FINAL -- preservado como historial, nunca DELETE -- para que
    /// deje de aparecer en la lista de conexiones pendientes. NO inicia el Embedded Signup nuevo: eso
    /// sigue siendo responsabilidad de StartAsync, llamado por separado (mismo flujo ya usado para
    /// "Conectar WhatsApp"/"Conectar otro WhatsApp" -- no se duplica esa lógica acá). Devuelve true
    /// únicamente si efectivamente superó la fila esperada (IdOnboarding + IdBase + Estado=FAILED_RETRYABLE).
    /// </summary>
    Task<bool> SupersedeForReconnectAsync(Guid idOnboarding, int idBase, CancellationToken ct = default)
        => Task.FromResult(false);
}

public interface IMetaOAuthClient
{
    Task<MetaTokenExchangeResult> ExchangeCodeAsync(string authorizationCode, WhatsAppVaultSecretContext vaultContext, CancellationToken ct = default);
    Task<MetaTokenInspectionResult> InspectTokenAsync(WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
}

public interface IMetaWhatsAppManagementClient
{
    Task<IReadOnlyList<MetaAuthorizedBusiness>> DiscoverAuthorizedBusinessesAsync(WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task<IReadOnlyList<MetaWabaAsset>> DiscoverWabasAsync(string businessId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task EnsureSystemUserAssignmentAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task EnsureWabaSubscriptionAsync(string wabaId, int idBase, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task<IReadOnlyList<MetaPhoneAsset>> DiscoverPhoneNumbersAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task<IReadOnlyList<MetaMessageTemplate>> DiscoverTemplatesAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task<IReadOnlyList<MetaMessageTemplate>> DiscoverTemplatesAsync(string wabaId, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite consultar plantillas con credencial runtime.");
    Task<MetaPhoneRegistrationStatus> GetPhoneRegistrationStatusAsync(string phoneNumberId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task RegisterPhoneAsync(string phoneNumberId, WhatsAppPhonePinReference pinReference, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);
    Task<MetaCustomerPaymentReadiness> GetCustomerPaymentReadinessAsync(string wabaId, WhatsAppCredentialReference tokenReference, CancellationToken ct = default);

    /// <summary>
    /// GET /{wabaId}?fields=primary_funding_id: id del método de pago de la WABA en Meta, o null si no
    /// tiene. Sólo informativo (pantalla de uso de mensajes); no participa del alta de WhatsApp.
    /// </summary>
    Task<string?> GetWabaPrimaryFundingIdAsync(string wabaId, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite consultar el método de pago.");

    /// <summary>GET /{phoneNumberId}: nombre visible, su revisión en Meta y si el número también se usa en la app del celular.</summary>
    Task<WhatsAppPerfilNumeroDto> GetPhoneProfileInfoAsync(string phoneNumberId, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite el perfil de WhatsApp.");

    /// <summary>GET /{phoneNumberId}/whatsapp_business_profile: perfil que ven los clientes.</summary>
    Task<WhatsAppPerfilDto> GetBusinessProfileAsync(string phoneNumberId, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite el perfil de WhatsApp.");

    /// <summary>POST /{phoneNumberId}/whatsapp_business_profile con los campos indicados (nombres de Meta).</summary>
    Task UpdateBusinessProfileAsync(string phoneNumberId, IReadOnlyDictionary<string, object> campos, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite el perfil de WhatsApp.");

    /// <summary>Sube un archivo a Meta y devuelve su identificador (handle).</summary>
    Task<string> UploadFileAsync(byte[] bytes, string fileName, string fileType, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite subir archivos.");

    /// <summary>
    /// POST /{phoneNumberId}/smb_app_data { messaging_product:"whatsapp", sync_type:"history"|"smb_app_state_sync" }.
    /// Sólo soporta esos dos sync_type. Nunca expone token/PIN/AppSecret -- únicamente captura request_id
    /// (best effort: si Meta no lo devuelve, RequestId queda vacío pero la llamada no se considera fallida).
    /// Sin implementación por defecto: los fakes de test que no la necesitan no compilan silenciosamente mal --
    /// deben optar explícitamente por NotSupportedException si no la usan.
    /// </summary>
    Task<MetaSmbAppDataSyncResult> RequestSmbAppDataSyncAsync(string phoneNumberId, WhatsAppCoexistenceSyncType syncType, WhatsAppCredentialReference tokenReference, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite smb_app_data.");

    /// <summary>
    /// GET /{businessId}?fields=name -- resuelve el nombre de un Portfolio/Business ya conocido (por
    /// MetaBusinessId) para un número YA conectado, fuera de un onboarding activo. A propósito toma el
    /// access token crudo (de <see cref="WhatsAppRuntimeCredential"/>, el mismo usado para enviar
    /// mensajes) en vez de un <see cref="WhatsAppCredentialReference"/> de Vault de onboarding -- ese
    /// Vault sólo tiene contexto vigente durante/poco después de un onboarding, no años después para un
    /// número que ya quedó operativo. Nunca se llama por render: sólo cuando
    /// WhatsAppPortfolioResolutionThrottle.TryReserveResolutionAttemptAsync reserva el intento.
    /// </summary>
    Task<string?> GetBusinessNameAsync(string businessId, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite consultar el nombre de un business por id.");

    /// <summary>
    /// GET /{wabaId}?fields=owner_business_info -- resuelve qué Business/Portfolio es dueño de una WABA
    /// ya conocida SIN ownership central (típicamente un número agregado manualmente por Phone Number ID,
    /// cuya única credencial es la legacy: ConversacionWhatsAppConfigDto.BusinessAccountId + AccessToken).
    /// "Manual" no es sinónimo de "sin forma de resolver Portfolio": si el token legacy tiene permiso de
    /// leer la WABA, esto alcanza sin ninguna otra integración. Mismo criterio que GetBusinessNameAsync:
    /// token crudo, nunca Vault de onboarding, nunca por render (ver WhatsAppPortfolioResolutionService).
    /// </summary>
    Task<string?> GetWabaOwningBusinessIdAsync(string wabaId, string accessToken, string graphVersion, CancellationToken ct = default)
        => throw new NotSupportedException("Este cliente de administración de Meta no admite consultar el business dueño de una WABA.");
}

public sealed record MetaTokenExchangeResult(WhatsAppCredentialReference TokenReference, DateTime? ExpiresAtUtc);
public sealed record MetaTokenInspectionResult(bool IsValid, DateTime? ExpiresAtUtc, IReadOnlyList<string> GrantedScopes);
public sealed record MetaAuthorizedBusiness(string BusinessId, string Name);
public sealed record MetaWabaAsset(string WabaId, string BusinessId, string Name);
public sealed record MetaPhoneAsset(string PhoneNumberId, string WabaId, string DisplayPhoneNumber, string VerifiedName, string Status, string QualityRating, MetaPhoneRegistrationStatus RegistrationStatus, bool IsOnBizApp = false);
public sealed record MetaMessageTemplate(
    string Id,
    string Name,
    string Language,
    string Status,
    string Category,
    string HeaderText,
    string BodyText,
    string FooterText,
    string ComponentsJson = "");
public sealed record WhatsAppWabaRoutingConfiguration(string CallbackUrl, string VerifyToken);
public interface IWhatsAppWabaRoutingProvider
{
    Task<WhatsAppWabaRoutingConfiguration> GetAsync(int idBase, CancellationToken ct = default);
}
public enum MetaCustomerPaymentReadiness { Unknown, Ready, CustomerActionRequired }

public sealed class WhatsAppCallbackRoutingConfigurationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public string ErrorCode => WhatsAppEmbeddedErrorCodes.CallbackRoutingConfigurationInvalid;
}

public sealed class MetaWhatsAppManagementException(
    string errorCode,
    bool isTransient,
    bool requiresReauthorization,
    string message,
    Exception? innerException = null,
    string? errorSubcode = null,
    int? httpStatusCode = null,
    TimeSpan? retryAfter = null,
    bool hasBusinessUseCaseUsage = false,
    TimeSpan? estimatedTimeToRegainAccess = null,
    string? errorType = null,
    string? metaErrorMessage = null) : Exception(message, innerException)
{
    public string ErrorCode { get; } = errorCode;
    public bool IsTransient { get; } = isTransient;
    public bool RequiresReauthorization { get; } = requiresReauthorization;
    public string? ErrorSubcode { get; } = errorSubcode;
    public int? HttpStatusCode { get; } = httpStatusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;
    public bool HasBusinessUseCaseUsage { get; } = hasBusinessUseCaseUsage;
    public TimeSpan? EstimatedTimeToRegainAccess { get; } = estimatedTimeToRegainAccess;
    /// <summary>error.type de Graph (p. ej. "OAuthException"). Null si no vino un error HTTP real de Meta.</summary>
    public string? ErrorType { get; } = errorType;
    /// <summary>error.message de Graph, sanitizado (sin caracteres de control, truncado a 300). Nunca un token.</summary>
    public string? MetaErrorMessage { get; } = metaErrorMessage;
    public bool IsRateLimit => ErrorCode is "80008";
}

public interface IWhatsAppCredentialVault
{
    Task<WhatsAppCredentialReference> StoreAsync(WhatsAppVaultSecretContext context, ReadOnlyMemory<char> secret, CancellationToken ct = default);
    Task<ReadOnlyMemory<char>> GetAsync(WhatsAppCredentialReference reference, CancellationToken ct = default);
    Task<WhatsAppVaultSecretContext?> GetContextAsync(WhatsAppCredentialReference reference, CancellationToken ct = default) => Task.FromResult<WhatsAppVaultSecretContext?>(null);
    Task<WhatsAppCredentialReference?> FindActiveCredentialAsync(int idBase, string wabaId, string phoneNumberId, CancellationToken ct = default)
        => Task.FromResult<WhatsAppCredentialReference?>(null);
    Task RemoveAsync(WhatsAppCredentialReference reference, CancellationToken ct = default);
}

public interface IWhatsAppWebhookTenantGuard
{
    Task ValidateAsync(int currentBaseId, IEnumerable<string> phoneNumberIds, CancellationToken ct = default);
}

public interface IWhatsAppRuntimeCredentialResolver
{
    Task<WhatsAppRuntimeCredential> ResolveAsync(int idBase, int? idNumero, string phoneNumberId, ConversacionWhatsAppConfigDto legacyConfig, CancellationToken ct = default);
    Task<WhatsAppRuntimeCredential> ResolveForSendAsync(int idBase, int? idNumero, string phoneNumberId, ConversacionWhatsAppConfigDto legacyConfig, CancellationToken ct = default)
        => ResolveAsync(idBase, idNumero, phoneNumberId, legacyConfig, ct);
}

public enum WhatsAppRuntimeCredentialOrigin { Legacy, EmbeddedSignup }
public sealed record WhatsAppRuntimeCredential(string WabaId, string PhoneNumberId, string GraphVersion, string AccessToken,
    WhatsAppRuntimeCredentialOrigin Origin, WhatsAppCredentialReference? CredentialReference = null)
{
    public string? MessagingAccountId { get; init; }
}

public interface IWhatsAppPhonePinVault
{
    Task<WhatsAppPhonePinReference> GetOrCreateAsync(WhatsAppVaultSecretContext context, CancellationToken ct = default)
        => Task.FromException<WhatsAppPhonePinReference>(new NotSupportedException("El vault no implementa creación idempotente de PIN."));
    Task<WhatsAppPhonePinReference> StoreAsync(WhatsAppVaultSecretContext context, ReadOnlyMemory<char> pin, CancellationToken ct = default);
    Task<ReadOnlyMemory<char>> GetAsync(WhatsAppPhonePinReference reference, CancellationToken ct = default);
    Task RemoveAsync(WhatsAppPhonePinReference reference, CancellationToken ct = default);
}

public interface IWhatsAppEmbeddedSignupErrorLogger
{
    Task<string> LogAsync(Guid idOnboarding, int idBase, string step, string errorCode, string? wabaId, string? phoneNumberId, int retryCount, CancellationToken ct = default);
}

public interface IWhatsAppEmbeddedOperationalImportService
{
    Task<WhatsAppEmbeddedOperationalImportResult> CompleteForBaseAsync(Guid idOnboarding, int activeBaseId, CancellationToken ct = default);
}

/// <summary>
/// Tracking central y durable, por (IdBase, PhoneNumberId, SyncType), de las solicitudes one-shot de
/// sync inicial de Coexistence (history / smb_app_state_sync). La garantía "no repetir un one-shot ya
/// aceptado por Meta" vive en <see cref="TryReserveAsync"/>: sólo la llamada que efectivamente inserta
/// la fila puede disparar el POST a Meta -- cualquier reintento posterior (reinicio de IIS, worker,
/// replay de webhook, re-procesamiento) encuentra la fila ya existente y no hace nada.
/// </summary>
public interface IWhatsAppCoexistenceSyncStore
{
    /// <summary>
    /// Inserta atómicamente la fila si TODAVÍA NO existe para (IdBase, IdOnboarding, PhoneNumberId,
    /// SyncType) -- el one-shot es POR INTENTO DE ONBOARDING, no para siempre por número: Meta permite
    /// un nuevo history sync después de un offboard real + nuevo consentimiento en un onboarding
    /// posterior sobre el mismo número. Devuelve true únicamente si esta llamada insertó la fila (es
    /// decir: es la única autorizada a proceder con el POST a Meta). <paramref name="initialStatus"/>
    /// es Pending (se va a pedir ahora) o Expired (la ventana de 24h ya venció -- se registra sin
    /// llamar nunca a Meta). Las filas de onboardings anteriores para el mismo número NUNCA se tocan
    /// ni se eliminan -- quedan como historial.
    /// </summary>
    Task<bool> TryReserveAsync(int idBase, string phoneNumberId, Guid idOnboarding, WhatsAppCoexistenceSyncType syncType,
        WhatsAppCoexistenceSyncStatus initialStatus, DateTime nowUtc, CancellationToken ct = default);

    Task MarkRequestedAsync(int idBase, string phoneNumberId, Guid idOnboarding, WhatsAppCoexistenceSyncType syncType, string requestId, DateTime requestedAtUtc, CancellationToken ct = default);
    Task MarkFailedAsync(int idBase, string phoneNumberId, Guid idOnboarding, WhatsAppCoexistenceSyncType syncType, string errorCode, string errorSummary, CancellationToken ct = default);

    /// <summary>
    /// Webhook: primer chunk de historial recibido. Meta NO manda un id de onboarding en el webhook,
    /// así que esto actualiza la fila MÁS RECIENTE (mayor FechaAltaUtc) para (IdBase, PhoneNumberId,
    /// SyncType) -- es decir, la del intento de onboarding vigente. Guardado: sólo avanza desde
    /// Pending/Requested de esa fila más reciente (nunca regresa desde un estado terminal, y nunca
    /// toca filas de onboardings anteriores).
    /// </summary>
    Task MarkInProgressAsync(int idBase, string phoneNumberId, WhatsAppCoexistenceSyncType syncType, CancellationToken ct = default);

    /// <summary>Webhook: history_context.status=complete, o primera entrega de smb_app_state_sync. Misma semántica "fila más reciente" que <see cref="MarkInProgressAsync"/>; sólo avanza desde un estado no terminal (Completed→Completed es no-op, nunca regresa).</summary>
    Task MarkCompletedAsync(int idBase, string phoneNumberId, WhatsAppCoexistenceSyncType syncType, DateTime completedAtUtc, CancellationToken ct = default);

    /// <summary>Webhook: error code=2593109 (el negocio rechazó compartir historial desde la app). Misma semántica "fila más reciente" que <see cref="MarkInProgressAsync"/>; sólo desde un estado no terminal.</summary>
    Task MarkDeclinedAsync(int idBase, string phoneNumberId, WhatsAppCoexistenceSyncType syncType, string errorCode, CancellationToken ct = default);

    /// <summary>Fila exacta de un intento de onboarding puntual.</summary>
    Task<WhatsAppCoexistenceSyncDto?> GetAsync(int idBase, string phoneNumberId, Guid idOnboarding, WhatsAppCoexistenceSyncType syncType, CancellationToken ct = default);

    /// <summary>Historial COMPLETO (todos los onboardings) de la base -- nunca se borra nada. Para "estado actual" de un número, el llamador debe quedarse con la fila de mayor CreatedAtUtc por (PhoneNumberId, SyncType).</summary>
    Task<IReadOnlyList<WhatsAppCoexistenceSyncDto>> GetForBaseAsync(int idBase, CancellationToken ct = default);
}

/// <summary>
/// Dispara los sync iniciales (contactos primero, historial después -- independientes entre sí) de un
/// onboarding Coexistence que acaba de llegar a READY. Nunca bloquea ni revierte READY: cualquier
/// fallo (POST a Meta, ventana vencida, persistencia) se registra en <see cref="IWhatsAppCoexistenceSyncStore"/>
/// y se swallow-ea -- el número queda operativo igual.
/// </summary>
public interface IWhatsAppCoexistenceSyncTrigger
{
    Task TriggerInitialSyncsAsync(
        WhatsAppEmbeddedOnboardingDto onboarding,
        IReadOnlyList<WhatsAppCoexistencePhoneCandidate> phones,
        WhatsAppCredentialReference tokenReference,
        CancellationToken ct = default);
}
