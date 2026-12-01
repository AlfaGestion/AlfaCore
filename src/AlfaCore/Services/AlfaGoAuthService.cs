using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IAlfaGoAuthService
{
    Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginAsync(AlfaGoLoginRequest request, CancellationToken ct = default);
    Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginSistemaAsync(AlfaGoLoginSistemaRequest request, CancellationToken ct = default);
    Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginVendedorAsync(AlfaGoLoginVendedorRequest request, CancellationToken ct = default);
}

public sealed class AlfaGoAuthService(
    IConfiguration configuration,
    IPasswordVerifier passwordVerifier,
    UsuariosPasswordCodec passwordCodec,
    IAppEventService events) : IAlfaGoAuthService
{
    private const string SystemCode = "CN000PR";
    private const string PermissionKey = "D015-WEB-ALFAGO";
    private static readonly TimeSpan SessionDuration = TimeSpan.FromDays(30);

    private string CentralConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la conexión central.");

    public async Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginAsync(AlfaGoLoginRequest request, CancellationToken ct = default)
    {
        var login = ResolveLoginIdentifier(request?.Login, request?.Email);
        var email = login.ToLowerInvariant();
        if (!IsLoginIdentifier(login) || string.IsNullOrWhiteSpace(request?.Password))
            return Fail("CREDENCIALES_INVALIDAS", "El email o la contraseña no son válidos.", StatusCodes.Status401Unauthorized);

        try
        {
            await using var central = new SqlConnection(CentralConnectionString);
            await central.OpenAsync(ct);

            var schemaReady = await central.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ALFAGO_ACCESO', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_BASE_CONFIG', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_CLIENTE_CONFIG', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_SESIONES', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
                """, cancellationToken: ct));
            if (!schemaReady)
                return Fail("ALFAGO_NO_CONFIGURADO", "Alfa GO todavía no está configurado en la base central.", StatusCodes.Status503ServiceUnavailable);

            var user = (await LoadCentralUsersAsync(central, BuildLoginIdentifiers(login), ct))
                .FirstOrDefault(x => VerifyPassword(request.Password, x.Password));
            if (user is null)
                return Fail("CREDENCIALES_INVALIDAS", "El email o la contraseña no son válidos.", StatusCodes.Status401Unauthorized);
            email = user.UserName.Trim().ToLowerInvariant();

            var accesses = (await central.QueryAsync<CentralAccess>(new CommandDefinition("""
                SELECT @Email AS Email, b.id AS IdBase, CAST(1 AS bit) AS Activo,
                       LTRIM(RTRIM(ISNULL(b.idcliente, ''))) AS IdCliente,
                       ISNULL(b.nombre, '') AS NombreBase,
                       ISNULL(c.nombre, '') AS Cliente,
                       CAST(cfg.Habilitado AS bit) AS BaseHabilitada,
                       ISNULL(cfg.VersionApi, '') AS VersionApi,
                       ISNULL(cfg.Ddns, '') AS Ddns
                FROM dbo.bases b
                LEFT JOIN dbo.Clientes c ON c.idcliente = b.idcliente
                LEFT JOIN dbo.ALFAGO_BASE_CONFIG cfg ON cfg.IdBase = b.id
                WHERE (@SuperAdmin = 1 OR UPPER(LTRIM(RTRIM(ISNULL(b.idcliente, '')))) = UPPER(@IdCliente))
                ORDER BY b.nombre, b.id;
                """, new { Email = email, user.IdCliente, user.SuperAdmin }, cancellationToken: ct))).ToList();

            if (accesses.Count == 0 && request.IdBase is null)
                return Fail("ALFAGO_NO_HABILITADO", "Este email no tiene Alfa GO habilitado.", StatusCodes.Status403Forbidden);

            CentralAccess? access;
            if (request.IdBase is null)
            {
                if (accesses.Count > 1)
                    return Fail("BASE_REQUIERE_SELECCION", "Elegí la base en la que querés ingresar.", StatusCodes.Status409Conflict,
                        email, null, null, accesses.Select(ToBaseReference).ToArray(), user.SuperAdmin);
                access = accesses[0];
            }
            else
            {
                access = accesses.FirstOrDefault(x => x.IdBase == request.IdBase.Value);
                if (access is null)
                {
                    var requestedBase = await central.QuerySingleOrDefaultAsync<CentralAccess>(new CommandDefinition("""
                        SELECT TOP (1) @Email AS Email, b.id AS IdBase, CAST(1 AS bit) AS Activo,
                               LTRIM(RTRIM(ISNULL(b.idcliente, ''))) AS IdCliente,
                               ISNULL(b.nombre, '') AS NombreBase,
                               ISNULL(c.nombre, '') AS Cliente,
                               CAST(CASE WHEN cfg.IdBase IS NULL THEN 0 ELSE 1 END AS bit) AS Configurada,
                               CAST(ISNULL(cfg.Habilitado, 0) AS bit) AS BaseHabilitada,
                               ISNULL(cfg.VersionApi, '') AS VersionApi,
                               ISNULL(cfg.Ddns, '') AS Ddns
                        FROM dbo.bases b
                        LEFT JOIN dbo.Clientes c ON c.idcliente = b.idcliente
                        LEFT JOIN dbo.ALFAGO_BASE_CONFIG cfg ON cfg.IdBase = b.id
                        WHERE b.id = @IdBase;
                        """, new { Email = email, IdBase = request.IdBase.Value }, cancellationToken: ct));
                    if (requestedBase is null)
                        return Fail("BASE_NO_AUTORIZADA", "La base solicitada no existe.", StatusCodes.Status403Forbidden,
                            email, request.IdBase, superAdmin: user.SuperAdmin);
                    if (!requestedBase.Configurada)
                        return Fail("BASE_SIN_CONFIGURAR", "La base no tiene configuración de Alfa GO.", StatusCodes.Status503ServiceUnavailable,
                            email, request.IdBase, ToBaseReference(requestedBase), superAdmin: user.SuperAdmin);
                    if (!requestedBase.BaseHabilitada)
                        return Fail("BASE_NO_HABILITADA", "Alfa GO no está habilitado para esta base.", StatusCodes.Status403Forbidden,
                            email, request.IdBase, ToBaseReference(requestedBase), superAdmin: user.SuperAdmin);
                    return Fail("BASE_NO_AUTORIZADA", "El usuario no está autorizado para la base solicitada.", StatusCodes.Status403Forbidden,
                        email, request.IdBase, ToBaseReference(requestedBase), superAdmin: user.SuperAdmin);
                }
            }

            if (!access.Configurada)
                return Fail("BASE_SIN_CONFIGURAR", "La base no tiene configuración de Alfa GO.", StatusCodes.Status503ServiceUnavailable,
                    email, access.IdBase, ToBaseReference(access), superAdmin: user.SuperAdmin);
            if (!access.BaseHabilitada)
                return Fail("BASE_NO_HABILITADA", "Alfa GO no está habilitado para esta base.", StatusCodes.Status403Forbidden,
                    email, access.IdBase, ToBaseReference(access), superAdmin: user.SuperAdmin);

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
                return Fail("USUARIO_REQUIERE_LOGIN_SISTEMA", "Este email no tiene un usuario asociado en esta base.",
                    StatusCodes.Status401Unauthorized, email, access.IdBase,
                    new AlfaGoBaseReferenceDto { IdBase = access.IdBase, IdCliente = access.IdCliente.Trim(), Nombre = access.NombreBase.Trim() },
                    superAdmin: user.SuperAdmin);
            if (!await HasPermissionAsync(local, localUser.Usuario, ct))
                return Fail("PERMISO_ALFAGO_DENEGADO", "El usuario no tiene habilitado Alfa GO en esta base.", StatusCodes.Status403Forbidden);
            var vendedor = await LoadVendedorAsync(local, localUser.IdVendedor, ct);

            return (await CreateSessionAsync(central, email, user, access, localUser, vendedor, ct), null);
        }
        catch (SqlException ex)
        {
            await events.LogErrorAsync("AlfaGo", "Login", ex, "No se pudo validar el acceso de Alfa GO.",
                new { Email = email }, AppEventSeverity.Error, ct);
            return Fail("SERVICIO_NO_DISPONIBLE", "No se pudo validar el acceso de Alfa GO en este momento.", StatusCodes.Status503ServiceUnavailable);
        }
    }

    public async Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginSistemaAsync(AlfaGoLoginSistemaRequest request, CancellationToken ct = default)
    {
        var login = ResolveLoginIdentifier(request?.Login, request?.Email);
        var email = login.ToLowerInvariant();
        var usuario = (request?.Usuario ?? string.Empty).Trim();
        if (!IsLoginIdentifier(login) || request?.IdBase <= 0 || string.IsNullOrWhiteSpace(usuario) || string.IsNullOrWhiteSpace(request?.Password))
            return Fail("CREDENCIALES_INVALIDAS", "El email, usuario o contraseña no son válidos.", StatusCodes.Status401Unauthorized);

        try
        {
            await using var central = new SqlConnection(CentralConnectionString);
            await central.OpenAsync(ct);
            var schemaReady = await central.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ALFAGO_ACCESO', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_BASE_CONFIG', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_CLIENTE_CONFIG', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_SESIONES', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
                """, cancellationToken: ct));
            if (!schemaReady)
                return Fail("ALFAGO_NO_CONFIGURADO", "Alfa GO todavía no está configurado en la base central.", StatusCodes.Status503ServiceUnavailable);

            var user = (await LoadCentralUsersAsync(central, BuildLoginIdentifiers(login), ct)).FirstOrDefault();
            if (user is null)
                return Fail("CREDENCIALES_INVALIDAS", "El email o la contraseña no son válidos.", StatusCodes.Status401Unauthorized);
            email = user.UserName.Trim().ToLowerInvariant();

            var access = await central.QuerySingleOrDefaultAsync<CentralAccess>(new CommandDefinition("""
                SELECT TOP (1) @Email AS Email, 1 AS Activo,
                       LTRIM(RTRIM(ISNULL(b.idcliente, ''))) AS IdCliente,
                       ISNULL(b.nombre, '') AS NombreBase,
                       ISNULL(c.nombre, '') AS Cliente,
                       CAST(cfg.Habilitado AS bit) AS BaseHabilitada,
                       ISNULL(cfg.VersionApi, '') AS VersionApi,
                       ISNULL(cfg.Ddns, '') AS Ddns
                FROM dbo.bases b
                LEFT JOIN dbo.Clientes c ON c.idcliente = b.idcliente
                JOIN dbo.ALFAGO_BASE_CONFIG cfg ON cfg.IdBase = b.id AND cfg.Habilitado = 1
                LEFT JOIN dbo.ALFAGO_ACCESO a ON a.IdBase = b.id
                  AND UPPER(LTRIM(RTRIM(a.Email))) = UPPER(@Email) AND a.Activo = 1
                LEFT JOIN dbo.ALFAGO_CLIENTE_CONFIG cc ON UPPER(LTRIM(RTRIM(cc.IdCliente))) = UPPER(LTRIM(RTRIM(b.idcliente)))
                WHERE b.id = @IdBase
                  AND (@SuperAdmin = 1 OR (a.Id IS NOT NULL AND cc.Habilitado = 1
                      AND UPPER(LTRIM(RTRIM(ISNULL(b.idcliente, '')))) = UPPER(@IdCliente)));
                """, new { Email = email, request.IdBase, user.IdCliente, user.SuperAdmin }, cancellationToken: ct));
            if (access is null || !access.Activo)
                return Fail("BASE_NO_AUTORIZADA", "El email no está autorizado para la base solicitada.", StatusCodes.Status403Forbidden, superAdmin: user.SuperAdmin);
            if (!user.SuperAdmin && !string.Equals(access.IdCliente, user.IdCliente, StringComparison.OrdinalIgnoreCase))
                return Fail("CLIENTE_INVALIDO", "El usuario no pertenece al cliente de la base asignada.", StatusCodes.Status403Forbidden);

            if (!access.BaseHabilitada)
                return Fail("BASE_NO_HABILITADA", "Alfa GO no está habilitado para esta base.", StatusCodes.Status403Forbidden);

            var baseInfo = await central.QuerySingleOrDefaultAsync<CentralBaseCredentials>(new CommandDefinition("""
                SELECT ISNULL(dbserver, '') AS DbServer, ISNULL(dbname, '') AS DbName,
                       ISNULL(dbuser, '') AS DbUser, ISNULL(dbpassword, '') AS DbPassword
                FROM dbo.bases WHERE id = @IdBase;
                """, new { request.IdBase }, cancellationToken: ct));
            if (baseInfo is null || string.IsNullOrWhiteSpace(baseInfo.DbServer) || string.IsNullOrWhiteSpace(baseInfo.DbName))
                return Fail("BASE_SIN_CONFIGURAR", "La base no tiene configurada su conexión.", StatusCodes.Status503ServiceUnavailable);

            await using var local = new SqlConnection(BuildConnectionString(baseInfo));
            await local.OpenAsync(ct);
            var localUser = await LoadSystemUserAsync(local, usuario, ct);
            if (localUser is null || !VerifyPassword(request.Password, localUser.Password))
                return Fail("CREDENCIALES_SISTEMA_INVALIDAS", "El usuario o la contraseña del sistema no son válidos.", StatusCodes.Status401Unauthorized);
            if (!await HasPermissionAsync(local, localUser.Usuario, ct))
                return Fail("PERMISO_ALFAGO_DENEGADO", "El usuario no tiene habilitado Alfa GO en esta base.", StatusCodes.Status403Forbidden);
            var vendedor = await LoadVendedorAsync(local, localUser.IdVendedor, ct);
            return (await CreateSessionAsync(central, email, user, access,
                new LocalUser { Usuario = localUser.Usuario, IdVendedor = localUser.IdVendedor, Activo = true, EsGrupo = false }, vendedor, ct), null);
        }
        catch (SqlException ex)
        {
            await events.LogErrorAsync("AlfaGo", "LoginSistema", ex, "No se pudo validar el usuario legacy de Alfa GO.",
                new { Email = email, Usuario = usuario, request.IdBase }, AppEventSeverity.Error, ct);
            return Fail("SERVICIO_NO_DISPONIBLE", "No se pudo validar el acceso de Alfa GO en este momento.", StatusCodes.Status503ServiceUnavailable);
        }
    }

    public async Task<(AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure)> LoginVendedorAsync(AlfaGoLoginVendedorRequest request, CancellationToken ct = default)
    {
        var token = (request?.AccessToken ?? string.Empty).Trim();
        var usuario = (request?.Usuario ?? string.Empty).Trim();
        var vendedorId = (request?.Vendedor ?? string.Empty).Trim();
        if (token.Length < 32 || request?.IdBase <= 0 || usuario.Length == 0 || vendedorId.Length == 0 || string.IsNullOrWhiteSpace(request?.Password))
            return Fail("CREDENCIALES_VENDEDOR_INVALIDAS", "El usuario, vendedor o contraseña no son válidos.", StatusCodes.Status401Unauthorized);

        try
        {
            await using var central = new SqlConnection(CentralConnectionString);
            await central.OpenAsync(ct);
            var schemaReady = await central.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ALFAGO_SESIONES', N'U') IS NOT NULL
                                  AND OBJECT_ID(N'dbo.ALFAGO_BASE_CONFIG', N'U') IS NOT NULL THEN 1 ELSE 0 END AS bit);
                """, cancellationToken: ct));
            if (!schemaReady)
                return Fail("ALFAGO_NO_CONFIGURADO", "Alfa GO todavía no está configurado en la base central.", StatusCodes.Status503ServiceUnavailable);

            var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            var session = await central.QuerySingleOrDefaultAsync<AlfaGoSession>(new CommandDefinition("""
                SELECT TOP (1) s.Email, s.IdCliente, s.IdBase, s.UsuarioLocal, s.SuperAdmin, s.ExpiraUtc, s.Revocada,
                       ISNULL(b.nombre, '') AS NombreBase, ISNULL(c.nombre, '') AS Cliente,
                       CAST(cfg.Habilitado AS bit) AS BaseHabilitada,
                       ISNULL(cfg.VersionApi, '') AS VersionApi, ISNULL(cfg.Ddns, '') AS Ddns
                FROM dbo.ALFAGO_SESIONES s
                JOIN dbo.bases b ON b.id = s.IdBase
                LEFT JOIN dbo.Clientes c ON c.idcliente = b.idcliente
                LEFT JOIN dbo.ALFAGO_BASE_CONFIG cfg ON cfg.IdBase = s.IdBase
                WHERE s.TokenHash = @TokenHash;
                """, new { TokenHash = tokenHash }, cancellationToken: ct));
            if (session is null || session.Revocada || session.ExpiraUtc <= DateTime.UtcNow || session.IdBase != request.IdBase
                || !string.Equals(session.UsuarioLocal, usuario, StringComparison.OrdinalIgnoreCase))
                return Fail("SESION_INVALIDA", "La sesión de Alfa GO no es válida o ya venció.", StatusCodes.Status401Unauthorized);
            if (!session.BaseHabilitada)
                return Fail("BASE_NO_HABILITADA", "Alfa GO no está habilitado para esta base.", StatusCodes.Status403Forbidden);

            var baseInfo = await central.QuerySingleOrDefaultAsync<CentralBaseCredentials>(new CommandDefinition("""
                SELECT ISNULL(dbserver, '') AS DbServer, ISNULL(dbname, '') AS DbName,
                       ISNULL(dbuser, '') AS DbUser, ISNULL(dbpassword, '') AS DbPassword
                FROM dbo.bases WHERE id = @IdBase;
                """, new { request.IdBase }, cancellationToken: ct));
            if (baseInfo is null || string.IsNullOrWhiteSpace(baseInfo.DbServer) || string.IsNullOrWhiteSpace(baseInfo.DbName))
                return Fail("BASE_SIN_CONFIGURAR", "La base no tiene configurada su conexión.", StatusCodes.Status503ServiceUnavailable);

            await using var local = new SqlConnection(BuildConnectionString(baseInfo));
            await local.OpenAsync(ct);
            if (!await HasPermissionAsync(local, usuario, ct))
                return Fail("PERMISO_ALFAGO_DENEGADO", "El usuario no tiene habilitado Alfa GO en esta base.", StatusCodes.Status403Forbidden);
            var vendedor = await LoadVendedorWithPasswordAsync(local, vendedorId, ct);
            if (vendedor is null || !VerifyPassword(request.Password, vendedor.Password))
                return Fail("CREDENCIALES_VENDEDOR_INVALIDAS", "El código o la contraseña del vendedor no son válidos.", StatusCodes.Status401Unauthorized);

            var access = new CentralAccess
            {
                Email = session.Email, IdBase = session.IdBase, Activo = true, IdCliente = session.IdCliente,
                NombreBase = session.NombreBase, Cliente = session.Cliente, BaseHabilitada = true,
                VersionApi = session.VersionApi, Ddns = session.Ddns
            };
            var user = new CentralUser { UserName = session.Email, IdCliente = session.IdCliente };
            var localUser = new LocalUser { Usuario = session.UsuarioLocal, Activo = true, EsGrupo = false };
            return (await CreateSessionAsync(central, session.Email, user, access, localUser,
                new AlfaGoVendedorDto { Id = vendedor.Id, Nombre = vendedor.Nombre }, ct), null);
        }
        catch (SqlException ex)
        {
            await events.LogErrorAsync("AlfaGo", "LoginVendedor", ex, "No se pudo validar el vendedor de Alfa GO.",
                new { request.IdBase, request.Usuario, request.Vendedor }, AppEventSeverity.Error, ct);
            return Fail("SERVICIO_NO_DISPONIBLE", "No se pudo validar el acceso de Alfa GO en este momento.", StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static Task<LocalUser?> LoadLocalUserAsync(SqlConnection cn, string email, CancellationToken ct)
        => cn.QuerySingleOrDefaultAsync<LocalUser>(new CommandDefinition("""
            SELECT TOP (1)
                LTRIM(RTRIM(u.NOMBRE)) AS Usuario,
                LTRIM(RTRIM(ISNULL(u.IDVENDEDOR, ''))) AS IdVendedor,
                CAST(CASE WHEN ISNULL(u.Activo, 1) = 1 THEN 1 ELSE 0 END AS bit) AS Activo,
                CAST(CASE WHEN ISNULL(u.EsGrupo, 0) = 1 THEN 1 ELSE 0 END AS bit) AS EsGrupo
            FROM dbo.TA_USUARIOS u
            WHERE UPPER(LTRIM(RTRIM(ISNULL(u.SISTEMA, '')))) = @Sistema
              AND LOWER(LTRIM(RTRIM(ISNULL(u.email_de, '')))) = LOWER(LTRIM(RTRIM(@Email)))
              AND ISNULL(u.Activo, 1) = 1
              AND ISNULL(u.EsGrupo, 0) = 0
            ORDER BY u.NOMBRE;
            """, new { Email = email, Sistema = SystemCode }, cancellationToken: ct));

    private static async Task<AlfaGoVendedorDto?> LoadVendedorAsync(SqlConnection cn, string idVendedor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idVendedor))
            return null;
        return await cn.QuerySingleOrDefaultAsync<AlfaGoVendedorDto>(new CommandDefinition("""
            SELECT TOP (1)
                LTRIM(RTRIM(IdVendedor)) AS Id,
                LTRIM(RTRIM(Nombre)) AS Nombre
            FROM dbo.V_TA_VENDEDORES
            WHERE LTRIM(RTRIM(IdVendedor)) = LTRIM(RTRIM(@IdVendedor));
            """, new { IdVendedor = idVendedor }, cancellationToken: ct));
    }

    private static Task<VendedorWithPassword?> LoadVendedorWithPasswordAsync(SqlConnection cn, string idVendedor, CancellationToken ct)
        => cn.QuerySingleOrDefaultAsync<VendedorWithPassword>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(IdVendedor)) AS Id,
                           LTRIM(RTRIM(ISNULL(Nombre, ''))) AS Nombre,
                           LTRIM(RTRIM(ISNULL(clave, ''))) AS Password
            FROM dbo.V_TA_VENDEDORES
            WHERE LTRIM(RTRIM(IdVendedor)) = LTRIM(RTRIM(@IdVendedor));
            """, new { IdVendedor = idVendedor }, cancellationToken: ct));

    private static Task<SystemUser?> LoadSystemUserAsync(SqlConnection cn, string usuario, CancellationToken ct)
        => cn.QuerySingleOrDefaultAsync<SystemUser>(new CommandDefinition("""
            SELECT TOP (1)
                LTRIM(RTRIM(u.NOMBRE)) AS Usuario,
                LTRIM(RTRIM(ISNULL(u.PASSWORD, ''))) AS Password,
                LTRIM(RTRIM(ISNULL(u.IDVENDEDOR, ''))) AS IdVendedor
            FROM dbo.TA_USUARIOS u
            WHERE UPPER(LTRIM(RTRIM(ISNULL(u.NOMBRE, '')))) = UPPER(LTRIM(RTRIM(@Usuario)))
              AND UPPER(LTRIM(RTRIM(ISNULL(u.SISTEMA, '')))) = @Sistema
              AND ISNULL(u.Activo, 1) = 1
              AND ISNULL(u.EsGrupo, 0) = 0;
            """, new { Usuario = usuario, Sistema = SystemCode }, cancellationToken: ct));

    private static async Task<AlfaGoLoginResponse> CreateSessionAsync(
        SqlConnection central,
        string email,
        CentralUser user,
        CentralAccess access,
        LocalUser localUser,
        AlfaGoVendedorDto? vendedor,
        CancellationToken ct)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var expires = DateTime.UtcNow.Add(SessionDuration);
        await central.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.ALFAGO_SESIONES (TokenHash, Email, IdCliente, IdBase, UsuarioLocal, SuperAdmin, ExpiraUtc)
            VALUES (@TokenHash, @Email, @IdCliente, @IdBase, @UsuarioLocal, @SuperAdmin, @ExpiraUtc);
            """, new { TokenHash = tokenHash, Email = email, access.IdBase,
                IdCliente = access.IdCliente.Trim(), UsuarioLocal = localUser.Usuario,
                SuperAdmin = user.SuperAdmin, ExpiraUtc = expires }, cancellationToken: ct));

        return new AlfaGoLoginResponse
        {
            AccessToken = token,
            ExpiresAtUtc = expires,
            Email = email,
            Usuario = localUser.Usuario,
            IdCliente = access.IdCliente.Trim(),
            Cliente = access.Cliente.Trim(),
            Vendedor = vendedor,
            Base = new AlfaGoBaseSessionDto
            {
                IdBase = access.IdBase,
                Nombre = access.NombreBase.Trim(),
                VersionApi = access.VersionApi.Trim(),
                Ddns = string.IsNullOrWhiteSpace(access.Ddns)
                    ? AlfaGoApiDefaults.BuildUrl(access.VersionApi)
                    : access.Ddns.Trim()
            }
        };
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

    private static bool IsLoginIdentifier(string email)
        => email.Length is >= 1 and <= 200
           && !email.Any(char.IsWhiteSpace);

    private static string ResolveLoginIdentifier(string? login, string? email)
        => !string.IsNullOrWhiteSpace(login) ? login.Trim() : (email ?? string.Empty).Trim();

    private bool VerifyPassword(string provided, string stored)
    {
        var plain = (provided ?? string.Empty).Trim();
        var saved = (stored ?? string.Empty).Trim();
        return passwordVerifier.Verify(plain, saved)
            || string.Equals(passwordCodec.Decode(saved), plain, StringComparison.Ordinal)
            || string.Equals(saved, passwordCodec.Encode(plain), StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> BuildLoginIdentifiers(string identifier)
    {
        var normalized = identifier.Trim().ToLowerInvariant();
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { normalized };
        var at = normalized.IndexOf('@');
        if (at > 0)
            values.Add(normalized[..at]);
        else if (normalized.Length > 0)
            values.Add($"{normalized}@{normalized}");
        return values.ToArray();
    }

    private static async Task<IReadOnlyList<CentralUser>> LoadCentralUsersAsync(SqlConnection central, IReadOnlyList<string> identifiers, CancellationToken ct)
    {
        var rows = await central.QueryAsync<CentralUser>(new CommandDefinition("""
            SELECT [user] AS UserName, ISNULL(password, '') AS Password,
                   LTRIM(RTRIM(ISNULL(u.idcliente, ''))) AS IdCliente,
                   CAST(ISNULL(c.superadmin, 0) AS bit) AS SuperAdmin
            FROM dbo.users u
            LEFT JOIN dbo.clientes c ON c.idcliente = u.idcliente
            WHERE LOWER(LTRIM(RTRIM([user]))) IN @Identifiers;
            """, new { Identifiers = identifiers }, cancellationToken: ct));
        return rows.ToArray();
    }

    private static (AlfaGoLoginResponse? Response, AlfaGoLoginFailure? Failure) Fail(
        string code,
        string message,
        int status,
        string? email = null,
        int? idBase = null,
        AlfaGoBaseReferenceDto? @base = null,
        IReadOnlyList<AlfaGoBaseReferenceDto>? bases = null,
        bool? superAdmin = null)
        => (null, new AlfaGoLoginFailure(code, message, status, email, idBase, @base, bases, superAdmin));

    private static AlfaGoBaseReferenceDto ToBaseReference(CentralAccess access)
        => new()
        {
            IdBase = access.IdBase,
            IdCliente = access.IdCliente.Trim(),
            Nombre = access.NombreBase.Trim(),
            VersionApi = access.VersionApi.Trim(),
            Ddns = string.IsNullOrWhiteSpace(access.Ddns)
                ? AlfaGoApiDefaults.BuildUrl(access.VersionApi)
                : access.Ddns.Trim()
        };

    private sealed class CentralUser { public string UserName { get; init; } = ""; public string Password { get; init; } = ""; public string IdCliente { get; init; } = ""; public bool SuperAdmin { get; init; } }
    private sealed class CentralAccess { public string Email { get; init; } = ""; public int IdBase { get; init; } public bool Activo { get; init; } public string IdCliente { get; init; } = ""; public string NombreBase { get; init; } = ""; public string Cliente { get; init; } = ""; public bool Configurada { get; init; } public bool BaseHabilitada { get; init; } public string VersionApi { get; init; } = ""; public string Ddns { get; init; } = ""; }
    private sealed class CentralBaseCredentials { public string DbServer { get; init; } = ""; public string DbName { get; init; } = ""; public string DbUser { get; init; } = ""; public string DbPassword { get; init; } = ""; }
    private sealed class LocalUser { public string Usuario { get; init; } = ""; public string IdVendedor { get; init; } = ""; public bool Activo { get; init; } public bool EsGrupo { get; init; } }
    private sealed class SystemUser { public string Usuario { get; init; } = ""; public string Password { get; init; } = ""; public string IdVendedor { get; init; } = ""; }
    private sealed class VendedorWithPassword { public string Id { get; init; } = ""; public string Nombre { get; init; } = ""; public string Password { get; init; } = ""; }
    private sealed class AlfaGoSession { public string Email { get; init; } = ""; public string IdCliente { get; init; } = ""; public int IdBase { get; init; } public string UsuarioLocal { get; init; } = ""; public bool SuperAdmin { get; init; } public DateTime ExpiraUtc { get; init; } public bool Revocada { get; init; } public string NombreBase { get; init; } = ""; public string Cliente { get; init; } = ""; public bool BaseHabilitada { get; init; } public string VersionApi { get; init; } = ""; public string Ddns { get; init; } = ""; }
}
