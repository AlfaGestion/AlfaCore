using AlfaCore.Configuration;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace AlfaCore.Tests;

public sealed class WhatsAppEmbeddedSignupSqlIntegrationTests
{
    private static string ConnectionString => Environment.GetEnvironmentVariable(SqlIntegrationFactAttribute.EnvironmentVariable)!;
    private static IConfiguration Configuration => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AlfaCentral"] = ConnectionString,
            ["WhatsAppEmbeddedSignup:UseApplicationCentralConnection"] = "true"
        })
        .Build();

    [SqlIntegrationFact]
    public async Task Ownership_IsIdempotentCrossTenantSafeAndConcurrent()
    {
        var store = new WhatsAppAssetOwnershipStore(Configuration);
        var (baseA, baseB) = await GetTwoBaseIdsAsync();
        var suffix = DateTime.UtcNow.Ticks.ToString()[^14..];
        var waba = "99991" + suffix;
        var phone = "99992" + suffix;
        var concurrentWaba = "99993" + suffix;
        try
        {
            var first = await store.ReserveWabaAsync(waba, baseA, "9999001");
            Assert.Equal(WhatsAppAssetOwnershipResult.Reserved, first.Result);
            Assert.Equal(WhatsAppAssetOwnershipResult.AlreadyOwnedByBase, (await store.ReserveWabaAsync(waba, baseA, "9999001")).Result);
            Assert.Equal(WhatsAppAssetOwnershipResult.Conflict, (await store.ReserveWabaAsync(waba, baseB, "9999002")).Result);

            var concurrentWabas = await Task.WhenAll(
                store.ReserveWabaAsync(concurrentWaba, baseA, "9999001"),
                store.ReserveWabaAsync(concurrentWaba, baseB, "9999002"));
            Assert.Single(concurrentWabas, x => x.Result == WhatsAppAssetOwnershipResult.Reserved);
            Assert.Single(concurrentWabas, x => x.Result == WhatsAppAssetOwnershipResult.Conflict);

            var concurrentPhones = await Task.WhenAll(
                store.ReservePhoneAsync(phone, waba, baseA),
                store.ReservePhoneAsync(phone, waba, baseB));
            Assert.Single(concurrentPhones, x => x.Result == WhatsAppAssetOwnershipResult.Reserved);
            Assert.Single(concurrentPhones, x => x.Result == WhatsAppAssetOwnershipResult.Conflict);
        }
        finally
        {
            await CleanupOwnershipAsync([phone], [waba, concurrentWaba]);
        }
    }

    [SqlIntegrationFact]
    public async Task State_IsBoundExpiredAndSingleUseInSql()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        var (baseA, baseB) = await GetTwoBaseIdsAsync();
        var now = DateTime.UtcNow;
        var item = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
        item.OnboardingMode = WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence;
        var expired = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddSeconds(-1));
        try
        {
            await store.CreateAsync(item);
            Assert.Equal(WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence, (await store.GetAsync(item.IdOnboarding))?.OnboardingMode);
            Assert.Null(await store.ConsumeStateAsync(item.StateHash, baseA, "otro", now));
            Assert.Null(await store.ConsumeStateAsync(item.StateHash, baseB, item.UsuarioIniciador, now));
            Assert.NotNull(await store.ConsumeStateAsync(item.StateHash, baseA, item.UsuarioIniciador, now));
            Assert.Null(await store.ConsumeStateAsync(item.StateHash, baseA, item.UsuarioIniciador, now));

            await store.CreateAsync(expired);
            Assert.Null(await store.ConsumeStateAsync(expired.StateHash, baseA, expired.UsuarioIniciador, now));
        }
        finally
        {
            await CleanupOnboardingsAsync([item.IdOnboarding, expired.IdOnboarding]);
        }
    }

    [SqlIntegrationFact]
    public async Task CancelStartedIfNotConsumed_NeverWinsAgainstAnAlreadyConsumedState()
    {
        // Regresión real Base4264 (2026-09-14, IdOnboarding d23ddd26-393b-4334-a0b9-87b1bb6e2098): un
        // watchdog visual de 90s en el browser llamaba a la cancelación en el servidor, que consumía
        // el StateHash en un paso separado de UpdateStatusAsync -- si un callback real de autorización
        // llegaba justo en ese mismo instante, ambos caminos competían por el mismo StateHash de un
        // solo uso y cualquiera podía ganar. CancelStartedIfNotConsumedAsync es ahora UN SOLO UPDATE
        // atómico: acá se prueba explícitamente que, sin importar el orden real de llegada a SQL, una
        // cancelación NUNCA puede pisar un state que ConsumeStateAsync ya haya consumido.
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        var (baseA, _) = await GetTwoBaseIdsAsync();
        var now = DateTime.UtcNow;
        var authorizedFirst = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
        var cancelFirst = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
        try
        {
            await store.CreateAsync(authorizedFirst);
            await store.CreateAsync(cancelFirst);

            // Orden 1: el callback real (ConsumeStateAsync) llega primero -- la cancelación posterior
            // sobre el mismo state debe ser un no-op silencioso (false), nunca CANCELLED.
            Assert.NotNull(await store.ConsumeStateAsync(authorizedFirst.StateHash, baseA, authorizedFirst.UsuarioIniciador, now));
            var cancelAfterConsume = await store.CancelStartedIfNotConsumedAsync(authorizedFirst.IdOnboarding, baseA, authorizedFirst.StateHash, now.AddSeconds(1));
            Assert.False(cancelAfterConsume);
            Assert.Equal(WhatsAppEmbeddedOnboardingStatus.Started, (await store.GetAsync(authorizedFirst.IdOnboarding))!.Status); // sigue STARTED -- listo para MarkAuthorizedAsync, nunca CANCELLED.

            // Orden 2: la cancelación (watchdog) llega primero -- consume el state y cancela en un solo
            // paso; el ConsumeStateAsync del callback real que llega después debe fallar (null), nunca
            // reconsumir ni revertir el CANCELLED.
            var cancelWon = await store.CancelStartedIfNotConsumedAsync(cancelFirst.IdOnboarding, baseA, cancelFirst.StateHash, now);
            Assert.True(cancelWon);
            Assert.Equal(WhatsAppEmbeddedOnboardingStatus.Cancelled, (await store.GetAsync(cancelFirst.IdOnboarding))!.Status);
            Assert.Null(await store.ConsumeStateAsync(cancelFirst.StateHash, baseA, cancelFirst.UsuarioIniciador, now.AddSeconds(1)));

            // Concurrencia real: dos llamadas simultáneas por el mismo StateHash -- exactamente una gana.
            var concurrent = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
            await store.CreateAsync(concurrent);
            try
            {
                var consumeTask = store.ConsumeStateAsync(concurrent.StateHash, baseA, concurrent.UsuarioIniciador, DateTime.UtcNow);
                var cancelTask = store.CancelStartedIfNotConsumedAsync(concurrent.IdOnboarding, baseA, concurrent.StateHash, DateTime.UtcNow);
                await Task.WhenAll(consumeTask, cancelTask);
                var consumeWon = (await consumeTask) is not null;
                var cancelWonConcurrently = await cancelTask;
                Assert.True(consumeWon ^ cancelWonConcurrently, "Exactamente uno de los dos caminos debe ganar la carrera, nunca ambos ni ninguno.");
            }
            finally
            {
                await CleanupOnboardingsAsync([concurrent.IdOnboarding]);
            }
        }
        finally
        {
            await CleanupOnboardingsAsync([authorizedFirst.IdOnboarding, cancelFirst.IdOnboarding]);
        }
    }

    [SqlIntegrationFact]
    public async Task CoexistenceSync_TryReserveIsOneShotPerOnboardingAndNeverRegressesFromATerminalStatus()
    {
        var onboardingStore = new WhatsAppEmbeddedSignupStore(Configuration);
        var syncStore = new WhatsAppCoexistenceSyncStore(Configuration);
        var (baseA, _) = await GetTwoBaseIdsAsync();
        var now = DateTime.UtcNow;
        var onboardingA = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
        onboardingA.OnboardingMode = WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence;
        var suffix = DateTime.UtcNow.Ticks.ToString()[^14..];
        var phone = "99994" + suffix;
        WhatsAppEmbeddedOnboardingDto? onboardingB = null;
        try
        {
            await onboardingStore.CreateAsync(onboardingA);

            // Sólo la primera TryReserveAsync inserta -- reinicio/reprocesamiento del MISMO onboarding
            // nunca duplica (identidad = IdBase + IdOnboarding + PhoneNumberId + SyncType).
            Assert.True(await syncStore.TryReserveAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History, WhatsAppCoexistenceSyncStatus.Pending, now));
            Assert.False(await syncStore.TryReserveAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History, WhatsAppCoexistenceSyncStatus.Pending, now));

            await syncStore.MarkRequestedAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History, "req-1", now);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.Requested, (await syncStore.GetAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History))!.Status);

            // Los webhooks (Meta no manda IdOnboarding) actualizan la fila MÁS RECIENTE por número/tipo.
            await syncStore.MarkCompletedAsync(baseA, phone, WhatsAppCoexistenceSyncType.History, now);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.Completed, (await syncStore.GetAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History))!.Status);

            // Guardado: un chunk reentregado tras Completed (redelivery) nunca regresa el estado.
            await syncStore.MarkInProgressAsync(baseA, phone, WhatsAppCoexistenceSyncType.History);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.Completed, (await syncStore.GetAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History))!.Status);

            // history y smb_app_state_sync son filas independientes para el mismo número/onboarding.
            Assert.True(await syncStore.TryReserveAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.ContactState, WhatsAppCoexistenceSyncStatus.Pending, now));
            var forBaseAfterA = await syncStore.GetForBaseAsync(baseA);
            Assert.Equal(2, forBaseAfterA.Count(x => x.PhoneNumberId == phone));

            // --- Offboard real de onboardingA + nuevo Embedded Signup Coexistence (onboardingB), MISMO
            // número: Meta permite un history sync nuevo tras un nuevo consentimiento. El one-shot NO
            // debe seguir bloqueando para siempre por número -- sólo dentro del mismo intento.
            onboardingB = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
            onboardingB.OnboardingMode = WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence;
            await onboardingStore.CreateAsync(onboardingB);

            var laterNow = now.AddMinutes(1);
            Assert.True(await syncStore.TryReserveAsync(baseA, phone, onboardingB.IdOnboarding, WhatsAppCoexistenceSyncType.History, WhatsAppCoexistenceSyncStatus.Pending, laterNow));

            // La fila de onboardingA (ya Completed) se conserva intacta como historial -- nunca se borra ni se pisa.
            var rowA = await syncStore.GetAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.Completed, rowA!.Status);
            var rowB = await syncStore.GetAsync(baseA, phone, onboardingB.IdOnboarding, WhatsAppCoexistenceSyncType.History);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.Pending, rowB!.Status);

            // Un webhook posterior a la creación de B (sin IdOnboarding) debe afectar la fila más
            // reciente (B), nunca la vieja fila ya terminal de A.
            await syncStore.MarkInProgressAsync(baseA, phone, WhatsAppCoexistenceSyncType.History);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.InProgress, (await syncStore.GetAsync(baseA, phone, onboardingB.IdOnboarding, WhatsAppCoexistenceSyncType.History))!.Status);
            Assert.Equal(WhatsAppCoexistenceSyncStatus.Completed, (await syncStore.GetAsync(baseA, phone, onboardingA.IdOnboarding, WhatsAppCoexistenceSyncType.History))!.Status);

            var forBaseAfterB = await syncStore.GetForBaseAsync(baseA);
            Assert.Equal(3, forBaseAfterB.Count(x => x.PhoneNumberId == phone)); // A/History, A/ContactState, B/History -- nada se elimina.
        }
        finally
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.ExecuteAsync("DELETE FROM dbo.WhatsAppEmbeddedCoexistenceSync WHERE PhoneNumberId=@Phone", new { Phone = phone });
            await CleanupOnboardingsAsync([onboardingA.IdOnboarding, onboardingB?.IdOnboarding ?? Guid.Empty]);
        }
    }

    [SqlIntegrationFact]
    public async Task ModesAndAuthorizedCredential_ArePersistedExactlyInSql()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        var (baseA, _) = await GetTwoBaseIdsAsync();
        var now = DateTime.UtcNow;
        var standard = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
        standard.OnboardingMode = WhatsAppEmbeddedOnboardingMode.Standard;
        var coexistence = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Started, now.AddMinutes(10));
        coexistence.OnboardingMode = WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence;
        var reference = $"test-ref-{Guid.NewGuid():N}";
        try
        {
            await store.CreateAsync(standard);
            await store.CreateAsync(coexistence);

            Assert.Equal(WhatsAppEmbeddedOnboardingMode.Standard, (await store.GetAsync(standard.IdOnboarding))?.OnboardingMode);
            Assert.Equal(WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence, (await store.GetAsync(coexistence.IdOnboarding))?.OnboardingMode);

            Assert.NotNull(await store.ConsumeStateAsync(standard.StateHash, baseA, standard.UsuarioIniciador, now));
            await store.MarkAuthorizedAsync(standard.IdOnboarding, reference, string.Empty);
            var authorized = await store.GetAsync(standard.IdOnboarding);
            Assert.Equal(WhatsAppEmbeddedOnboardingStatus.Authorized, authorized?.Status);
            Assert.Equal("AUTHORIZED", authorized?.CurrentStep);
            Assert.Equal(reference, authorized?.TokenReference);

            await Assert.ThrowsAsync<ArgumentException>(() => store.MarkAuthorizedAsync(coexistence.IdOnboarding, "", string.Empty));
            Assert.Equal(WhatsAppEmbeddedOnboardingStatus.Started, (await store.GetAsync(coexistence.IdOnboarding))?.Status);
        }
        finally
        {
            await CleanupOnboardingsAsync([standard.IdOnboarding, coexistence.IdOnboarding]);
        }
    }

    [SqlIntegrationFact]
    public async Task StartAsync_RoundTripsTheAuthoritativeModeFromSql()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        const int baseA = 1900000001; // ficticia: la real de la base de ensayo tiene conexiones en curso
        var orchestrator = new WhatsAppEmbeddedSignupOrchestrator(
            store,
            new WhatsAppEmbeddedSignupStateProtector(),
            new UnusedMetaOAuthClient(),
            new UnusedCredentialVault(),
            Options.Create(OpcionesDeInicio(baseA)));
        WhatsAppEmbeddedStartResult? standard = null;
        WhatsAppEmbeddedStartResult? coexistence = null;
        try
        {
            standard = await orchestrator.StartAsync(new(baseA, "TEST", "integration-test", WhatsAppEmbeddedOnboardingMode.Standard));
            Assert.Equal(WhatsAppEmbeddedOnboardingMode.Standard, standard.OnboardingMode);
            Assert.Equal(WhatsAppEmbeddedOnboardingMode.Standard, (await store.GetAsync(standard.IdOnboarding))?.OnboardingMode);
            // Una sola conexión en curso por base: la segunda se rechaza hasta cerrar la primera.
            await Assert.ThrowsAsync<InvalidOperationException>(() => orchestrator.StartAsync(new(baseA, "TEST", "integration-test", WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence)));
            await CleanupOnboardingsAsync([standard.IdOnboarding]);
            coexistence = await orchestrator.StartAsync(new(baseA, "TEST", "integration-test", WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence));

            Assert.Equal(WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence, coexistence.OnboardingMode);
            Assert.Equal(WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence, (await store.GetAsync(coexistence.IdOnboarding))?.OnboardingMode);
        }
        finally
        {
            await CleanupOnboardingsAsync(new[] { standard?.IdOnboarding, coexistence?.IdOnboarding }.OfType<Guid>());
        }
    }

    [SqlIntegrationFact]
    public async Task UiChoiceMapping_RoundTripsDeterministicallyThroughStartAsyncAndSql()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        const int baseA = 1900000001; // ficticia: la real de la base de ensayo tiene conexiones en curso
        var orchestrator = new WhatsAppEmbeddedSignupOrchestrator(
            store,
            new WhatsAppEmbeddedSignupStateProtector(),
            new UnusedMetaOAuthClient(),
            new UnusedCredentialVault(),
            Options.Create(OpcionesDeInicio(baseA)));
        var created = new List<Guid>();

        async Task AssertRoundTripAsync(WhatsAppConnectionChoice choice, WhatsAppEmbeddedOnboardingMode expectedMode)
        {
            var selection = new WhatsAppConnectionChoiceSelection();
            selection.Begin();
            selection.Select(choice);
            var immutableChoice = selection.Consume();
            var mappedMode = WhatsAppConnectionChoiceMapper.ToOnboardingMode(immutableChoice);
            Assert.Equal(expectedMode, mappedMode);

            var correlationId = Guid.NewGuid().ToString("N");
            var start = await orchestrator.StartAsync(new(baseA, "TEST", "ui-mapping-integration", mappedMode, correlationId));
            created.Add(start.IdOnboarding);
            var persisted = await store.GetAsync(start.IdOnboarding);
            Assert.Equal(expectedMode, start.OnboardingMode);
            Assert.Equal(expectedMode, persisted?.OnboardingMode);
            Assert.Equal(correlationId, persisted?.CorrelationId);
            await CleanupOnboardingsAsync([start.IdOnboarding]); // una sola en curso por base
        }

        try
        {
            await AssertRoundTripAsync(WhatsAppConnectionChoice.NewWhatsApp, WhatsAppEmbeddedOnboardingMode.Standard);
            await AssertRoundTripAsync(WhatsAppConnectionChoice.ExistingWhatsAppBusiness, WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence);

            var selection = new WhatsAppConnectionChoiceSelection();
            selection.Begin();
            selection.Select(WhatsAppConnectionChoice.ExistingWhatsAppBusiness);
            selection.Clear();
            selection.Begin();
            selection.Select(WhatsAppConnectionChoice.NewWhatsApp);
            await AssertRoundTripAsync(selection.Consume(), WhatsAppEmbeddedOnboardingMode.Standard);

            selection.Begin();
            selection.Select(WhatsAppConnectionChoice.NewWhatsApp);
            selection.Clear();
            selection.Begin();
            selection.Select(WhatsAppConnectionChoice.ExistingWhatsAppBusiness);
            await AssertRoundTripAsync(selection.Consume(), WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence);
        }
        finally
        {
            await CleanupOnboardingsAsync(created);
        }
    }

    [SqlIntegrationFact]
    public async Task Claiming_ProvidesSingleLeaseRecoveryAndExcludesTerminalStates()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        // Base ficticia propia: la base de ensayo guarda conexiones de pruebas supervisadas y no hay que tomarlas ni borrarlas.
        const int baseA = 1900000002;
        var now = DateTime.UtcNow.AddDays(7);
        var claimable = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Authorized, now.AddHours(1));
        claimable.NextAttemptUtc = now.AddSeconds(-1);
        var terminal = new[] { WhatsAppEmbeddedOnboardingStatus.Ready, WhatsAppEmbeddedOnboardingStatus.ActionRequired, WhatsAppEmbeddedOnboardingStatus.FailedFinal }
            .Select(status => NewOnboarding(baseA, status, now.AddHours(1))).ToArray();
        try
        {
            await store.CreateAsync(claimable);
            var claims = await Task.WhenAll(
                store.ClaimNextForBasesAsync("worker-a", [baseA], now, now.AddMinutes(1)),
                store.ClaimNextForBasesAsync("worker-b", [baseA], now, now.AddMinutes(1)));
            Assert.Single(claims, x => x?.IdOnboarding == claimable.IdOnboarding);
            Assert.Single(claims, x => x is null);

            var recovered = await store.ClaimNextForBasesAsync("worker-c", [baseA], now.AddMinutes(2), now.AddMinutes(3));
            Assert.Equal(claimable.IdOnboarding, recovered?.IdOnboarding);
            await store.ReleaseClaimAsync(claimable.IdOnboarding, "worker-c", now.AddHours(2));
            Assert.Null(await store.ClaimNextForBasesAsync("worker-d", [baseA], now.AddMinutes(3), now.AddMinutes(4)));

            foreach (var onboarding in terminal)
                await store.CreateAsync(onboarding);
            Assert.Null(await store.ClaimNextForBasesAsync("worker-e", [baseA], now.AddMinutes(3), now.AddMinutes(4)));
        }
        finally
        {
            await CleanupOnboardingsAsync([claimable.IdOnboarding, .. terminal.Select(x => x.IdOnboarding)]);
        }
    }

    [SqlIntegrationFact]
    public async Task Claiming_FuncionaConUnaConexionQueQuedoEnSerializable()
    {
        const int idBase = 1900000002;
        // Conexión única en el pool: la que usa el store es la misma que quedó en SERIALIZABLE (como la deja WhatsAppSecureVault).
        var cs = new SqlConnectionStringBuilder(ConnectionString) { MaxPoolSize = 1, ApplicationName = "claim-" + Guid.NewGuid().ToString("N") }.ConnectionString;
        var store = new WhatsAppEmbeddedSignupStore(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AlfaCentral"] = cs,
            ["WhatsAppEmbeddedSignup:UseApplicationCentralConnection"] = "true"
        }).Build());
        await using (var cn = new SqlConnection(cs))
        {
            await cn.OpenAsync();
            await using var tx = await cn.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            await tx.CommitAsync();
        }
        Assert.Null(await store.ClaimNextForBasesAsync("worker-serializable", [idBase], DateTime.UtcNow, DateTime.UtcNow.AddMinutes(1)));
    }

    private static WhatsAppEmbeddedSignupOptions OpcionesDeInicio(int idBase) => new()
    {
        Enabled = true, AllowedBaseIds = [idBase], OnboardingExpirationMinutes = 30,
        AppId = "test-app", BusinessPortfolioId = "test-business", SystemUserId = "test-user", EmbeddedSignupConfigId = "test-config"
    };

    [SqlIntegrationFact]
    public async Task ReleasingClaim_PreservesRetryScheduledByOrchestrator()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        var (baseA, _) = await GetTwoBaseIdsAsync();
        var now = DateTime.UtcNow;
        var item = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Authorized, now.AddHours(1));
        // Aislamos la prueba de liberación de las filas procesables de otras pruebas SQL.
        item.NextAttemptUtc = now.AddHours(1);
        const string worker = "worker-release-retry";
        try
        {
            await store.CreateAsync(item);
            await using var connection = new SqlConnection(ConnectionString);
            await connection.ExecuteAsync("""
                UPDATE dbo.WhatsAppEmbeddedOnboarding
                SET ClaimedBy=@Worker, ClaimExpiresAtUtc=@ClaimExpiresAtUtc
                WHERE IdOnboarding=@IdOnboarding;
                """, new { Worker = worker, ClaimExpiresAtUtc = now.AddMinutes(2), item.IdOnboarding });
            await store.MarkRetryableFailureAsync(item.IdOnboarding, "80008", "Límite de Meta", "test", now.AddHours(2));
            var scheduled = await store.GetAsync(item.IdOnboarding);
            Assert.NotNull(scheduled?.NextAttemptUtc);

            await store.ReleaseClaimAsync(item.IdOnboarding, worker, null);

            var released = await store.GetAsync(item.IdOnboarding);
            Assert.Equal(scheduled.NextAttemptUtc, released?.NextAttemptUtc);
            Assert.Null(released?.ClaimExpiresAtUtc);
        }
        finally
        {
            await CleanupOnboardingsAsync([item.IdOnboarding]);
        }
    }

    [SqlIntegrationFact]
    public async Task Claiming_AllowsPostAuthorizationImportAfterOAuthStateExpiration()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        const int baseA = 1900000002; // ficticia: no toma conexiones de pruebas supervisadas
        var now = DateTime.UtcNow;
        var onboarding = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.Importing, now.AddMinutes(-1));
        onboarding.OnboardingMode = WhatsAppEmbeddedOnboardingMode.BusinessAppCoexistence;
        onboarding.CurrentStep = "READY_FOR_IMPORT_APPROVAL";
        try
        {
            await store.CreateAsync(onboarding);

            var claimed = await store.ClaimNextForBasesAsync("worker-post-auth", [baseA], now, now.AddMinutes(1));

            Assert.Equal(onboarding.IdOnboarding, claimed?.IdOnboarding);
            Assert.Equal("READY_FOR_IMPORT_APPROVAL", claimed?.CurrentStep);
            await store.ReleaseClaimAsync(onboarding.IdOnboarding, "worker-post-auth", null);
        }
        finally
        {
            await CleanupOnboardingsAsync([onboarding.IdOnboarding]);
        }
    }

    [SqlIntegrationFact]
    public async Task Vault_RoundTripsAfterProviderRecreationAndStoresNoPlaintext()
    {
        var keyPath = Path.Combine(Path.GetTempPath(), "alfacore-es-vault-tests", Guid.NewGuid().ToString("N"));
        var (baseA, _) = await GetTwoBaseIdsAsync();
        Directory.CreateDirectory(keyPath);
        var options = Options.Create(new WhatsAppEmbeddedSignupOptions { DataProtectionKeysPath = Path.GetFullPath(keyPath) });
        var context = new WhatsAppVaultSecretContext(baseA, null, "", "", "", "BUSINESS_TOKEN", null);
        var secret = $"secret-{Guid.NewGuid():N}";
        var createdReferences = new List<string>();
        try
        {
            IWhatsAppCredentialVault firstVault = new WhatsAppSecureVault(Configuration, options);
            var reference = await firstVault.StoreAsync(context, secret.AsMemory());
            createdReferences.Add(reference.Value);

            IWhatsAppCredentialVault secondVault = new WhatsAppSecureVault(Configuration, options);
            Assert.Equal(secret, (await secondVault.GetAsync(reference)).ToString());

            await using var cn = new SqlConnection(ConnectionString);
            var persisted = await cn.QuerySingleAsync<string>("SELECT ProtectedValue FROM dbo.WhatsAppSecureVault WHERE SecretReference=@Reference", new { Reference = reference.Value });
            Assert.DoesNotContain(secret, persisted, StringComparison.Ordinal);
            await secondVault.RemoveAsync(reference);

            var pinContext = context with { Purpose = "PHONE_REGISTRATION_PIN", PhoneNumberId = "999940000000000001" };
            IWhatsAppPhonePinVault pinVault = new WhatsAppSecureVault(Configuration, options);
            var pinReference = await pinVault.StoreAsync(pinContext, "123456".AsMemory());
            createdReferences.Add(pinReference.Value);
            IWhatsAppPhonePinVault recreatedPinVault = new WhatsAppSecureVault(Configuration, options);
            Assert.Equal("123456", (await recreatedPinVault.GetAsync(pinReference)).ToString());
            var protectedPin = await cn.QuerySingleAsync<string>("SELECT ProtectedValue FROM dbo.WhatsAppSecureVault WHERE SecretReference=@Reference", new { Reference = pinReference.Value });
            Assert.DoesNotContain("123456", protectedPin, StringComparison.Ordinal);
            await recreatedPinVault.RemoveAsync(pinReference);
        }
        finally
        {
            await CleanupVaultAsync(createdReferences);
            Directory.Delete(keyPath, recursive: true);
        }
    }

    /// <summary>
    /// Regresión Base4271 (producción): el onboarding real ya venía FAILED_RETRYABLE con RetryCount=6
    /// y NextAttemptUtc programado (varios reintentos automáticos de WORKER_STEP_FAILED antes del fix)
    /// cuando finalmente se clasificó el routing inválido como ACTION_REQUIRED. Prueba contra SQL real
    /// (no el doble en memoria) que MarkActionRequiredAsync: (1) no resetea RetryCount -- queda como
    /// evidencia histórica de cuántas veces se reintentó antes de detectar que era determinístico, (2)
    /// limpia NextAttemptUtc -- si quedara colgado un valor futuro de antes, sería engañoso (parece que
    /// "todavía va a reintentar solo"), y (3) el filtro Estado IN (...) de ClaimNextInternalAsync excluye
    /// ACTION_REQUIRED, así que el worker nunca vuelve a reclamar la fila aunque el reloj avance.
    /// </summary>
    [SqlIntegrationFact]
    public async Task MarkActionRequired_FromRetriedFailedRetryable_ClearsNextAttempt_PreservesRetryCount_AndStopsWorkerClaims()
    {
        var store = new WhatsAppEmbeddedSignupStore(Configuration);
        const int baseA = 1900000002; // ficticia: no toma conexiones de pruebas supervisadas
        var now = DateTime.UtcNow.AddDays(7);
        var onboarding = NewOnboarding(baseA, WhatsAppEmbeddedOnboardingStatus.FailedRetryable, now.AddHours(1));
        onboarding.NextAttemptUtc = now.AddSeconds(-1); // ya venció -- sería reclamable si el Estado no lo excluyera.
        try
        {
            await store.CreateAsync(onboarding);
            await using (var cn = new SqlConnection(ConnectionString))
                await cn.ExecuteAsync(
                    "UPDATE dbo.WhatsAppEmbeddedOnboarding SET RetryCount=@RetryCount WHERE IdOnboarding=@Id",
                    new { RetryCount = 6, Id = onboarding.IdOnboarding });

            await store.MarkActionRequiredAsync(onboarding.IdOnboarding, WhatsAppEmbeddedActionRequiredReason.CallbackRoutingConfigurationInvalid,
                "No se pudo completar la configuración pública de WhatsApp. Un administrador debe revisar la configuración de conexión.", "incident-123",
                WhatsAppEmbeddedErrorCodes.CallbackRoutingConfigurationInvalid);

            var persisted = await store.GetAsync(onboarding.IdOnboarding);
            Assert.Equal(WhatsAppEmbeddedOnboardingStatus.ActionRequired, persisted?.Status);
            Assert.Equal(WhatsAppEmbeddedActionRequiredReason.CallbackRoutingConfigurationInvalid, persisted?.ActionRequiredReason);
            Assert.Equal(WhatsAppEmbeddedErrorCodes.CallbackRoutingConfigurationInvalid, persisted?.ErrorCode);
            Assert.Equal(6, persisted?.RetryCount);
            Assert.Null(persisted?.NextAttemptUtc);

            Assert.Null(await store.ClaimNextForBasesAsync("worker-post-action-required", [baseA], now.AddHours(2), now.AddHours(3)));
        }
        finally
        {
            await CleanupOnboardingsAsync([onboarding.IdOnboarding]);
        }
    }

    private static WhatsAppEmbeddedOnboardingDto NewOnboarding(int idBase, WhatsAppEmbeddedOnboardingStatus status, DateTime expiration)
        => new()
        {
            IdOnboarding = Guid.NewGuid(), IdBase = idBase, IdCliente = "TEST", UsuarioIniciador = "integration-test",
            CorrelationId = Guid.NewGuid().ToString("N"), StateHash = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            Status = status, CurrentStep = status.ToString(), StartedAtUtc = DateTime.UtcNow, ModifiedAtUtc = DateTime.UtcNow, ExpiresAtUtc = expiration
        };

    private static async Task CleanupOnboardingsAsync(IEnumerable<Guid> ids)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.ExecuteAsync("DELETE FROM dbo.WhatsAppEmbeddedOnboarding WHERE IdOnboarding IN @Ids AND IdCliente='TEST'", new { Ids = ids.ToArray() });
    }

    private static async Task CleanupOwnershipAsync(IEnumerable<string> phoneIds, IEnumerable<string> wabaIds)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.ExecuteAsync("DELETE FROM dbo.WhatsAppPhoneOwnership WHERE PhoneNumberId IN @PhoneIds", new { PhoneIds = phoneIds.ToArray() });
        await cn.ExecuteAsync("DELETE FROM dbo.WhatsAppWabaOwnership WHERE WabaId IN @WabaIds", new { WabaIds = wabaIds.ToArray() });
    }

    private static async Task CleanupVaultAsync(IEnumerable<string> references)
    {
        var values = references.ToArray();
        if (values.Length == 0) return;
        await using var cn = new SqlConnection(ConnectionString);
        await cn.ExecuteAsync("DELETE FROM dbo.WhatsAppSecureVault WHERE SecretReference IN @References", new { References = values });
    }

    private static async Task<(int BaseA, int BaseB)> GetTwoBaseIdsAsync()
    {
        await using var cn = new SqlConnection(ConnectionString);
        var ids = (await cn.QueryAsync<int>("SELECT TOP (2) id FROM dbo.bases ORDER BY id")).ToArray();
        if (ids.Length < 2) throw new InvalidOperationException("La ALFA_CENTRAL de test debe contener al menos dos bases fixture.");
        return (ids[0], ids[1]);
    }

    private sealed class UnusedMetaOAuthClient : IMetaOAuthClient
    {
        public Task<MetaTokenExchangeResult> ExchangeCodeAsync(string authorizationCode, WhatsAppVaultSecretContext vaultContext, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<MetaTokenInspectionResult> InspectTokenAsync(WhatsAppCredentialReference tokenReference, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class UnusedCredentialVault : IWhatsAppCredentialVault
    {
        public Task<WhatsAppCredentialReference> StoreAsync(WhatsAppVaultSecretContext context, ReadOnlyMemory<char> secret, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ReadOnlyMemory<char>> GetAsync(WhatsAppCredentialReference reference, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveAsync(WhatsAppCredentialReference reference, CancellationToken ct = default) => Task.CompletedTask;
    }
}
