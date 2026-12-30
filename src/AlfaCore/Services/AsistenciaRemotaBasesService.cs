using System.Net;
using System.Net.Sockets;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IAsistenciaRemotaBasesService
{
    /// <summary>
    /// Solo desde la base de ALFA NET (ConnectionStrings:AlfaGestion): ALFA_CENTRAL.bases tiene los datos de conexión
    /// de todos los clientes y no se muestran desde la base de un cliente.
    /// </summary>
    bool Disponible { get; }
    Task<List<AsistenciaRemotaBaseDto>> GetBasesAsync(string codigo, CancellationToken ct = default);
    Task<string> ObtenerClaveAsync(string codigo, int idBase, string accion, int? idTicket = null, CancellationToken ct = default);
    Task MarcarPrincipalAsync(string codigo, int idBase, CancellationToken ct = default);
}

/// <summary>
/// Tickets &gt; Asistencia remota: bases SQL del cliente. Los datos salen de ALFA_CENTRAL.dbo.bases (los mismos con
/// los que AlfaCore entra a cada base, no se duplican); la marca de cuál es la principal vive en ASIS_BASE_PRINCIPAL
/// de la base de ALFA NET y el estado del túnel en ALFA_CENTRAL.dbo.WG_CLIENTES_ESTADO. Las claves no viajan en los
/// listados: se piden aparte, con el permiso de ver claves, y queda registrado en ASIS_CONEXIONES_LOG.
/// La herramienta de soporte (api/soporte/conexion) usa los métodos estáticos con las cadenas de configuración.
/// </summary>
public sealed class AsistenciaRemotaBasesService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppUserSessionService appUserSession,
    IPermissionService permissions,
    IAppEventService appEvents) : IAsistenciaRemotaBasesService
{
    private const string ModuleName = "AsistenciaRemota";

    public bool Disponible => EsBaseAlfaNet(sessionService.GetConnectionString(), configuration.GetConnectionString("AlfaGestion"),
        appUserSession.CurrentUser?.SuperAdmin == true);

    private string CentralCs => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaCentral'.");

    private string GestionCs
    {
        get
        {
            if (!Disponible)
                throw new InvalidOperationException("Las bases de los clientes solo se ven desde la base de ALFA NET.");
            return sessionService.GetConnectionString();
        }
    }

    private string Usuario => Recortar(appUserSession.GetCurrentUserName(Environment.UserName), 100);

    public async Task<List<AsistenciaRemotaBaseDto>> GetBasesAsync(string codigo, CancellationToken ct = default)
    {
        if (!Disponible)
            return [];
        try
        {
            return await LeerBasesAsync(CentralCs, GestionCs, NormalizarCuenta(codigo), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            const string msg = "No se pudieron leer las bases del cliente.";
            var id = await appEvents.LogErrorAsync(ModuleName, "GetBases", ex, msg, new { codigo }, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(msg, id, ex);
        }
    }

    public async Task<string> ObtenerClaveAsync(string codigo, int idBase, string accion, int? idTicket = null, CancellationToken ct = default)
    {
        if (!await permissions.HasAccessAsync(PermisosWebCatalogo.AsistenciaRemotaClaves, ct))
            throw new InvalidOperationException("No tenés permiso para ver las claves de asistencia remota.");
        var cuenta = NormalizarCuenta(codigo);
        var gestion = GestionCs;
        try
        {
            var (b, clave) = await LeerClaveAsync(CentralCs, cuenta, idBase, ct);
            await RegistrarAsync(gestion, Usuario, cuenta, b,
                accion == AsistenciaRemotaAcciones.CopiarClave ? AsistenciaRemotaAcciones.CopiarClave : AsistenciaRemotaAcciones.VerClave,
                idTicket, ct);
            return clave;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            const string msg = "No se pudo leer la clave de la base.";
            var id = await appEvents.LogErrorAsync(ModuleName, "ObtenerClaveBase", ex, msg, new { codigo, idBase }, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(msg, id, ex);
        }
    }

    public async Task MarcarPrincipalAsync(string codigo, int idBase, CancellationToken ct = default)
    {
        var cuenta = NormalizarCuenta(codigo);
        var gestion = GestionCs;
        try
        {
            var bases = await LeerBasesCentralAsync(CentralCs, cuenta, ct);
            var b = bases.FirstOrDefault(x => x.IdBase == idBase)
                ?? throw new InvalidOperationException("Esa base no es de este cliente.");

            await using var cn = new SqlConnection(gestion);
            await cn.OpenAsync(ct);
            if (!await ExisteTablaAsync(cn, "ASIS_BASE_PRINCIPAL", ct))
                throw new InvalidOperationException("Falta la actualización de Asistencia remota en esta base (tabla ASIS_BASE_PRINCIPAL).");
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.ASIS_BASE_PRINCIPAL SET IdBase = @IdBase, Fecha = GETDATE(), Usuario = @Usuario WHERE Cuenta = @Cuenta;
                IF @@ROWCOUNT = 0
                    INSERT dbo.ASIS_BASE_PRINCIPAL (Cuenta, IdBase, Fecha, Usuario) VALUES (@Cuenta, @IdBase, GETDATE(), @Usuario);
                """, new { Cuenta = cuenta, IdBase = idBase, Usuario }, cancellationToken: ct));
            await RegistrarAsync(gestion, Usuario, cuenta, b, AsistenciaRemotaAcciones.MarcarPrincipal, null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            const string msg = "No se pudo marcar la base principal.";
            var id = await appEvents.LogErrorAsync(ModuleName, "MarcarPrincipal", ex, msg, new { codigo, idBase }, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(msg, id, ex);
        }
    }

    // ---------------------------------------------------------------- acceso a datos (también para api/soporte)

    internal sealed class BaseCentralRow
    {
        public int IdBase { get; set; }
        public string Nombre { get; set; } = string.Empty;
        public string Servidor { get; set; } = string.Empty;
        public string BaseDatos { get; set; } = string.Empty;
        public string Usuario { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
    }

    private sealed class TunelRow
    {
        public string Ip { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public bool Activo { get; set; }
        public DateTime? UltimoContacto { get; set; }
    }

    internal static async Task<List<BaseCentralRow>> LeerBasesCentralAsync(string centralCs, string cuenta, CancellationToken ct)
    {
        await using var cn = new SqlConnection(centralCs);
        var filas = await cn.QueryAsync<BaseCentralRow>(new CommandDefinition("""
            SELECT id AS IdBase, LTRIM(RTRIM(ISNULL(nombre, N''))) AS Nombre, LTRIM(RTRIM(ISNULL(dbserver, N''))) AS Servidor,
                   LTRIM(RTRIM(ISNULL(dbname, N''))) AS BaseDatos, LTRIM(RTRIM(ISNULL(dbuser, N''))) AS Usuario,
                   ISNULL(dbpassword, N'') AS Clave
            FROM dbo.bases
            WHERE LTRIM(RTRIM(idcliente)) = @Cuenta
            ORDER BY id;
            """, new { Cuenta = cuenta }, commandTimeout: 10, cancellationToken: ct));
        return filas.ToList();
    }

    /// <summary>Bases del cliente, sin claves, con la principal primero.</summary>
    internal static async Task<List<AsistenciaRemotaBaseDto>> LeerBasesAsync(string centralCs, string gestionCs, string cuenta, CancellationToken ct)
    {
        var filas = await LeerBasesCentralAsync(centralCs, cuenta, ct);
        if (filas.Count == 0)
            return [];

        int? marcada = null;
        await using (var cn = new SqlConnection(gestionCs))
        {
            await cn.OpenAsync(ct);
            if (await ExisteTablaAsync(cn, "ASIS_BASE_PRINCIPAL", ct))
                marcada = await cn.ExecuteScalarAsync<int?>(new CommandDefinition(
                    "SELECT TOP (1) IdBase FROM dbo.ASIS_BASE_PRINCIPAL WHERE Cuenta = @Cuenta;", new { Cuenta = cuenta }, cancellationToken: ct));
        }

        var bases = filas.Select(f =>
        {
            var ip = AsistenciaRemotaBasesReglas.ExtraerIp(f.Servidor);
            return new AsistenciaRemotaBaseDto
            {
                IdBase = f.IdBase,
                Nombre = f.Nombre,
                Servidor = f.Servidor,
                BaseDatos = f.BaseDatos,
                Usuario = f.Usuario,
                TieneClave = f.Clave.Length > 0,
                ClaveIgualBase = f.Clave.Length > 0 && f.Clave == f.BaseDatos,
                ClaveIgualUsuario = f.Clave.Length > 0 && f.Clave == f.Usuario,
                Ip = ip,
                EsWireGuard = AsistenciaRemotaBasesReglas.EsWireGuard(ip)
            };
        }).ToList();

        var principal = AsistenciaRemotaBasesReglas.ElegirPrincipal(bases, marcada);
        if (principal is not null)
        {
            principal.Principal = true;
            principal.PrincipalMarcada = marcada == principal.IdBase;
        }

        var ips = bases.Where(b => b.EsWireGuard).Select(b => b.Ip).Distinct().ToArray();
        if (ips.Length > 0)
        {
            await using var cn = new SqlConnection(centralCs);
            var tuneles = (await cn.QueryAsync<TunelRow>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.WG_CLIENTES_ESTADO', N'U') IS NULL
                    SELECT CAST(N'' AS nvarchar(50)) AS Ip, CAST(N'' AS nvarchar(100)) AS Nombre, CAST(0 AS bit) AS Activo,
                           CAST(NULL AS datetime) AS UltimoContacto WHERE 1 = 0;
                ELSE
                    SELECT REPLACE(LTRIM(RTRIM(AllowedIPs)), N'/32', N'') AS Ip, ISNULL(Nombre, N'') AS Nombre,
                           CAST(ISNULL(Activo, 0) AS bit) AS Activo,
                           -- LastHandshake viene de WireGuard en UTC: se pasa a la hora del servidor.
                           DATEADD(minute, DATEDIFF(minute, GETUTCDATE(), GETDATE()), LastHandshake) AS UltimoContacto
                    FROM dbo.WG_CLIENTES_ESTADO
                    WHERE ISNULL(Eliminado, 0) = 0 AND REPLACE(LTRIM(RTRIM(AllowedIPs)), N'/32', N'') IN @Ips;
                """, new { Ips = ips }, commandTimeout: 10, cancellationToken: ct))).ToList();
            foreach (var b in bases.Where(x => x.EsWireGuard))
            {
                var t = tuneles.Where(x => x.Ip == b.Ip)
                    .OrderByDescending(x => x.Activo).ThenByDescending(x => x.UltimoContacto ?? DateTime.MinValue).FirstOrDefault();
                if (t is not null)
                    b.Tunel = new AsistenciaRemotaTunelDto { Nombre = t.Nombre, Activo = t.Activo, UltimoContacto = t.UltimoContacto };
            }
        }

        return bases.OrderByDescending(b => b.Principal).ThenBy(b => b.IdBase).ToList();
    }

    internal static async Task<(BaseCentralRow Base, string Clave)> LeerClaveAsync(string centralCs, string cuenta, int idBase, CancellationToken ct)
    {
        var b = (await LeerBasesCentralAsync(centralCs, cuenta, ct)).FirstOrDefault(x => x.IdBase == idBase)
            ?? throw new InvalidOperationException("Esa base no es de este cliente.");
        if (b.Clave.Length == 0)
            throw new InvalidOperationException("La base no tiene clave cargada.");
        return (b, b.Clave);
    }

    internal static async Task RegistrarAsync(string gestionCs, string usuario, string cuenta, BaseCentralRow b, string accion, int? idTicket, CancellationToken ct)
    {
        await using var cn = new SqlConnection(gestionCs);
        await cn.OpenAsync(ct);
        if (!await ExisteTablaAsync(cn, "ASIS_CONEXIONES_LOG", ct))
            return;
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT dbo.ASIS_CONEXIONES_LOG (FechaHora, Usuario, Cuenta, Equipo, Accion, Programa, IdTicket, Detalle)
            VALUES (GETDATE(), @Usuario, @Cuenta, @Equipo, @Accion, N'SQL', @IdTicket, @Detalle);
            """, new
        {
            Usuario = Recortar(usuario, 100),
            Cuenta = Recortar(cuenta, 20),
            Equipo = Recortar(b.Nombre.Length > 0 ? b.Nombre : b.BaseDatos, 100),
            Accion = accion,
            IdTicket = idTicket,
            Detalle = Recortar($"{b.Servidor} / {b.BaseDatos} (base {b.IdBase})", 300)
        }, cancellationToken: ct));
    }

    /// <summary>
    /// La base activa es la de ALFA NET (la de ConnectionStrings:AlfaGestion): misma base y mismo servidor, o misma base
    /// con un usuario de ALFA NET (SuperAdmin) si el servidor está escrito distinto.
    /// </summary>
    internal static bool EsBaseAlfaNet(string? sesionCs, string? alfaGestionCs, bool superAdmin)
    {
        if (string.IsNullOrWhiteSpace(sesionCs) || string.IsNullOrWhiteSpace(alfaGestionCs))
            return false;
        try
        {
            var s = new SqlConnectionStringBuilder(sesionCs);
            var g = new SqlConnectionStringBuilder(alfaGestionCs);
            if (string.IsNullOrWhiteSpace(g.InitialCatalog)
                || !string.Equals(s.InitialCatalog?.Trim(), g.InitialCatalog.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
            return superAdmin || string.Equals(s.DataSource?.Trim(), g.DataSource?.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static async Task<bool> ExisteTablaAsync(SqlConnection cn, string tabla, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(@Tabla, N'U') IS NULL THEN 0 ELSE 1 END;", new { Tabla = "dbo." + tabla }, cancellationToken: ct)) == 1;

    private static string NormalizarCuenta(string? codigo)
    {
        var cuenta = (codigo ?? string.Empty).Trim();
        if (cuenta.Length == 0 || cuenta.Length > 20)
            throw new InvalidOperationException("Elegí un cliente.");
        return cuenta;
    }

    private static string Recortar(string? valor, int largo)
    {
        var texto = valor ?? string.Empty;
        return texto.Length <= largo ? texto : texto[..largo];
    }
}

/// <summary>Reglas puras de las bases del cliente (sin base de datos), para los tests.</summary>
public static class AsistenciaRemotaBasesReglas
{
    /// <summary>Prefijo de la red de WireGuard de ALFA NET.</summary>
    public const string PrefijoWireGuard = "10.8.";

    /// <summary>"10.8.0.245\ALFANET" o "10.8.0.80,1433" → "10.8.0.245" / "10.8.0.80"; un nombre de equipo → vacío.</summary>
    public static string ExtraerIp(string? servidor)
    {
        var host = (servidor ?? string.Empty).Trim();
        var corte = host.IndexOfAny(['\\', ',']);
        if (corte >= 0)
            host = host[..corte];
        host = host.Trim();
        if (host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
            host = host[4..];
        return host.Count(c => c == '.') == 3 && IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork
            ? ip.ToString()
            : string.Empty;
    }

    public static bool EsWireGuard(string? ip) => !string.IsNullOrEmpty(ip) && ip.StartsWith(PrefijoWireGuard, StringComparison.Ordinal);

    /// <summary>
    /// La marcada, si sigue existiendo; si no: la que está en WireGuard, sin PRUEBA/DEMO/TEST en el nombre, la más antigua.
    /// </summary>
    public static AsistenciaRemotaBaseDto? ElegirPrincipal(IReadOnlyList<AsistenciaRemotaBaseDto> bases, int? idMarcada)
    {
        if (bases.Count == 0)
            return null;
        if (idMarcada is not null && bases.FirstOrDefault(b => b.IdBase == idMarcada) is { } marcada)
            return marcada;
        return bases
            .OrderByDescending(b => b.EsWireGuard)
            .ThenBy(b => EsDePrueba(b) ? 1 : 0)
            .ThenBy(b => b.IdBase)
            .First();
    }

    private static bool EsDePrueba(AsistenciaRemotaBaseDto b)
        => new[] { b.Nombre, b.BaseDatos }.Any(t =>
            t.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase) || t.Contains("DEMO", StringComparison.OrdinalIgnoreCase)
            || t.Contains("TEST", StringComparison.OrdinalIgnoreCase));
}
