using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IAlfaGoAuthService
{
    Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginAsync(AlfaGoLoginRequest request, CancellationToken ct = default);
}

public sealed class AlfaGoAuthService(
    IConfiguration configuration,
    IPasswordVerifier passwordVerifier,
    IAppEventService events) : IAlfaGoAuthService
{
    private const string SystemCode = "CN000PR";
    private const string PermissionKey = "D015-WEB-ALFAGO";
    private static readonly TimeSpan SessionDuration = TimeSpan.FromDays(30);

    private string CentralConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la conexión central.");

    public async Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginAsync(AlfaGoLoginRequest request, CancellationToken ct = default)
    {
        var email = (request?.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (!IsEmail(email) || string.IsNullOrWhiteSpace(request?.Password))
            return Fail("CREDENCIALES_INVALIDAS", "El email o la contraseña no son válidos.", StatusCodes.Status401Unauthorized);

        try
        {
            await using var central = new SqlConnection(CentralConnectionString);
            await central.OpenAsync(ct);

            var schemaReady = await central.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ALFAGO_ACCESO', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_BASE_CONFIG', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_SESIONES', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
                """, cancellationToken: ct));
            if (!schemaReady)
                return Fail("ALFAGO_NO_CONFIGURADO", "Alfa GO todavía no está configurado en la base central.", StatusCodes.Status503ServiceUnavailable);

            var user = await central.QuerySingleOrDefaultAsync<CentralUser>(new CommandDefinition("""
                SELECT [user] AS UserName, ISNULL(password, '') AS Password,
                       LTRIM(RTRIM(ISNULL(idcliente, ''))) AS IdCliente
                FROM dbo.users
                WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(@Email);
                """, new { Email = email }, cancellationToken: ct));

            if (user is null || !passwordVerifier.Verify(request.Password, user.Password))
                return Fail("CREDENCIALES_INVALIDAS", "El email o la contraseña no son válidos.", StatusCodes.Status401Unauthorized);

            var access = await central.QuerySingleOrDefaultAsync<CentralAccess>(new CommandDefinition("""
                SELECT TOP (1) a.Email, a.IdBase, a.Activo,
                       LTRIM(RTRIM(ISNULL(b.idcliente, ''))) AS IdCliente,
                       ISNULL(b.nombre, '') AS NombreBase,
                       ISNULL(c.nombre, '') AS Cliente
                FROM dbo.ALFAGO_ACCESO a
                JOIN dbo.bases b ON b.id = a.IdBase
                LEFT JOIN dbo.Clientes c ON c.idcliente = b.idcliente
                WHERE UPPER(LTRIM(RTRIM(a.Email))) = UPPER(@Email);
                """, new { Email = email }, cancellationToken: ct));

            if (access is null || !access.Activo)
                return Fail("ALFAGO_NO_HABILITADO", "Este email no tiene Alfa GO habilitado.", StatusCodes.Status403Forbidden);
            if (!string.Equals(access.IdCliente, user.IdCliente, StringComparison.OrdinalIgnoreCase))
                return Fail("CLIENTE_INVALIDO", "El usuario no pertenece al cliente de la base asignada.", StatusCodes.Status403Forbidden);
            if (request.IdBase is int requestedBase && requestedBase != access.IdBase)
                return Fail("BASE_NO_AUTORIZADA", "El email no está autorizado para la base solicitada.", StatusCodes.Status403Forbidden);

            var config = await central.QuerySingleOrDefaultAsync<CentralBaseConfig>(new CommandDefinition("""
                SELECT Habilitado, ISNULL(VersionApi, '') AS VersionApi, ISNULL(Ddns, '') AS Ddns
                FROM dbo.ALFAGO_BASE_CONFIG WHERE IdBase = @IdBase;
                """, new { access.IdBase }, cancellationToken: ct));
            if (config is null || !config.Habilitado)
                return Fail("BASE_NO_HABILITADA", "Alfa GO no está habilitado para esta base.", StatusCodes.Status403Forbidden);

            var baseInfo = await central.QuerySingleOrDefaultAsync<CentralBaseCredentials>(new CommandDefinition("""
                SELECT ISNULL(dbserver, '') AS DbServer, ISNULL(dbname, '') AS DbName,
                       ISNULL(dbuser, '') AS DbUser, ISNULL(dbpassword, '') AS DbPassword
                FROM dbo.bases WHERE id = @IdBase;
                """, new { access.IdBase }, cancellationToken: ct));
            if (baseInfo is null || string.IsNullOrWhiteSpace(baseInfo.DbServer) || string.IsNullOrWhiteSpace(baseInfo.DbName))
                return Fail("BASE_SIN_CONFIGURAR", "La base no tiene configurada su conexión.", StatusCodes.Status503ServiceUnavailable);

            await using var local = new SqlConnection(BuildConnectionString(baseInfo));
            await local.OpenAsync(ct);
            var localUser = await LoadLocalUserAsync(local, email, ct);
            if (localUser is null || !localUser.Activo || localUser.EsGrupo)
                return Fail("USUARIO_LOCAL_NO_HABILITADO", "El usuario no está habilitado en la base seleccionada.", StatusCodes.Status403Forbidden);
            if (!await HasPermissionAsync(local, localUser.Nombre, ct))
                return Fail("PERMISO_ALFAGO_DENEGADO", "El usuario no tiene habilitado Alfa GO en esta base.", StatusCodes.Status403Forbidden);

            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            var expires = DateTime.UtcNow.Add(SessionDuration);
            await central.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.ALFAGO_SESIONES (TokenHash, Email, IdCliente, IdBase, UsuarioLocal, ExpiraUtc)
                VALUES (@TokenHash, @Email, @IdCliente, @IdBase, @UsuarioLocal, @ExpiraUtc);
                """, new { TokenHash = tokenHash, Email = email, user.IdCliente, access.IdBase,
                    UsuarioLocal = localUser.Nombre, ExpiraUtc = expires }, cancellationToken: ct));

            return (new AlfaGoLoginResponse
            {
                AccessToken = token,
                ExpiresAtUtc = expires,
                Email = email,
                IdCliente = user.IdCliente,
                Cliente = access.Cliente.Trim(),
                Base = new AlfaGoBaseSessionDto
                {
                    IdBase = access.IdBase,
                    Nombre = access.NombreBase.Trim(),
                    VersionApi = config.VersionApi.Trim(),
                    Ddns = string.IsNullOrWhiteSpace(config.Ddns)
                        ? AlfaGoApiDefaults.BuildUrl(config.VersionApi)
                        : config.Ddns.Trim()
                }
            }, null);
        }
        catch (SqlException ex)
        {
            await events.LogErrorAsync("AlfaGo", "Login", ex, "No se pudo validar el acceso de Alfa GO.",
                new { Email = email }, AppEventSeverity.Error, ct);
            return Fail("SERVICIO_NO_DISPONIBLE", "No se pudo validar el acceso de Alfa GO en este momento.", StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<LocalUser?> LoadLocalUserAsync(SqlConnection cn, string email, CancellationToken ct)
    {
        var hasActivo = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT CASE WHEN COL_LENGTH(N'dbo.TA_USUARIOS', N'Activo') IS NULL THEN 0 ELSE 1 END;
            """, cancellationToken: ct)) == 1;
        if (hasActivo)
            return await cn.QuerySingleOrDefaultAsync<LocalUser>(new CommandDefinition("""
                SELECT TOP (1) ISNULL(NOMBRE, '') AS Nombre, ISNULL(email_de, '') AS Email,
                       CAST(CASE WHEN ISNULL(Activo, 1) = 1 THEN 1 ELSE 0 END AS bit) AS Activo,
                       CAST(CASE WHEN ISNULL(EsGrupo, 0) = 1 THEN 1 ELSE 0 END AS bit) AS EsGrupo
                FROM dbo.TA_USUARIOS
                WHERE UPPER(LTRIM(RTRIM(email_de))) = UPPER(@Email)
                  AND UPPER(LTRIM(RTRIM(SISTEMA))) = @Sistema
                ORDER BY NOMBRE;
                """, new { Email = email, Sistema = SystemCode }, cancellationToken: ct));
        return await cn.QuerySingleOrDefaultAsync<LocalUser>(new CommandDefinition("""
            SELECT TOP (1) ISNULL(NOMBRE, '') AS Nombre, ISNULL(email_de, '') AS Email,
                   CAST(1 AS bit) AS Activo,
                   CAST(CASE WHEN ISNULL(EsGrupo, 0) = 1 THEN 1 ELSE 0 END AS bit) AS EsGrupo
            FROM dbo.TA_USUARIOS
            WHERE UPPER(LTRIM(RTRIM(email_de))) = UPPER(@Email)
              AND UPPER(LTRIM(RTRIM(SISTEMA))) = @Sistema
            ORDER BY NOMBRE;
            """, new { Email = email, Sistema = SystemCode }, cancellationToken: ct));
    }

    private static async Task<bool> HasPermissionAsync(SqlConnection cn, string userName, CancellationToken ct)
    {
        return await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS', N'U') IS NULL
                SELECT CAST(0 AS bit);
            ELSE
                SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS
                    WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Usuario)
                      AND UPPER(LTRIM(RTRIM(Sistema))) = @Sistema
                      AND UPPER(LTRIM(RTRIM(Clave))) = @Clave
                ) THEN 1 ELSE 0 END AS bit);
            """, new { Usuario = userName, Sistema = SystemCode, Clave = PermissionKey }, cancellationToken: ct));
    }

    private static string BuildConnectionString(CentralBaseCredentials b) => new SqlConnectionStringBuilder
    {
        DataSource = b.DbServer, InitialCatalog = b.DbName, UserID = b.DbUser, Password = b.DbPassword,
        TrustServerCertificate = true, Encrypt = false, ConnectTimeout = 15, ApplicationName = "AlfaCore.AlfaGo"
    }.ConnectionString;

    private static bool IsEmail(string email)
        => email.Length is >= 6 and <= 200 && email.Count(c => c == '@') == 1
           && email.IndexOf('@') > 0 && email[(email.IndexOf('@') + 1)..].Contains('.')
           && !email.Any(char.IsWhiteSpace);

    private static (AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure) Fail(string code, string message, int status)
        => (null, new AlfaGoLoginFailure(code, message, status));

    private sealed class CentralUser { public string UserName { get; init; } = ""; public string Password { get; init; } = ""; public string IdCliente { get; init; } = ""; }
    private sealed class CentralAccess { public string Email { get; init; } = ""; public int IdBase { get; init; } public bool Activo { get; init; } public string IdCliente { get; init; } = ""; public string NombreBase { get; init; } = ""; public string Cliente { get; init; } = ""; }
    private sealed class CentralBaseConfig { public bool Habilitado { get; init; } public string VersionApi { get; init; } = ""; public string Ddns { get; init; } = ""; }
    private sealed class CentralBaseCredentials { public string DbServer { get; init; } = ""; public string DbName { get; init; } = ""; public string DbUser { get; init; } = ""; public string DbPassword { get; init; } = ""; }
    private sealed class LocalUser { public string Nombre { get; init; } = ""; public string Email { get; init; } = ""; public bool Activo { get; init; } public bool EsGrupo { get; init; } }
}
