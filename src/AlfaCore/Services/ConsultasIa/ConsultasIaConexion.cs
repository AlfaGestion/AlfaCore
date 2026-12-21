using System.Collections.Concurrent;
using System.Security.Cryptography;
using AlfaCore.Compartido;
using AlfaCore.Dir.Infra;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Conexión de DATOS del Asistente IA. Toma la base activa de la sesión y se conecta SOLO con el login de solo lectura
/// de esa base (mcp_ro_&lt;idbase&gt;, ALFA_CENTRAL.MCP_BASE, clave cifrada con DPAPI desde Administrar). Nunca usa el usuario
/// SQL de la sesión: ese login solo puede leer el esquema dir e insertar en IA_LOG_CONSULTAS.
/// Si no hay base en la sesión, la base no está habilitada o la clave no se puede leer, corta con un mensaje para el usuario.
/// El historial de la pantalla (CONSULTAS_IA_*) no pasa por acá: lo graba AlfaCore con la conexión normal.
/// </summary>
public sealed class ConsultasIaConexionResolver(IConfiguration configuration, ISessionService session, ILogger<ConsultasIaConexionResolver> log)
    : IConexionResolver
{
    /// <summary>Cuánto se recuerda la conexión resuelta: dar de baja la base corta las consultas en menos de este tiempo.</summary>
    public static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);

    /// <summary>La base no está habilitada en MCP_BASE: la pantalla ofrece pedir la prueba en lugar de mostrar un error.</summary>
    public const string NoHabilitada = "Esta base no está habilitada para el Asistente IA. Consultá con ALFA NET.";
    private static readonly ConcurrentDictionary<int, (DateTime Hasta, string? Conexion, string? Error)> Cache = new();

    public async Task<string> GetConnectionStringAsync(CancellationToken ct)
    {
        var (cs, error) = await ResolverAsync(ct);
        return cs ?? throw new ToolUserException(error!);
    }

    /// <summary>Conexión o motivo por el que no se puede consultar (para mostrarlo al entrar a la pantalla).</summary>
    public async Task<(string? Conexion, string? Error)> ResolverAsync(CancellationToken ct)
    {
        var idBase = session.GetActiveSession()?.BaseId ?? 0;
        if (idBase <= 0)
            return (null, "No hay una base activa en la sesión. Entrá a una base para usar el Asistente IA.");
        if (Cache.TryGetValue(idBase, out var hit) && hit.Hasta > DateTime.UtcNow)
            return (hit.Conexion, hit.Error);

        var r = await LeerAsync(idBase, ct);
        Cache[idBase] = (DateTime.UtcNow + Vigencia, r.Conexion, r.Error);
        return r;
    }

    /// <summary>Olvida lo resuelto (por ejemplo, después de habilitar la base desde Administrar).</summary>
    public static void Olvidar(int idBase) => Cache.TryRemove(idBase, out _);

    private async Task<(string? Conexion, string? Error)> LeerAsync(int idBase, CancellationToken ct)
    {
        var central = configuration.GetConnectionString("AlfaCentral");
        if (string.IsNullOrWhiteSpace(central))
            return (null, "El Asistente IA necesita la conexión central de ALFA NET y este servidor no la tiene configurada.");

        BaseMcp? b;
        try
        {
            await using var cn = new SqlConnection(central);
            await cn.OpenAsync(ct);
            b = await cn.QuerySingleOrDefaultAsync<BaseMcp>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.MCP_BASE', N'U') IS NULL
                    SELECT TOP (0) CAST(0 AS bit) AS Habilitada, CAST(N'' AS nvarchar(128)) AS UsuarioSql, CAST(N'' AS nvarchar(max)) AS ClaveCifrada,
                           CAST(N'' AS nvarchar(200)) AS Servidor, CAST(N'' AS nvarchar(200)) AS BaseDatos;
                ELSE
                    SELECT mb.Habilitada, mb.UsuarioSql, mb.ClaveCifrada, LTRIM(RTRIM(b.dbserver)) AS Servidor, LTRIM(RTRIM(b.dbname)) AS BaseDatos
                    FROM dbo.MCP_BASE mb JOIN dbo.bases b ON b.id = mb.IdBase
                    WHERE mb.IdBase = @idBase;
                """, new { idBase }, cancellationToken: ct));
        }
        catch (SqlException ex)
        {
            log.LogWarning(ex, "Asistente IA: no se pudo leer MCP_BASE de la base {IdBase}.", idBase);
            return (null, "No se pudo verificar la habilitación de la base en la central de ALFA NET. Probá de nuevo en unos minutos.");
        }

        return Armar(idBase, b, log);
    }

    internal static (string? Conexion, string? Error) Armar(int idBase, BaseMcp? b, ILogger? log = null)
    {
        if (b is not { Habilitada: true })
            return (null, NoHabilitada);

        // Solo el login propio de solo lectura de esta base: cualquier otro usuario registrado se rechaza.
        var login = ClaveBaseMcp.NombreLogin(idBase);
        if (!string.Equals((b.UsuarioSql ?? string.Empty).Trim(), login, StringComparison.OrdinalIgnoreCase))
            return (null, $"La base está habilitada con un usuario que no es el de solo lectura ({login}). Hay que volver a habilitarla desde Administrar.");
        if (string.IsNullOrWhiteSpace(b.Servidor) || string.IsNullOrWhiteSpace(b.BaseDatos))
            return (null, "La base no tiene servidor o nombre registrados en la central. Consultá con ALFA NET.");
        if (!ClaveBaseMcp.EstaCifrada(b.ClaveCifrada))
            return (null, "La clave de solo lectura de esta base no se generó desde Administrar. Hay que volver a habilitarla desde Administrar.");

        string clave;
        try
        {
            clave = ClaveBaseMcp.Descifrar(b.ClaveCifrada!);
        }
        catch (InvalidOperationException ex)
        {
            // Llave común (ALFACORE_LLAVE_COMUN) que falta o está mal cargada en este servidor.
            log?.LogError(ex, "Asistente IA: no se pudo usar la llave común para la clave de {Login}.", login);
            return (null, "Este servidor no tiene bien cargada la llave común del Asistente IA. Consultá con ALFA NET.");
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException or FormatException)
        {
            log?.LogError(ex, "Asistente IA: no se pudo descifrar la clave de {Login} (se habilitó en otro servidor?).", login);
            return ClaveBaseMcp.EstaCifradaConLlaveComun(b.ClaveCifrada)
                ? (null, "La llave común de este servidor no coincide con la del servidor donde se habilitó la base. Consultá con ALFA NET.")
                : (null, "La base se habilitó para el Asistente IA desde otro servidor. Hay que volver a habilitarla desde Administrar en este servidor.");
        }

        return (new SqlConnectionStringBuilder
        {
            DataSource = b.Servidor,
            InitialCatalog = b.BaseDatos,
            UserID = login,
            Password = clave,
            TrustServerCertificate = true,
            Encrypt = false,
            ApplicationName = "AlfaCore.ConsultasIa",
            ConnectTimeout = 15
        }.ConnectionString, null);
    }

    internal sealed class BaseMcp
    {
        public bool Habilitada { get; set; }
        public string? UsuarioSql { get; set; }
        public string? ClaveCifrada { get; set; }
        public string? Servidor { get; set; }
        public string? BaseDatos { get; set; }
    }
}

/// <summary>Quién consulta, para IA_LOG_CONSULTAS: el usuario de AlfaCore, marcado como web.</summary>
public sealed class ConsultasIaUsuarioContext(IAppUserSessionService usuario) : IMcpUserContext
{
    public string UserName => "web:" + usuario.GetCurrentUserName("desconocido").Trim();
}
