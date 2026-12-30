using System.Data;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class WhatsAppEmbeddedSignupStore(IConfiguration configuration, IHostEnvironment? environment = null) : IWhatsAppEmbeddedSignupStore
{
    private string ConnectionString => WhatsAppEmbeddedSignupConnection.Resolve(configuration, environment);

    public async Task CreateAsync(WhatsAppEmbeddedOnboardingDto item, CancellationToken ct = default)
    {
        var reconnectColumns = item.ReconnectNumeroId.HasValue ? ", ReconnectNumeroId, ReconnectPhoneNumberId, ReconnectWabaId" : "";
        var reconnectValues = item.ReconnectNumeroId.HasValue ? ", @ReconnectNumeroId, @ReconnectPhoneNumberId, @ReconnectWabaId" : "";
        var sql = $"""
            INSERT INTO dbo.WhatsAppEmbeddedOnboarding
            (IdOnboarding, IdBase, IdCliente, UsuarioIniciador, CorrelationId, StateHash, ModoOnboarding, Estado, PasoActual,
             FechaInicioUtc, FechaExpiracionUtc, FechaModificacionUtc, NextAttemptUtc{reconnectColumns})
            VALUES
            (@IdOnboarding, @IdBase, @IdCliente, @UsuarioIniciador, @CorrelationId, @StateHash, @ModoOnboarding, @Estado, @PasoActual,
             @StartedAtUtc, @ExpiresAtUtc, @ModifiedAtUtc, @NextAttemptUtc{reconnectValues});
            """;
        await using var cn = new SqlConnection(ConnectionString);
        if (item.ReconnectNumeroId.HasValue && !await cn.QuerySingleAsync<bool>(new CommandDefinition(
            "SELECT CAST(CASE WHEN COL_LENGTH('dbo.WhatsAppEmbeddedOnboarding', 'ReconnectWabaId') IS NOT NULL THEN 1 ELSE 0 END AS bit)", cancellationToken: ct)))
            throw new InvalidOperationException("La reconexión de Coexistence requiere ejecutar la actualización central 2026-11-11-001.");
        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            item.IdOnboarding, item.IdBase, item.IdCliente, item.UsuarioIniciador, item.CorrelationId, item.StateHash,
            item.ReconnectNumeroId, item.ReconnectPhoneNumberId, item.ReconnectWabaId,
            ModoOnboarding = ToDb(item.OnboardingMode), Estado = ToDb(item.Status), PasoActual = item.CurrentStep, item.StartedAtUtc, item.ExpiresAtUtc, item.ModifiedAtUtc, item.NextAttemptUtc
        }, cancellationToken: ct));
    }

    public async Task<WhatsAppEmbeddedOnboardingDto?> GetAsync(Guid idOnboarding, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        return await GetInternalAsync(cn, idOnboarding, null, ct);
    }

    public async Task<WhatsAppEmbeddedOnboardingDto?> GetLatestForBaseAsync(int idBase, CancellationToken ct = default)
    {
        const string sql = "SELECT TOP (1) * FROM dbo.WhatsAppEmbeddedOnboarding WHERE IdBase=@IdBase ORDER BY FechaInicioUtc DESC, FechaModificacionUtc DESC";
        await using var cn = new SqlConnection(ConnectionString);
        var row = await cn.QuerySingleOrDefaultAsync<OnboardingRow>(new CommandDefinition(sql, new { IdBase = idBase }, cancellationToken: ct));
        return row?.ToDto();
    }

    public async Task<IReadOnlyList<WhatsAppEmbeddedOnboardingDto>> GetPendingForBaseAsync(int idBase, CancellationToken ct = default)
    {
        const string sql = """
            SELECT *
            FROM dbo.WhatsAppEmbeddedOnboarding
            WHERE IdBase=@IdBase
              AND Estado IN ('AUTHORIZED','DISCOVERING_ASSETS','VALIDATING_OWNERSHIP','CONFIGURING_ACCESS','SUBSCRIBING_WABAS',
                             'CHECKING_CUSTOMER_PAYMENT','DISCOVERING_PHONES','REGISTERING_PHONES','IMPORTING','SYNCING_HISTORY',
                             'SYNCING_CONTACTS','ACTION_REQUIRED','FAILED_RETRYABLE')
            ORDER BY FechaInicioUtc;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var rows = await cn.QueryAsync<OnboardingRow>(new CommandDefinition(sql, new { IdBase = idBase }, cancellationToken: ct));
        return rows.Select(row => row.ToDto()).ToArray();
    }

    public async Task<WhatsAppEmbeddedOnboardingDto?> GetLatestReadyForBaseAsync(int idBase, CancellationToken ct = default)
    {
        const string sql = "SELECT TOP (1) * FROM dbo.WhatsAppEmbeddedOnboarding WHERE IdBase=@IdBase AND Estado='READY' AND PasoActual='READY' ORDER BY FechaModificacionUtc DESC, FechaInicioUtc DESC";
        await using var cn = new SqlConnection(ConnectionString);
        var row = await cn.QuerySingleOrDefaultAsync<OnboardingRow>(new CommandDefinition(sql, new { IdBase = idBase }, cancellationToken: ct));
        return row?.ToDto();
    }

    public async Task<WhatsAppEmbeddedOnboardingDto?> ConsumeStateAsync(string stateHash, int idBase, string usuario, DateTime nowUtc, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding WITH (UPDLOCK, ROWLOCK)
            SET StateConsumedAtUtc = @NowUtc, FechaModificacionUtc = @NowUtc
            OUTPUT INSERTED.IdOnboarding
            WHERE StateHash = @StateHash
              AND UsuarioIniciador = @Usuario
              AND IdBase = @IdBase
              AND StateConsumedAtUtc IS NULL
              AND FechaExpiracionUtc > @NowUtc
              AND Estado = 'STARTED';
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var id = await cn.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(sql, new { StateHash = stateHash, IdBase = idBase, Usuario = usuario, NowUtc = nowUtc }, cancellationToken: ct));
        return id.HasValue ? await GetInternalAsync(cn, id.Value, null, ct) : null;
    }

    public async Task<bool> CancelStartedIfNotConsumedAsync(Guid idOnboarding, int idBase, string expectedStateHash, DateTime nowUtc, CancellationToken ct = default)
    {
        // UN SOLO UPDATE guardado -- nunca dos pasos separados (consumir el state y después cambiar
        // Estado) -- para que no exista ninguna ventana en la que un callback real de autorización,
        // corriendo concurrentemente, pueda intercalarse entre ambos. WITH (UPDLOCK, ROWLOCK) mismo
        // patrón que ConsumeStateAsync: si otra transacción ya tiene la fila bloqueada consumiéndola,
        // ésta espera y después su propio WHERE (StateConsumedAtUtc IS NULL) ya no matchea -- 0 filas,
        // no-op real, nunca una carrera de "quién escribe último gana".
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding WITH (UPDLOCK, ROWLOCK)
            SET Estado = 'CANCELLED', PasoActual = 'CANCELLED', StateConsumedAtUtc = @NowUtc, FechaModificacionUtc = @NowUtc
            WHERE IdOnboarding = @Id
              AND IdBase = @IdBase
              AND StateHash = @StateHash
              AND Estado = 'STARTED'
              AND StateConsumedAtUtc IS NULL
              AND FechaExpiracionUtc > @NowUtc;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var rows = await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = idOnboarding, IdBase = idBase, StateHash = expectedStateHash, NowUtc = nowUtc }, cancellationToken: ct));
        return rows == 1;
    }

    public async Task<bool> RetryStartedByUserAsync(Guid idOnboarding, int idBase, int maxManualRetryCount, DateTime nowUtc, CancellationToken ct = default)
    {
        // UN SOLO UPDATE guardado -- mismo patrón que CancelStartedIfNotConsumedAsync. El WHERE exige
        // Estado='FAILED_RETRYABLE' (nunca reanuda CANCELLED/FAILED_FINAL/READY -- ver
        // WhatsAppEmbeddedSignupStateMachine, esos no son ni siquiera transiciones válidas desde acá) Y
        // RetryCount < @MaxManualRetryCount -- si ya se alcanzó el máximo, o si el worker automático ya
        // movió la fila a otro estado concurrentemente, esto es un no-op (0 filas): la UI debe ofrecer
        // "Volver a conectar con Meta" en vez de reintentar.
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding WITH (UPDLOCK, ROWLOCK)
            SET Estado = 'AUTHORIZED', PasoActual = 'RETRYING', RetryCount = RetryCount + 1, FechaModificacionUtc = @NowUtc
            WHERE IdOnboarding = @Id
              AND IdBase = @IdBase
              AND Estado = 'FAILED_RETRYABLE'
              AND RetryCount < @MaxManualRetryCount;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var rows = await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = idOnboarding, IdBase = idBase, MaxManualRetryCount = maxManualRetryCount, NowUtc = nowUtc }, cancellationToken: ct));
        return rows == 1;
    }

    public async Task<bool> SupersedeFailedForReconnectAsync(Guid idOnboarding, int idBase, DateTime nowUtc, CancellationToken ct = default)
    {
        // UN SOLO UPDATE guardado. Nunca DELETE -- el onboarding queda como historial/evidencia, igual
        // que ya se preserva d23ddd26-393b-4334-a0b9-87b1bb6e2098 (regresión del watchdog). Sólo actúa
        // sobre FAILED_RETRYABLE -- ACTION_REQUIRED tiene su propio mecanismo de cancelación explícita
        // (RequestCancelActionRequiredConfigurationAsync), no se toca acá.
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding WITH (UPDLOCK, ROWLOCK)
            SET Estado = 'FAILED_FINAL', PasoActual = 'SUPERSEDED_BY_RECONNECT',
                ErrorCode = 'SUPERSEDED_BY_RECONNECT', ErrorSummary = 'El usuario inició una nueva conexión con Meta.',
                FechaModificacionUtc = @NowUtc
            WHERE IdOnboarding = @Id
              AND IdBase = @IdBase
              AND Estado = 'FAILED_RETRYABLE';
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var rows = await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = idOnboarding, IdBase = idBase, NowUtc = nowUtc }, cancellationToken: ct));
        return rows == 1;
    }

    public async Task UpdateStatusAsync(Guid id, WhatsAppEmbeddedOnboardingStatus expected, WhatsAppEmbeddedOnboardingStatus next, string step, CancellationToken ct = default)
    {
        WhatsAppEmbeddedSignupStateMachine.EnsureTransition(expected, next);
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding
            SET Estado=@Next, PasoActual=@Step, FechaModificacionUtc=SYSUTCDATETIME()
            WHERE IdOnboarding=@Id AND Estado=@Expected;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var rows = await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, Expected = ToDb(expected), Next = ToDb(next), Step = step }, cancellationToken: ct));
        if (rows != 1) throw new InvalidOperationException("El onboarding cambió concurrentemente o no existe.");
    }

    public async Task MarkAuthorizedAsync(Guid id, string tokenReference, string metaBusinessId, CancellationToken ct = default)
    {
        if (id == Guid.Empty) throw new ArgumentException("El onboarding es obligatorio.", nameof(id));
        var normalizedReference = tokenReference?.Trim() ?? string.Empty;
        if (normalizedReference.Length == 0)
            throw new ArgumentException("La referencia segura es obligatoria para autorizar el onboarding.", nameof(tokenReference));

        WhatsAppEmbeddedSignupStateMachine.EnsureTransition(
            WhatsAppEmbeddedOnboardingStatus.Started,
            WhatsAppEmbeddedOnboardingStatus.Authorized);

        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding
            SET Estado='AUTHORIZED',
                PasoActual='AUTHORIZED',
                TokenReference=@TokenReference,
                MetaBusinessId=@MetaBusinessId,
                FechaModificacionUtc=SYSUTCDATETIME()
            WHERE IdOnboarding=@Id
              AND Estado='STARTED'
              AND StateConsumedAtUtc IS NOT NULL;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var rows = await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            Id = id,
            TokenReference = normalizedReference,
            MetaBusinessId = metaBusinessId?.Trim() ?? string.Empty
        }, cancellationToken: ct));
        if (rows != 1)
            throw new InvalidOperationException("El onboarding no pudo autorizarse de forma atómica.");
    }

    /// <summary>
    /// ACTION_REQUIRED es terminal hasta intervención humana -- nunca debe quedar un NextAttemptUtc
    /// colgado de un MarkRetryableFailureAsync/ScheduleRetryAsync anterior (p. ej. un onboarding que ya
    /// venía FAILED_RETRYABLE con reintentos automáticos programados y ahora falla por un motivo
    /// determinístico como routing). El filtro de ClaimNextInternalAsync ya excluye ACTION_REQUIRED por
    /// Estado, así que esto no cambia la elegibilidad real del worker -- es higiene de datos/auditoría:
    /// un NextAttemptUtc futuro en una fila ACTION_REQUIRED sería engañoso ("todavía va a reintentar
    /// solo" cuando en realidad no).
    /// </summary>
    public Task MarkActionRequiredAsync(Guid id, WhatsAppEmbeddedActionRequiredReason reason, string summary, string incidentId, string errorCode = "", CancellationToken ct = default)
        => UpdateFieldsAsync(id, WhatsAppEmbeddedOnboardingStatus.ActionRequired, "ACTION_REQUIRED", new { ActionRequiredReason = ToDb(reason), ErrorSummary = summary, IncidentId = incidentId, ErrorCode = errorCode, NextAttemptUtc = (DateTime?)null }, ct);

    public Task MarkRetryableFailureAsync(Guid id, string errorCode, string summary, string incidentId, DateTime nextAttemptUtc, CancellationToken ct = default)
        => UpdateFieldsAsync(id, WhatsAppEmbeddedOnboardingStatus.FailedRetryable, "RETRY_SCHEDULED", new { ErrorCode = errorCode, ErrorSummary = summary, IncidentId = incidentId, NextAttemptUtc = nextAttemptUtc, IncrementRetry = true }, ct);

    public Task ScheduleRetryAsync(Guid id, WhatsAppEmbeddedOnboardingStatus resumeStatus, string resumeStep, string errorCode, string summary, string incidentId, DateTime nextAttemptUtc, CancellationToken ct = default)
        => UpdateFieldsAsync(id, resumeStatus, resumeStep, new { ErrorCode = errorCode, ErrorSummary = summary, IncidentId = incidentId, NextAttemptUtc = nextAttemptUtc, IncrementRetry = true }, ct);

    public Task MarkFinalFailureAsync(Guid id, string errorCode, string summary, string incidentId, string? failedStep = null, CancellationToken ct = default)
        => UpdateFieldsAsync(id, WhatsAppEmbeddedOnboardingStatus.FailedFinal,
            string.IsNullOrWhiteSpace(failedStep) ? "FAILED" : failedStep.Trim(),
            new { ErrorCode = errorCode, ErrorSummary = summary, IncidentId = incidentId }, ct);

    public Task MarkReadyAsync(Guid id, CancellationToken ct = default)
        => UpdateFieldsAsync(id, WhatsAppEmbeddedOnboardingStatus.Ready, "READY", new { }, ct);

    public async Task<WhatsAppEmbeddedOnboardingDto?> ClaimNextAsync(string workerId, DateTime nowUtc, DateTime claimExpiresAtUtc, CancellationToken ct = default)
        => await ClaimNextInternalAsync(workerId, null, nowUtc, claimExpiresAtUtc, ct);

    public async Task<WhatsAppEmbeddedOnboardingDto?> ClaimNextForBasesAsync(string workerId, IReadOnlyCollection<int> allowedBaseIds, DateTime nowUtc, DateTime claimExpiresAtUtc, CancellationToken ct = default)
    {
        var bases = allowedBaseIds.Where(idBase => idBase > 0).Distinct().ToArray();
        return bases.Length == 0
            ? null
            : await ClaimNextInternalAsync(workerId, bases, nowUtc, claimExpiresAtUtc, ct);
    }

    private async Task<WhatsAppEmbeddedOnboardingDto?> ClaimNextInternalAsync(string workerId, int[]? allowedBaseIds, DateTime nowUtc, DateTime claimExpiresAtUtc, CancellationToken ct)
    {
        // La conexión puede volver del pool en SERIALIZABLE (WhatsAppSecureVault, WhatsAppAssetOwnershipStore) y ahí READPAST falla.
        const string sql = """
            SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
            ;WITH next_item AS
            (
                SELECT TOP (1) * FROM dbo.WhatsAppEmbeddedOnboarding WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE Estado IN ('AUTHORIZED','DISCOVERING_ASSETS','VALIDATING_OWNERSHIP','CONFIGURING_ACCESS','SUBSCRIBING_WABAS',
                                 'CHECKING_CUSTOMER_PAYMENT','DISCOVERING_PHONES','REGISTERING_PHONES','IMPORTING','SYNCING_HISTORY','SYNCING_CONTACTS','FAILED_RETRYABLE')
                  AND (NextAttemptUtc IS NULL OR NextAttemptUtc <= @NowUtc)
                  AND (ClaimExpiresAtUtc IS NULL OR ClaimExpiresAtUtc <= @NowUtc)
                  AND (@LimitToBases = 0 OR IdBase IN @AllowedBaseIds)
                ORDER BY ISNULL(NextAttemptUtc, FechaModificacionUtc), FechaModificacionUtc
            )
            UPDATE next_item SET ClaimedBy=@WorkerId, ClaimExpiresAtUtc=@ClaimExpiresAtUtc, FechaModificacionUtc=@NowUtc
            OUTPUT INSERTED.IdOnboarding;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var id = await cn.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(sql, new
        {
            WorkerId = workerId,
            NowUtc = nowUtc,
            ClaimExpiresAtUtc = claimExpiresAtUtc,
            LimitToBases = allowedBaseIds is null ? 0 : 1,
            AllowedBaseIds = allowedBaseIds ?? [-1]
        }, cancellationToken: ct));
        return id.HasValue ? await GetInternalAsync(cn, id.Value, null, ct) : null;
    }

    public async Task ReleaseClaimAsync(Guid id, string workerId, DateTime? nextAttemptUtc, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding
            SET ClaimedBy=NULL, ClaimExpiresAtUtc=NULL,
                NextAttemptUtc=CASE WHEN Estado='FAILED_RETRYABLE' THEN COALESCE(@NextAttemptUtc, NextAttemptUtc) ELSE @NextAttemptUtc END,
                FechaModificacionUtc=SYSUTCDATETIME()
            WHERE IdOnboarding=@Id AND ClaimedBy=@WorkerId;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, WorkerId = workerId, NextAttemptUtc = nextAttemptUtc }, cancellationToken: ct));
    }

    public async Task<bool> ExpireStaleStartedAsync(Guid id, int idBase, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding
            SET Estado='EXPIRED', PasoActual='EXPIRED', FechaModificacionUtc=SYSUTCDATETIME()
            WHERE IdOnboarding=@Id AND IdBase=@IdBase AND Estado='STARTED'
              AND StateConsumedAtUtc IS NULL AND FechaExpiracionUtc<=SYSUTCDATETIME();
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var affected = await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, IdBase = idBase }, cancellationToken: ct));
        return affected == 1;
    }

    public async Task<bool> CancelActionRequiredAsync(Guid id, int idBase, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE dbo.WhatsAppEmbeddedOnboarding
            SET Estado='CANCELLED', PasoActual='CANCELLED', FechaModificacionUtc=SYSUTCDATETIME()
            WHERE IdOnboarding=@Id AND IdBase=@IdBase AND Estado='ACTION_REQUIRED';
            """;
        await using var cn = new SqlConnection(ConnectionString);
        var affected = await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, IdBase = idBase }, cancellationToken: ct));
        return affected == 1;
    }

    private async Task UpdateFieldsAsync(Guid id, WhatsAppEmbeddedOnboardingStatus status, string step, object values, CancellationToken ct)
    {
        var data = new DynamicParameters();
        foreach (var property in values.GetType().GetProperties())
        {
            var value = property.GetValue(values);
            // Dapper no puede inferir el DbType de un null sin tipo (perdido por la reflexión) -- sin
            // esto, un UPDATE ... SET NextAttemptUtc=@NextAttemptUtc con @NextAttemptUtc=NULL puede
            // fallar según el proveedor. Sólo aplica cuando el valor es null; el resto de las llamadas
            // (todas con valores no nulos hoy) no cambian.
            data.Add(property.Name, value, value is null && property.PropertyType == typeof(DateTime?) ? DbType.DateTime2 : null);
        }
        data.Add("Id", id); data.Add("Estado", ToDb(status)); data.Add("Paso", step);
        var assignments = new List<string> { "Estado=@Estado", "PasoActual=@Paso", "FechaModificacionUtc=SYSUTCDATETIME()" };
        foreach (var name in data.ParameterNames.Where(x => x is not "Id" and not "Estado" and not "Paso" and not "IncrementRetry")) assignments.Add($"{name}=@{name}");
        if (data.ParameterNames.Contains("IncrementRetry")) assignments.Add("RetryCount=RetryCount+1");
        await using var cn = new SqlConnection(ConnectionString);
        await cn.ExecuteAsync(new CommandDefinition($"UPDATE dbo.WhatsAppEmbeddedOnboarding SET {string.Join(',', assignments)} WHERE IdOnboarding=@Id", data, cancellationToken: ct));
    }

    private static async Task<WhatsAppEmbeddedOnboardingDto?> GetInternalAsync(SqlConnection cn, Guid id, SqlTransaction? tx, CancellationToken ct)
    {
        const string sql = "SELECT * FROM dbo.WhatsAppEmbeddedOnboarding WHERE IdOnboarding=@Id";
        var row = await cn.QuerySingleOrDefaultAsync<OnboardingRow>(new CommandDefinition(sql, new { Id = id }, tx, cancellationToken: ct));
        return row?.ToDto();
    }

    internal static string ToDb(Enum value) => string.Concat(value.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + c : c.ToString())).ToUpperInvariant();

    private sealed class OnboardingRow
    {
        public int? ReconnectNumeroId { get; set; }
        public string ReconnectPhoneNumberId { get; set; } = "";
        public string ReconnectWabaId { get; set; } = "";
        public Guid IdOnboarding { get; set; } public int IdBase { get; set; } public string IdCliente { get; set; } = ""; public string UsuarioIniciador { get; set; } = "";
        public string CorrelationId { get; set; } = ""; public string StateHash { get; set; } = ""; public DateTime? StateConsumedAtUtc { get; set; }
        public string ModoOnboarding { get; set; } = "STANDARD"; public string Estado { get; set; } = ""; public string PasoActual { get; set; } = ""; public string MetaBusinessId { get; set; } = "";
        public DateTime FechaInicioUtc { get; set; } public DateTime FechaExpiracionUtc { get; set; } public DateTime FechaModificacionUtc { get; set; }
        public int RetryCount { get; set; } public DateTime? NextAttemptUtc { get; set; } public string ErrorCode { get; set; } = ""; public string ErrorSummary { get; set; } = "";
        public string IncidentId { get; set; } = ""; public string TokenReference { get; set; } = ""; public string? ActionRequiredReason { get; set; }
        public string ClaimedBy { get; set; } = ""; public DateTime? ClaimExpiresAtUtc { get; set; } public byte[] RowVersion { get; set; } = [];
        public WhatsAppEmbeddedOnboardingDto ToDto() => new()
        {
            IdOnboarding=IdOnboarding, IdBase=IdBase, IdCliente=IdCliente, UsuarioIniciador=UsuarioIniciador, CorrelationId=CorrelationId, StateHash=StateHash,
            ReconnectNumeroId=ReconnectNumeroId, ReconnectPhoneNumberId=ReconnectPhoneNumberId, ReconnectWabaId=ReconnectWabaId,
            StateConsumedAtUtc=StateConsumedAtUtc, OnboardingMode=Enum.Parse<WhatsAppEmbeddedOnboardingMode>(ModoOnboarding.Replace("_", ""), true), Status=Enum.Parse<WhatsAppEmbeddedOnboardingStatus>(Estado.Replace("_", ""), true), CurrentStep=PasoActual,
            MetaBusinessId=MetaBusinessId, StartedAtUtc=FechaInicioUtc, ExpiresAtUtc=FechaExpiracionUtc, ModifiedAtUtc=FechaModificacionUtc, RetryCount=RetryCount,
            NextAttemptUtc=NextAttemptUtc, ErrorCode=ErrorCode, ErrorSummary=ErrorSummary, IncidentId=IncidentId, TokenReference=TokenReference,
            ActionRequiredReason=string.IsNullOrWhiteSpace(ActionRequiredReason)?null:Enum.Parse<WhatsAppEmbeddedActionRequiredReason>(ActionRequiredReason.Replace("_", ""), true),
            ClaimedBy=ClaimedBy, ClaimExpiresAtUtc=ClaimExpiresAtUtc, RowVersion=RowVersion
        };
    }
}
