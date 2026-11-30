using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface ICentralAlfaGoService
{
    Task<AlfaGoBaseConfigDto?> GetBaseConfigAsync(int idBase, CancellationToken ct = default);
    Task GuardarBaseConfigAsync(GuardarAlfaGoBaseConfigRequest request, CancellationToken ct = default);
    Task<AlfaGoClienteConfigDto?> GetClienteConfigAsync(string idCliente, CancellationToken ct = default);
    Task GuardarClienteConfigAsync(string idCliente, bool habilitado, CancellationToken ct = default);
    Task<AlfaGoAccesoDto?> GetAccesoAsync(string email, CancellationToken ct = default);
    Task<IReadOnlyList<AlfaGoAccesoDto>> GetAccesosBaseAsync(int idBase, CancellationToken ct = default);
    Task<AlfaGoAsociacionResult> AsociarEmailBaseDesdeAdministracionAsync(string email, string idCliente, int idBase, CancellationToken ct = default);
    Task<AlfaGoAsociacionResult> AsociarEmailBaseAsync(string email, string idCliente, int idBase, CancellationToken ct = default);
    Task DesactivarEmailBaseAsync(string email, int idBase, CancellationToken ct = default);
}

public sealed class CentralAlfaGoService(
    IConfiguration configuration,
    IAppUserSessionService user,
    IAppEventService events) : ICentralAlfaGoService
{
    private const string ModuleName = "AlfaGo";
    private string ConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la conexión central.");

    public Task<AlfaGoBaseConfigDto?> GetBaseConfigAsync(int idBase, CancellationToken ct = default)
        => LoggedAsync("ConsultarConfiguracionBase", async () =>
        {
            EnsureAdmin();
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            var config = await cn.QuerySingleOrDefaultAsync<AlfaGoBaseConfigDto>(new CommandDefinition("""
                SELECT b.id AS IdBase, LTRIM(RTRIM(b.idcliente)) AS IdCliente,
                       ISNULL(b.nombre, '') AS NombreBase,
                       ISNULL(c.Email, '') AS Email, ISNULL(c.VersionApi, '') AS VersionApi,
                       ISNULL(c.Ddns, '') AS Ddns, ISNULL(c.Habilitado, 0) AS Habilitado
                FROM dbo.bases b LEFT JOIN dbo.ALFAGO_BASE_CONFIG c ON c.IdBase = b.id
                WHERE b.id = @IdBase;
                """, new { IdBase = idBase }, cancellationToken: ct));
            if (config is not null)
                config.Ddns = AlfaGoApiDefaults.BuildUrl(config.VersionApi);
            return config;
        }, ct);

    public Task GuardarBaseConfigAsync(GuardarAlfaGoBaseConfigRequest request, CancellationToken ct = default)
        => LoggedAsync("GuardarConfiguracionBase", async () =>
        {
            EnsureAdmin();
            if (request.IdBase <= 0) throw new InvalidOperationException("La base seleccionada no es válida.");
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            var version = (request.VersionApi ?? string.Empty).Trim();
            if (request.Habilitado && version is not ("v2" or "v3"))
                throw new InvalidOperationException("Elegí la versión de API v2 o v3 para habilitar Alfa GO.");
            var ddns = AlfaGoApiDefaults.BuildUrl(version);
            await cn.ExecuteAsync(new CommandDefinition("""
                IF EXISTS (SELECT 1 FROM dbo.ALFAGO_BASE_CONFIG WHERE IdBase = @IdBase)
                    UPDATE dbo.ALFAGO_BASE_CONFIG
                    SET Email = @Email, VersionApi = @VersionApi, Ddns = @Ddns,
                        Habilitado = @Habilitado, FechaModificacion = GETUTCDATE(), UsuarioModificacion = @Usuario
                    WHERE IdBase = @IdBase;
                ELSE
                    INSERT INTO dbo.ALFAGO_BASE_CONFIG (IdBase, Email, VersionApi, Ddns, Habilitado, UsuarioModificacion)
                    VALUES (@IdBase, @Email, @VersionApi, @Ddns, @Habilitado, @Usuario);
                """, new { request.IdBase, Email = string.Empty, VersionApi = version, Ddns = ddns,
                    Habilitado = request.Habilitado, Usuario = user.CurrentUser?.UserName?.Trim() ?? "AlfaCore" }, cancellationToken: ct));
            await events.LogAuditAsync("Central", "AlfaGoGuardarConfiguracion", "ALFAGO_BASE_CONFIG", request.IdBase.ToString(),
                "Configuración de Alfa GO actualizada para la base.", new { request.IdBase, VersionApi = version, Ddns = ddns, request.Habilitado }, ct);
        }, ct);

    public Task<AlfaGoClienteConfigDto?> GetClienteConfigAsync(string idCliente, CancellationToken ct = default)
        => LoggedAsync("ConsultarConfiguracionCliente", async () =>
        {
            EnsureAdmin();
            var cliente = (idCliente ?? string.Empty).Trim();
            if (cliente.Length == 0) return null;
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            return await cn.QuerySingleOrDefaultAsync<AlfaGoClienteConfigDto>(new CommandDefinition("""
                SELECT IdCliente, Habilitado
                FROM dbo.ALFAGO_CLIENTE_CONFIG
                WHERE UPPER(LTRIM(RTRIM(IdCliente))) = UPPER(@IdCliente);
                """, new { IdCliente = cliente }, cancellationToken: ct));
        }, ct);

    public Task GuardarClienteConfigAsync(string idCliente, bool habilitado, CancellationToken ct = default)
        => LoggedAsync("GuardarConfiguracionCliente", async () =>
        {
            EnsureAdmin();
            var cliente = (idCliente ?? string.Empty).Trim();
            if (cliente.Length == 0) throw new InvalidOperationException("El cliente seleccionado no es válido.");
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            await cn.ExecuteAsync(new CommandDefinition("""
                IF EXISTS (SELECT 1 FROM dbo.ALFAGO_CLIENTE_CONFIG WHERE UPPER(LTRIM(RTRIM(IdCliente))) = UPPER(@IdCliente))
                    UPDATE dbo.ALFAGO_CLIENTE_CONFIG
                    SET Habilitado = @Habilitado, FechaModificacion = GETUTCDATE(), UsuarioModificacion = @Usuario
                    WHERE UPPER(LTRIM(RTRIM(IdCliente))) = UPPER(@IdCliente);
                ELSE
                    INSERT INTO dbo.ALFAGO_CLIENTE_CONFIG (IdCliente, Habilitado, UsuarioModificacion)
                    VALUES (@IdCliente, @Habilitado, @Usuario);
                """, new { IdCliente = cliente, Habilitado = habilitado,
                    Usuario = user.CurrentUser?.UserName?.Trim() ?? "AlfaCore" }, cancellationToken: ct));
            await events.LogAuditAsync("Central", "AlfaGoGuardarConfiguracionCliente", "ALFAGO_CLIENTE_CONFIG", cliente,
                "Configuración de Alfa GO actualizada para el cliente.", new { IdCliente = cliente, Habilitado = habilitado }, ct);
        }, ct);

    public Task<AlfaGoAccesoDto?> GetAccesoAsync(string email, CancellationToken ct = default)
        => LoggedAsync("ConsultarAcceso", async () =>
        {
            EnsureAdmin();
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            return await cn.QuerySingleOrDefaultAsync<AlfaGoAccesoDto>(new CommandDefinition("""
                SELECT TOP (1) a.Email, a.IdBase, ISNULL(b.nombre, '') AS NombreBase, a.Activo
                FROM dbo.ALFAGO_ACCESO a LEFT JOIN dbo.bases b ON b.id = a.IdBase
                WHERE UPPER(LTRIM(RTRIM(a.Email))) = UPPER(@Email);
                """, new { Email = email.Trim() }, cancellationToken: ct));
        }, ct);

    public Task<IReadOnlyList<AlfaGoAccesoDto>> GetAccesosBaseAsync(int idBase, CancellationToken ct = default)
        => LoggedAsync("ConsultarAccesosBase", async () =>
        {
            EnsureAdmin();
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            var rows = await cn.QueryAsync<AlfaGoAccesoDto>(new CommandDefinition("""
                SELECT a.Email, a.IdBase, ISNULL(b.nombre, '') AS NombreBase, a.Activo
                FROM dbo.ALFAGO_ACCESO a LEFT JOIN dbo.bases b ON b.id = a.IdBase
                WHERE a.IdBase = @IdBase AND a.Activo = 1
                ORDER BY a.Email;
                """, new { IdBase = idBase }, cancellationToken: ct));
            return (IReadOnlyList<AlfaGoAccesoDto>)rows.ToArray();
        }, ct);

    public Task<AlfaGoAsociacionResult> AsociarEmailBaseDesdeAdministracionAsync(string email, string idCliente, int idBase, CancellationToken ct = default)
        => LoggedAsync("AsociarEmailBaseAdministracion", async () =>
        {
            EnsureAdmin();
            return await AsociarEmailBaseCoreAsync(email, idCliente, idBase, ct);
        }, ct);

    public Task<AlfaGoAsociacionResult> AsociarEmailBaseAsync(string email, string idCliente, int idBase, CancellationToken ct = default)
        => AsociarEmailBaseCoreAsync(email, idCliente, idBase, ct);

    private Task<AlfaGoAsociacionResult> AsociarEmailBaseCoreAsync(string email, string idCliente, int idBase, CancellationToken ct = default)
        => LoggedAsync("AsociarEmailBase", async () =>
        {
            var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
            var cliente = (idCliente ?? string.Empty).Trim();
            if (normalized.Length == 0 || cliente.Length == 0 || idBase <= 0)
                throw new InvalidOperationException("No se pudo determinar el email, cliente o base de Alfa GO.");
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            var userBelongs = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT COUNT(1) FROM dbo.users
                WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(@Email)
                  AND UPPER(LTRIM(RTRIM(idcliente))) = UPPER(@Cliente);
                """, new { Email = normalized, Cliente = cliente }, cancellationToken: ct));
            if (userBelongs == 0)
                throw new InvalidOperationException("El email no pertenece al cliente central indicado.");
            var baseEnabled = await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.ALFAGO_BASE_CONFIG WHERE IdBase = @IdBase AND Habilitado = 1)
                                 THEN 1 ELSE 0 END AS bit);
                """, new { IdBase = idBase }, cancellationToken: ct));
            if (!baseEnabled)
                throw new InvalidOperationException("La base no tiene Alfa GO habilitado en Administración.");
            var baseRow = await cn.QuerySingleOrDefaultAsync<(string IdCliente, string Nombre)>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(idcliente)), ISNULL(nombre, '') FROM dbo.bases WHERE id = @IdBase;
                """, new { IdBase = idBase }, cancellationToken: ct));
            if (string.IsNullOrWhiteSpace(baseRow.IdCliente)) throw new InvalidOperationException("La base activa no existe en la base central.");
            if (!string.Equals(baseRow.IdCliente.Trim(), cliente, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La base activa no pertenece al cliente central del usuario.");

            var existing = await cn.QuerySingleOrDefaultAsync<AlfaGoAccesoDto>(new CommandDefinition("""
                SELECT a.Email, a.IdBase, ISNULL(b.nombre, '') AS NombreBase, a.Activo
                FROM dbo.ALFAGO_ACCESO a JOIN dbo.bases b ON b.id = a.IdBase
                WHERE UPPER(LTRIM(RTRIM(a.Email))) = UPPER(@Email);
                """, new { Email = normalized }, cancellationToken: ct));
            if (existing is not null && existing.IdBase != idBase && existing.Activo)
                throw new InvalidOperationException($"El email {normalized} ya está asociado a la base {existing.NombreBase}. Un email de Alfa GO solo puede usar una base.");

            await cn.ExecuteAsync(new CommandDefinition("""
                IF EXISTS (SELECT 1 FROM dbo.ALFAGO_ACCESO WHERE UPPER(LTRIM(RTRIM(Email))) = UPPER(@Email))
                    UPDATE dbo.ALFAGO_ACCESO SET Email = @Email, IdBase = @IdBase, Activo = 1, FechaModificacion = GETUTCDATE()
                    WHERE UPPER(LTRIM(RTRIM(Email))) = UPPER(@Email);
                ELSE
                    INSERT INTO dbo.ALFAGO_ACCESO (Email, IdBase, Activo) VALUES (@Email, @IdBase, 1);
                """, new { Email = normalized, IdBase = idBase }, cancellationToken: ct));
            return new AlfaGoAsociacionResult(true, idBase, baseRow.Nombre.Trim());
        }, ct);

    public Task DesactivarEmailBaseAsync(string email, int idBase, CancellationToken ct = default)
        => LoggedAsync("DesactivarEmailBase", async () =>
        {
            var normalized = (email ?? string.Empty).Trim();
            if (normalized.Length == 0 || idBase <= 0) return;
            await using var cn = new SqlConnection(ConnectionString);
            await RequireSchemaAsync(cn, ct);
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.ALFAGO_ACCESO SET Activo = 0, FechaModificacion = GETUTCDATE()
                WHERE UPPER(LTRIM(RTRIM(Email))) = UPPER(@Email) AND IdBase = @IdBase;
                """, new { Email = normalized, IdBase = idBase }, cancellationToken: ct));
        }, ct);

    private void EnsureAdmin()
    {
        if (user.CurrentUser?.SuperAdmin != true)
            throw new InvalidOperationException("Solo un administrador central puede configurar Alfa GO.");
    }

    private static async Task RequireSchemaAsync(SqlConnection cn, CancellationToken ct)
    {
        var ready = await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ALFAGO_BASE_CONFIG', N'U') IS NOT NULL
                              AND OBJECT_ID(N'dbo.ALFAGO_ACCESO', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
            """, cancellationToken: ct));
        var clienteConfigReady = await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ALFAGO_CLIENTE_CONFIG', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
            """, cancellationToken: ct));
        if (!ready || !clienteConfigReady) throw new InvalidOperationException("Falta aplicar en ALFA_CENTRAL el script docs/base-datos/sql-referencia/2026-11-30-002__alfa_central_alfago.sql.");
    }

    private async Task<T> LoggedAsync<T>(string action, Func<Task<T>> operation, CancellationToken ct)
    {
        try { return await operation(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var message = ex is InvalidOperationException or ArgumentException ? ex.Message : "No se pudo completar la operación de Alfa GO.";
            var incident = await events.LogErrorAsync(ModuleName, action, ex, message, ct: ct);
            throw new AppUserFacingException(message, incident, ex);
        }
    }
    private Task LoggedAsync(string action, Func<Task> operation, CancellationToken ct)
        => LoggedAsync<object?>(action, async () => { await operation(); return null; }, ct);
}
