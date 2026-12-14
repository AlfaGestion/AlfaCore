using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed record AlfaGoApiSessionResolution(bool Ok, string Code, string Message, string? CorrelationId = null)
{
    public static AlfaGoApiSessionResolution Success() => new(true, string.Empty, string.Empty);
}

/// <summary>Resuelve el token emitido por /api/alfago/login para requests sin circuito Blazor.</summary>
public sealed class AlfaGoApiSessionResolver(
    IConfiguration configuration,
    ISessionService sessions,
    IAppUserSessionService users,
    IAppEventService events)
{
    private const string SystemCode = "CN000PR";
    private const string PermissionKey = "D015-WEB-ALFAGO";

    public async Task<AlfaGoApiSessionResolution> ActivateAsync(string token, string endpoint, string? tc = null,
        string? idComprobante = null, CancellationToken ct = default)
    {
        token = (token ?? string.Empty).Trim();
        var trace = new ApiTrace(
            token.Length >= 6 ? token[^6..] : token,
            endpoint,
            tc?.Trim() ?? string.Empty,
            idComprobante?.Trim() ?? string.Empty);
        if (token.Length < 32)
            return await FalloAsync("TOKEN_INVALIDO", "El token de Alfa GO no es válido.", trace, ct);

        var centralConnection = configuration.GetConnectionString("AlfaCentral");
        if (string.IsNullOrWhiteSpace(centralConnection))
        {
            var incident = await events.LogErrorAsync("AlfaGo", "ResolverApi",
                new InvalidOperationException("Falta ConnectionStrings:AlfaCentral."),
                "No se pudo validar la sesión de Alfa GO: falta la conexión central.", ct: ct);
            return new(false, "SERVICIO_NO_CONFIGURADO", "No está configurada la conexión central.", incident);
        }

        try
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            await using var central = new SqlConnection(centralConnection);
            await central.OpenAsync(ct);

            var session = await central.QuerySingleOrDefaultAsync<SessionRow>(new CommandDefinition("""
                SELECT TOP (1)
                    s.Email, s.IdCliente, s.IdBase, s.UsuarioLocal, s.SuperAdmin, s.ExpiraUtc, s.Revocada,
                    ISNULL(b.nombre, '') NombreBase, ISNULL(c.nombre, '') Cliente,
                    CAST(ISNULL(cfg.Habilitado, 0) AS bit) BaseHabilitada
                FROM dbo.ALFAGO_SESIONES s
                INNER JOIN dbo.bases b ON b.id = s.IdBase
                LEFT JOIN dbo.Clientes c ON c.idcliente = b.idcliente
                LEFT JOIN dbo.ALFAGO_BASE_CONFIG cfg ON cfg.IdBase = s.IdBase
                WHERE s.TokenHash = @Hash;
                """, new { Hash = hash }, cancellationToken: ct));

            if (session is null || session.Revocada || session.ExpiraUtc <= DateTime.UtcNow)
                return await FalloAsync("TOKEN_INVALIDO", "El token de Alfa GO no es válido.", trace with { IdBaseResuelto = session?.IdBase ?? 0, IdClienteResuelto = session?.IdCliente?.Trim() ?? string.Empty }, ct);
            if (!session.BaseHabilitada)
                return await FalloAsync("BASE_NO_AUTORIZADA", "La base no está autorizada para Alfa GO.", trace with { IdBaseResuelto = session.IdBase, IdClienteResuelto = session.IdCliente.Trim() }, ct);

            var baseInfo = await central.QuerySingleOrDefaultAsync<BaseRow>(new CommandDefinition("""
                SELECT ISNULL(dbserver, '') DbServer, ISNULL(dbname, '') DbName,
                       ISNULL(dbuser, '') DbUser, ISNULL(dbpassword, '') DbPassword
                FROM dbo.bases WHERE id = @IdBase;
                """, new { session.IdBase }, cancellationToken: ct));
            if (baseInfo is null || string.IsNullOrWhiteSpace(baseInfo.DbServer) || string.IsNullOrWhiteSpace(baseInfo.DbName))
                return await FalloAsync("BASE_NO_AUTORIZADA", "La base no está autorizada para Alfa GO.", trace with { IdBaseResuelto = session.IdBase, IdClienteResuelto = session.IdCliente.Trim() }, ct);

            var connectionString = BuildConnectionString(baseInfo);
            await using var local = new SqlConnection(connectionString);
            await local.OpenAsync(ct);
            var permitido = await local.ExecuteScalarAsync<bool>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS', N'U') IS NULL
                    SELECT CAST(0 AS bit);
                ELSE
                    SELECT CAST(CASE WHEN EXISTS (
                        SELECT 1 FROM dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS
                        WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(LTRIM(RTRIM(@Usuario)))
                          AND UPPER(LTRIM(RTRIM(Sistema))) = @Sistema
                          AND UPPER(LTRIM(RTRIM(Clave))) = @Clave
                    ) THEN 1 ELSE 0 END AS bit);
                """, new { Usuario = session.UsuarioLocal, Sistema = SystemCode, Clave = PermissionKey }, cancellationToken: ct));
            if (!permitido)
                return await FalloAsync("PERMISO_DENEGADO", "El usuario no tiene habilitado Alfa GO en esta base.", trace with { IdBaseResuelto = session.IdBase, IdClienteResuelto = session.IdCliente.Trim() }, ct);

            var idSesion = SessionDto.BuildGuidFromBaseId(session.IdBase);
            sessions.SetWebhookOverride(new SessionDto
            {
                Id = idSesion, BaseId = session.IdBase, Nombre = session.NombreBase.Trim(),
                Servidor = baseInfo.DbServer.Trim(), BaseDatos = baseInfo.DbName.Trim(),
                Usuario = baseInfo.DbUser.Trim(), Password = baseInfo.DbPassword,
                TrustServerCertificate = true, Activa = true
            });
            users.AdoptInternalUser(new AppUserSessionInfo
            {
                UserName = session.UsuarioLocal.Trim(), Email = session.Email.Trim(), CentralLogin = session.Email.Trim(),
                SystemCode = SystemCode, LoginAt = DateTime.Now, IdCliente = session.IdCliente.Trim(),
                RazonSocial = session.Cliente.Trim(), AuthorizedSessionId = idSesion
            });
            return AlfaGoApiSessionResolution.Success();
        }
        catch (SqlException ex)
        {
            var incident = await events.LogErrorAsync("AlfaGo", "ResolverApi", ex,
                "No se pudo validar la sesión de Alfa GO para la API móvil.",
                trace, ct: ct);
            return new(false, "SERVICIO_NO_DISPONIBLE", "No se pudo validar la sesión de Alfa GO.", incident);
        }
        catch (Exception ex)
        {
            var incident = await events.LogErrorAsync("AlfaGo", "ResolverApi", ex,
                "No se pudo preparar la conexión de Alfa GO para la API móvil.",
                trace, ct: ct);
            return new(false, "SERVICIO_NO_DISPONIBLE", "No se pudo validar la sesión de Alfa GO.", incident);
        }
    }

    private async Task<AlfaGoApiSessionResolution> FalloAsync(string code, string message, object data, CancellationToken ct)
    {
        var incident = await events.LogErrorAsync("AlfaGo", "ResolverApi", new InvalidOperationException(message),
            message, data, ct: ct);
        return new(false, code, message, incident);
    }

    private sealed class SessionRow
    {
        public string Email { get; set; } = string.Empty;
        public string IdCliente { get; set; } = string.Empty;
        public int IdBase { get; set; }
        public string UsuarioLocal { get; set; } = string.Empty;
        public bool SuperAdmin { get; set; }
        public DateTime ExpiraUtc { get; set; }
        public bool Revocada { get; set; }
        public string NombreBase { get; set; } = string.Empty;
        public string Cliente { get; set; } = string.Empty;
        public bool BaseHabilitada { get; set; }
    }

    private sealed record ApiTrace(string TokenUltimos6, string Endpoint, string Tc, string IdComprobante,
        int IdBaseResuelto = 0, string IdClienteResuelto = "");

    private sealed class BaseRow
    {
        public string DbServer { get; set; } = string.Empty;
        public string DbName { get; set; } = string.Empty;
        public string DbUser { get; set; } = string.Empty;
        public string DbPassword { get; set; } = string.Empty;
    }

    private static string BuildConnectionString(BaseRow b) => new SqlConnectionStringBuilder
    {
        DataSource = b.DbServer, InitialCatalog = b.DbName, UserID = b.DbUser, Password = b.DbPassword,
        TrustServerCertificate = true, Encrypt = false, ConnectTimeout = 15, ApplicationName = "AlfaCore.AlfaGo.Api"
    }.ConnectionString;
}
