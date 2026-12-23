using System.Net;
using System.Net.Mail;
using AlfaCore.Compartido;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Administracion central del Asistente IA (servidor MCP, proyecto AlfaCore.Mcp) desde /admin:
/// habilitar una base (crea su login de SOLO LECTURA mcp_ro_&lt;idbase&gt; con el usuario SQL registrado para la base y guarda
/// la clave cifrada en ALFA_CENTRAL.MCP_BASE) y decidir que usuarios (mails de dbo.users) consultan que bases (MCP_ACCESO).
/// El MCP lee estas mismas tablas: no hay que reiniciar nada (lo toma en menos de 30 s).
/// </summary>
public interface ICentralMcpService
{
    Task<McpEstadoClienteDto> GetEstadoClienteAsync(string idCliente, CancellationToken ct = default);
    Task<McpHabilitacionResultadoDto> HabilitarBaseAsync(int idBase, CancellationToken ct = default);
    Task<McpHabilitacionResultadoDto> HabilitarBaseAutoservicioAsync(int idBase, string usuario, CancellationToken ct = default);
    Task DeshabilitarBaseAsync(int idBase, CancellationToken ct = default);
    Task<McpLlaveComunResultadoDto> PasarALlaveComunAsync(CancellationToken ct = default);
    /// <summary>Lo mismo, sin usuario (lo llama el servidor al arrancar). Null si este servidor no tiene la llave común.</summary>
    Task<McpLlaveComunResultadoDto?> PasarALlaveComunAlArrancarAsync(CancellationToken ct = default);
    Task<McpAccesosGuardadosDto> GuardarAccesosAsync(string usuario, string idCliente, IReadOnlyCollection<int> idBases, bool invitar, CancellationToken ct = default);
}

public sealed class CentralMcpService(IConfiguration configuration, IAppUserSessionService user, IAppEventService events,
    IServiceScopeFactory scopeFactory) : ICentralMcpService
{
    private const string Modulo = "ConsultasIaMcp";
    private const string UrlMcpPorDefecto = "https://ia.alfanet.com.ar/mcp";

    private string CentralCs => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No está configurada la conexión central.");

    private string UrlMcp => string.IsNullOrWhiteSpace(configuration["Mcp:UrlPublica"]) ? UrlMcpPorDefecto : configuration["Mcp:UrlPublica"]!.Trim();

    // ---- estado ------------------------------------------------------------------------------------------------------
    public Task<McpEstadoClienteDto> GetEstadoClienteAsync(string idCliente, CancellationToken ct = default)
        => LoggedAsync("Estado", async () =>
        {
            EnsureAdmin();
            await using var cn = new SqlConnection(CentralCs);
            if (!await EsquemaListoAsync(cn, ct)) return new McpEstadoClienteDto(false, new Dictionary<int, McpBaseEstadoDto>(), []);
            var p = new { IdCliente = (idCliente ?? string.Empty).Trim() };
            var bases = await cn.QueryAsync<McpBaseEstadoDto>(new CommandDefinition("""
                SELECT mb.IdBase, mb.Habilitada, mb.UsuarioSql, mb.Modificado
                FROM dbo.MCP_BASE mb JOIN dbo.bases b ON b.id = mb.IdBase
                WHERE LTRIM(RTRIM(b.idcliente)) = @IdCliente;
                """, p, cancellationToken: ct));
            var accesos = await cn.QueryAsync<McpAccesoDto>(new CommandDefinition("""
                SELECT a.Email, a.IdBase, a.Activo, a.Invitado AS InvitadoUtc, a.UltimoIngreso AS UltimoIngresoUtc
                FROM dbo.MCP_ACCESO a JOIN dbo.bases b ON b.id = a.IdBase
                WHERE LTRIM(RTRIM(b.idcliente)) = @IdCliente;
                """, p, cancellationToken: ct));
            return new McpEstadoClienteDto(true, bases.ToDictionary(b => b.IdBase), accesos.ToList());
        }, ct);

    // ---- habilitar / deshabilitar una base -------------------------------------------------------------------------
    public Task<McpHabilitacionResultadoDto> HabilitarBaseAsync(int idBase, CancellationToken ct = default)
        => LoggedAsync("HabilitarBase", () =>
        {
            EnsureAdmin();
            return HabilitarAsync(idBase, null, ct);
        }, ct);

    /// <summary>
    /// La prueba sin cargo que activa sola un administrador del cliente (Asistente IA → "Activar la prueba"): el mismo
    /// alta que hace ALFA NET desde /admin, para la base de su sesión. Quien llama ya controló que sea administrador de esa
    /// base y que corresponda la prueba (ConsultasIaService).
    /// </summary>
    public Task<McpHabilitacionResultadoDto> HabilitarBaseAutoservicioAsync(int idBase, string usuario, CancellationToken ct = default)
        => LoggedAsync("HabilitarBaseAutoservicio", () => HabilitarAsync(idBase, usuario, ct), ct);

    private async Task<McpHabilitacionResultadoDto> HabilitarAsync(int idBase, string? autoservicio, CancellationToken ct)
        {
            await using var central = new SqlConnection(CentralCs);
            await RequireEsquemaAsync(central, ct);
            var b = await central.QuerySingleOrDefaultAsync<BaseRow>(new CommandDefinition("""
                SELECT id AS IdBase, LTRIM(RTRIM(idcliente)) AS IdCliente, ISNULL(nombre, '') AS Nombre, ISNULL(dbserver, '') AS DbServer,
                       ISNULL(dbname, '') AS DbName, ISNULL(dbuser, '') AS DbUser, ISNULL(dbpassword, '') AS DbPassword
                FROM dbo.bases WHERE id = @idBase;
                """, new { idBase }, cancellationToken: ct)) ?? throw new InvalidOperationException("La base ya no existe. Actualizá el listado.");
            if (b.DbServer.Length == 0 || b.DbName.Length == 0 || b.DbUser.Length == 0)
                throw new InvalidOperationException("La base no tiene servidor, nombre o usuario SQL registrados: completalos con Editar.");

            var login = ClaveBaseMcp.NombreLogin(idBase);
            var clave = ClaveBaseMcp.NuevaClave();

            // 1) Con el usuario SQL registrado para la base: esquema listo, login propio y permisos (los mismos del script 005).
            await using (var cn = new SqlConnection(Cs(b.DbServer, b.DbName, b.DbUser, b.DbPassword)))
            {
                try { await cn.OpenAsync(ct); }
                catch (SqlException ex) { throw new InvalidOperationException($"No se pudo conectar a la base con el usuario registrado ({b.DbUser}): {ex.Message}"); }

                var listo = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT CASE WHEN OBJECT_ID(N'dir.vw_Config', N'V') IS NOT NULL AND OBJECT_ID(N'dbo.IA_LOG_CONSULTAS', N'U') IS NOT NULL THEN 1 ELSE 0 END;",
                    cancellationToken: ct));
                if (listo != 1)
                {
                    // Sin esquema: se le aplican las actualizaciones pendientes de AlfaCore (lo mismo que pasa al entrar a la base),
                    // así no hay que salir del admin y entrar a cada base.
                    await AplicarActualizacionesAsync(b, ct);
                    listo = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                        "SELECT CASE WHEN OBJECT_ID(N'dir.vw_Config', N'V') IS NOT NULL AND OBJECT_ID(N'dbo.IA_LOG_CONSULTAS', N'U') IS NOT NULL THEN 1 ELSE 0 END;",
                        cancellationToken: ct));
                    if (listo != 1)
                        throw new InvalidOperationException("Se aplicaron las actualizaciones pendientes pero la base sigue sin el esquema del Asistente IA. " +
                                                            "Entrá a esa base, en Actualizaciones revisá si 2026-11-27-040__ia_mcp_esquema_dir.sql quedó salteado o con error, y volvé a intentar.");
                }
                try
                {
                    await cn.ExecuteAsync(new CommandDefinition(SqlCrearLogin, new { Login = login, Clave = clave }, cancellationToken: ct));
                }
                catch (SqlException ex) when (EsFaltaDePermiso(ex))
                {
                    // El usuario de la base (AW_xxx) no suele poder crear logins: se crea con el login de administración de
                    // AlfaCore (el de AlfaGestion, el mismo con el que el alta de bases crea los AW_xxx), solo para este paso.
                    await CrearLoginComoAdministradorAsync(b.DbServer, b.DbName, b.DbUser, login, clave, ct);
                }
            }

            // 2) Con el login nuevo: tiene que leer el esquema dir y NADA de las tablas de la base.
            string? vistasConError;
            await using (var ro = new SqlConnection(Cs(b.DbServer, b.DbName, login, clave)))
            {
                try { await ro.OpenAsync(ct); }
                catch (SqlException ex) when (ex.Number == 18456)
                {
                    throw new InvalidOperationException("El login se creó pero el servidor no lo deja entrar. Revisá que ese SQL Server acepte " +
                                                        "autenticación de SQL Server (modo mixto).");
                }
                var r = await ro.QuerySingleAsync<(int Claves, int? LeeTablas, string? Errores)>(new CommandDefinition(
                    "SELECT (SELECT COUNT(*) FROM dir.vw_Config), HAS_PERMS_BY_NAME('dbo.TA_CONFIGURACION', 'OBJECT', 'SELECT'), " +
                    "(SELECT MAX(Valor) FROM dir.vw_Config WHERE Clave = 'IA_MCP_ESQUEMA_ERRORES');", cancellationToken: ct));
                if (r.LeeTablas == 1)
                    throw new InvalidOperationException($"El login {login} puede leer tablas de la base (¿está en algún rol como db_datareader?). " +
                                                        "Por seguridad la base no se habilitó: sacalo de ese rol y volvé a intentar.");
                vistasConError = string.IsNullOrWhiteSpace(r.Errores) ? null : r.Errores.Trim();
            }

            // 3) La clave queda solo cifrada: con la llave común de los servidores si está cargada (la leen todos), si no
            //    con DPAPI de este servidor (ver ClaveBaseMcp). El MCP la toma en menos de 30 s.
            await central.ExecuteAsync(new CommandDefinition("""
                IF EXISTS (SELECT 1 FROM dbo.MCP_BASE WHERE IdBase = @idBase)
                    UPDATE dbo.MCP_BASE SET UsuarioSql = @login, ClaveCifrada = @cifrada, Habilitada = 1, Modificado = GETUTCDATE() WHERE IdBase = @idBase;
                ELSE
                    INSERT INTO dbo.MCP_BASE (IdBase, UsuarioSql, ClaveCifrada) VALUES (@idBase, @login, @cifrada);
                """, new { idBase, login, cifrada = ClaveBaseMcp.Cifrar(clave) }, cancellationToken: ct));

            await events.LogAuditAsync("Central", autoservicio is null ? "McpHabilitarBase" : "McpHabilitarBaseAutoservicio", "bases", idBase.ToString(),
                autoservicio is null
                    ? "Base habilitada para el Asistente IA (login de solo lectura creado o renovado)."
                    : $"Base habilitada para el Asistente IA por la prueba sin cargo que activó {autoservicio}.",
                new { b.IdCliente, b.Nombre, Login = login, VistasConError = vistasConError, Autoservicio = autoservicio }, ct);
            return new McpHabilitacionResultadoDto(login, vistasConError);
        }

    /// <summary>
    /// T-SQL que corre con el usuario registrado para la base. Nombre y clave van como PARAMETROS y se escapan con QUOTENAME
    /// (la clave ademas solo usa caracteres sin comillas ni corchetes). Si el login ya existe se le cambia la clave y se reactiva:
    /// es propio de esta base (mcp_ro_&lt;idbase&gt;), no lo usa nadie mas.
    /// </summary>
    /// <summary>
    /// Aplica a la base las actualizaciones pendientes de AlfaCore en un contexto aparte apuntado a ella (como la demo,
    /// ver VentaDemoAdminService): no toca la sesión de quien está en el admin.
    /// </summary>
    private async Task AplicarActualizacionesAsync(BaseRow b, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<ISessionService>();
        session.SetWebhookOverride(new SessionDto
        {
            Id = SessionDto.BuildGuidFromBaseId(b.IdBase),
            BaseId = b.IdBase,
            Nombre = b.Nombre,
            Servidor = b.DbServer,
            BaseDatos = b.DbName,
            Usuario = b.DbUser,
            Password = b.DbPassword,
            TrustServerCertificate = true
        });
        try
        {
            var r = await scope.ServiceProvider.GetRequiredService<IActualizacionesService>().ExecutePendingAsync(new ActualizacionesRunRequest
            {
                UsuarioAccion = $"admin-ia:{user.GetCurrentUserName("ADMIN")}",
                PcAccion = Environment.MachineName,
                EsEjecucionAutomatica = true
            }, ct);
            await events.LogAuditAsync("Central", "McpActualizarBase", "bases", b.IdBase.ToString(),
                "Actualizaciones aplicadas al habilitar el Asistente IA.", new { b.Nombre, r.CantidadAplicada, r.VersionFinal }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"La base no tenía el esquema del Asistente IA y no se le pudieron aplicar las actualizaciones: {ex.Message}", ex);
        }
        finally
        {
            session.ClearWebhookOverride();
        }
    }

    private static bool EsFaltaDePermiso(SqlException ex) =>ex.Number is 15247 or 15151 or 229 or 262 or 300 or 916;

    private async Task CrearLoginComoAdministradorAsync(string servidor, string db, string usuarioBase, string login, string clave, CancellationToken ct)
    {
        var admin = configuration.GetConnectionString("AlfaGestion");
        if (string.IsNullOrWhiteSpace(admin))
            throw new InvalidOperationException($"El usuario SQL registrado para esta base ({usuarioBase}) no tiene permiso para crear logins en ese servidor " +
                                                "y no está configurada la conexión de administración (AlfaGestion).");
        var cs = new SqlConnectionStringBuilder(admin)
        {
            DataSource = servidor, InitialCatalog = db, ConnectTimeout = 15, ApplicationName = "AlfaCore.Admin.Mcp", Pooling = false
        }.ConnectionString;
        try
        {
            await using var cn = new SqlConnection(cs);
            await cn.OpenAsync(ct);
            await cn.ExecuteAsync(new CommandDefinition(SqlCrearLogin, new { Login = login, Clave = clave }, cancellationToken: ct));
        }
        catch (SqlException ex)
        {
            throw new InvalidOperationException(EsFaltaDePermiso(ex) || ex.Number is 18456 or 4060
                ? $"Ni el usuario de la base ({usuarioBase}) ni el de administración de AlfaCore pueden crear logins en {servidor}. " +
                  "Crear el login a mano con dir-mcp/005_login_solo_lectura.sql (login " + login + ") y habilitarla con usuarios_mcp.ps1 habilitar-base."
                : $"No se pudo crear el login {login} en {servidor}: {ex.Message}");
        }
    }

    internal const string SqlCrearLogin = """
        DECLARE @sql nvarchar(max);
        IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = @Login)
            SET @sql = N'CREATE LOGIN ' + QUOTENAME(@Login) + N' WITH PASSWORD = ' + QUOTENAME(@Clave, '''') +
                       N', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = ' + QUOTENAME(DB_NAME());
        ELSE
            SET @sql = N'ALTER LOGIN ' + QUOTENAME(@Login) + N' WITH PASSWORD = ' + QUOTENAME(@Clave, '''') +
                       N'; ALTER LOGIN ' + QUOTENAME(@Login) + N' ENABLE';
        EXEC (@sql);
        IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = @Login)
            SET @sql = N'CREATE USER ' + QUOTENAME(@Login) + N' FOR LOGIN ' + QUOTENAME(@Login) + N' WITH DEFAULT_SCHEMA = [dir]';
        ELSE
            SET @sql = N'ALTER USER ' + QUOTENAME(@Login) + N' WITH LOGIN = ' + QUOTENAME(@Login);
        EXEC (@sql);
        SET @sql = N'GRANT SELECT ON SCHEMA::[dir] TO ' + QUOTENAME(@Login) + N'; GRANT INSERT ON OBJECT::[dbo].[IA_LOG_CONSULTAS] TO ' + QUOTENAME(@Login);
        EXEC (@sql);
        """;

    public Task DeshabilitarBaseAsync(int idBase, CancellationToken ct = default)
        => LoggedAsync("DeshabilitarBase", async () =>
        {
            EnsureAdmin();
            await using var cn = new SqlConnection(CentralCs);
            await RequireEsquemaAsync(cn, ct);
            // El MCP deja de usarla en menos de 30 s; ademas se cortan las sesiones abiertas contra esa base.
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.MCP_BASE SET Habilitada = 0, Modificado = GETUTCDATE() WHERE IdBase = @idBase;
                UPDATE dbo.MCP_REFRESH_TOKEN SET Revocado = 1 WHERE Base = @baseTexto AND Revocado = 0;
                """, new { idBase, baseTexto = idBase.ToString(System.Globalization.CultureInfo.InvariantCulture) }, cancellationToken: ct));
            await events.LogAuditAsync("Central", "McpDeshabilitarBase", "bases", idBase.ToString(), "Base deshabilitada para el Asistente IA.", null, ct);
            return true;
        }, ct);

    // ---- accesos por usuario ----------------------------------------------------------------------------------------
    public Task<McpAccesosGuardadosDto> GuardarAccesosAsync(string usuario, string idCliente, IReadOnlyCollection<int> idBases, bool invitar, CancellationToken ct = default)
        => LoggedAsync("GuardarAccesos", async () =>
        {
            EnsureAdmin();
            var email = NormalizarEmail(usuario)
                ?? throw new InvalidOperationException("Este usuario no es un mail. Para consultar con IA el ingreso es con un código que se envía por mail: " +
                                                       "creá el usuario con su mail.");
            var cliente = (idCliente ?? string.Empty).Trim();
            await using var cn = new SqlConnection(CentralCs);
            await RequireEsquemaAsync(cn, ct);
            await cn.OpenAsync(ct);

            var esDelCliente = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.users WHERE LOWER(LTRIM(RTRIM([user]))) = @email AND LTRIM(RTRIM(idcliente)) = @cliente;",
                new { email, cliente }, cancellationToken: ct));
            if (esDelCliente == 0) throw new InvalidOperationException("El usuario ya no pertenece a este cliente. Actualizá el listado.");

            // Bases del cliente: cuales estan habilitadas y como se llaman.
            var basesCliente = (await cn.QueryAsync<(int IdBase, string Nombre, bool Habilitada)>(new CommandDefinition("""
                SELECT b.id, ISNULL(b.nombre, ''), CAST(CASE WHEN mb.Habilitada = 1 THEN 1 ELSE 0 END AS bit)
                FROM dbo.bases b LEFT JOIN dbo.MCP_BASE mb ON mb.IdBase = b.id
                WHERE LTRIM(RTRIM(b.idcliente)) = @cliente;
                """, new { cliente }, cancellationToken: ct))).ToDictionary(x => x.IdBase);
            var elegidas = idBases.Distinct().ToList();
            foreach (var id in elegidas)
            {
                if (!basesCliente.TryGetValue(id, out var bc)) throw new InvalidOperationException("Una de las bases elegidas no es de este cliente. Actualizá el listado.");
                if (!bc.Habilitada) throw new InvalidOperationException($"La base {bc.Nombre} no está habilitada para el Asistente IA: habilitala primero en Bases registradas.");
            }

            var activas = (await cn.QueryAsync<int>(new CommandDefinition(
                "SELECT IdBase FROM dbo.MCP_ACCESO WHERE Email = @email AND Activo = 1;", new { email }, cancellationToken: ct)))
                .Where(basesCliente.ContainsKey).ToHashSet();
            var agregar = elegidas.Where(id => !activas.Contains(id)).ToList();
            var quitar = activas.Where(id => !elegidas.Contains(id)).ToList();

            // Sin el módulo el conector no deja entrar: avisar acá y no después de mandar la invitación.
            if ((agregar.Count > 0 || (invitar && elegidas.Count > 0)) && await FaltaModuloConectorAsync(cn, cliente, ct))
                throw new InvalidOperationException("Este cliente no tiene activo el módulo Conector IA. Activalo (o iniciá la prueba) antes de dar accesos.");

            await using (var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct))
            {
                foreach (var id in agregar)
                    await cn.ExecuteAsync(new CommandDefinition("""
                        IF EXISTS (SELECT 1 FROM dbo.MCP_ACCESO WHERE Email = @email AND IdBase = @id)
                            UPDATE dbo.MCP_ACCESO SET Activo = 1 WHERE Email = @email AND IdBase = @id;
                        ELSE
                            INSERT INTO dbo.MCP_ACCESO (Email, IdBase) VALUES (@email, @id);
                        """, new { email, id }, tx, cancellationToken: ct));
                foreach (var id in quitar)
                    await cn.ExecuteAsync(new CommandDefinition("""
                        UPDATE dbo.MCP_ACCESO SET Activo = 0 WHERE Email = @email AND IdBase = @id;
                        UPDATE dbo.MCP_REFRESH_TOKEN SET Revocado = 1
                        WHERE Base = @baseTexto AND Revocado = 0 AND UsuarioId IN (SELECT Id FROM dbo.MCP_USUARIO WHERE Usuario = @email);
                        """, new { email, id, baseTexto = id.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx, cancellationToken: ct));
                await tx.CommitAsync(ct);
            }

            var enviada = false;
            if (invitar && elegidas.Count > 0)
            {
                await EnviarInvitacionAsync(email, elegidas.Select(id => basesCliente[id].Nombre).ToList(), ct);
                await cn.ExecuteAsync(new CommandDefinition(
                    "UPDATE dbo.MCP_ACCESO SET Invitado = GETUTCDATE() WHERE Email = @email AND IdBase IN @ids;", new { email, ids = elegidas }, cancellationToken: ct));
                enviada = true;
            }

            await events.LogAuditAsync("Central", "McpGuardarAccesos", "users", email,
                "Accesos al Asistente IA actualizados.", new { IdCliente = cliente, Bases = elegidas, Agregadas = agregar, Quitadas = quitar, Invitacion = enviada }, ct);
            return new McpAccesosGuardadosDto(agregar.Count, quitar.Count, enviada);
        }, ct);

    private static async Task<bool> FaltaModuloConectorAsync(SqlConnection cn, string idCliente, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.Modulos', N'U') IS NULL SELECT 0;
            ELSE SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Modulos WHERE Codigo = @modulo)
                              AND NOT EXISTS (SELECT 1 FROM dbo.ClienteModulos cm JOIN dbo.Modulos m ON m.Id = cm.IdModulo
                                              WHERE m.Codigo = @modulo AND LTRIM(RTRIM(cm.IdCliente)) = @idCliente
                                                AND (cm.Estado = N'Activo' OR (cm.Estado = N'Prueba' AND cm.PruebaVenceUtc > GETUTCDATE())))
                             THEN 1 ELSE 0 END;
            """, new { modulo = ConsultasIaClaves.CodigoModuloConector, idCliente }, cancellationToken: ct)) == 1;

    private async Task EnviarInvitacionAsync(string email, IReadOnlyList<string> bases, CancellationToken ct)
    {
        string Cfg(string k) => (configuration[k] ?? string.Empty).Trim();
        var server = Cfg("RegistroPublico:EmailServer");
        var cuenta = Cfg("RegistroPublico:EmailAccount");
        if (server.Length == 0 || cuenta.Length == 0 || !int.TryParse(Cfg("RegistroPublico:EmailPort"), out var puerto) || puerto <= 0)
            throw new InvalidOperationException("Los accesos se guardaron, pero la invitación no se envió: falta configurar el correo del servidor (RegistroPublico:Email*).");
        var ssl = Cfg("RegistroPublico:EmailSsl").ToUpperInvariant() is "SI" or "TRUE" or "1";

        using var msg = new MailMessage(new MailAddress(cuenta, "AlfaCore"), new MailAddress(email))
        {
            Subject = "Tu acceso a AlfaCore desde Claude o ChatGPT",
            Body = TextoInvitacion(email, bases, UrlMcp),
            IsBodyHtml = false,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8
        };
        using var smtp = new SmtpClient(server, puerto)
        {
            EnableSsl = ssl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(cuenta, Cfg("RegistroPublico:EmailPassword")),
            Timeout = 20000
        };
        try { await smtp.SendMailAsync(msg, ct); }
        catch (SmtpException ex) { throw new InvalidOperationException($"Los accesos se guardaron, pero la invitación no se pudo enviar: {ex.Message}"); }
    }

    internal static string TextoInvitacion(string email, IReadOnlyList<string> bases, string urlMcp)
    {
        var lista = bases.Count == 1 ? $"\"{bases[0]}\"" : string.Join(", ", bases.Select(b => $"\"{b}\""));
        return $"""
            Hola:

            Ya podés consultar los datos de {lista} (ventas, compras, clientes, proveedores, stock y cuenta corriente)
            conversando con Claude o ChatGPT. El acceso es solo de lectura: puede consultar, nunca modificar.

            Cómo conectarlo (una sola vez):

            CLAUDE (claude.ai o la app):
              1. Configuración > Conectores > Agregar conector personalizado.
              2. Nombre: AlfaCore.  URL: {urlMcp}
              3. Tocá Conectar. Se abre nuestra página: escribí este mail ({email}).
              4. Te llega un código de 6 dígitos a este mail: escribilo y listo.{(bases.Count > 1 ? "\n     Como tenés varias bases, elegís cuál consultar (para cambiar, desconectá y volvé a conectar)." : "")}

            CHATGPT:
              1. En Configuración, sección de conectores / aplicaciones, activar el modo desarrollador.
              2. Crear un conector. Nombre: AlfaCore.  URL: {urlMcp}  Autenticación: OAuth.
              3. Seguí los mismos pasos 3 y 4.

            Después preguntá, por ejemplo: "Usando AlfaCore, ¿cuánto vendí este mes por rubro?"

            Cada vez que se conecte una aplicación nueva te avisamos por mail.

            ALFA NET - Soluciones Informáticas
            """;
    }

    // ---- utilidades -----------------------------------------------------------------------------------------------
    internal static string? NormalizarEmail(string? valor)
    {
        var s = (valor ?? string.Empty).Trim().ToLowerInvariant();
        var at = s.IndexOf('@');
        return s.Length is >= 6 and <= 200 && at > 0 && at == s.LastIndexOf('@') && s[(at + 1)..].Contains('.') && !s.Any(char.IsWhiteSpace) ? s : null;
    }

    private static string Cs(string servidor, string db, string usuario, string clave) => new SqlConnectionStringBuilder
    {
        DataSource = servidor, InitialCatalog = db, UserID = usuario, Password = clave,
        TrustServerCertificate = true, Encrypt = false, ConnectTimeout = 15, ApplicationName = "AlfaCore.Admin.Mcp", Pooling = false
    }.ConnectionString;

    private void EnsureAdmin()
    {
        if (user.CurrentUser?.SuperAdmin != true)
            throw new InvalidOperationException("Solo un administrador central puede administrar el Asistente IA.");
    }

    private static Task<bool> EsquemaListoAsync(SqlConnection cn, CancellationToken ct)
        => cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CAST(CASE WHEN OBJECT_ID('dbo.MCP_BASE','U') IS NOT NULL AND OBJECT_ID('dbo.MCP_ACCESO','U') IS NOT NULL
                AND COL_LENGTH('dbo.MCP_REFRESH_TOKEN','Base') IS NOT NULL THEN 1 ELSE 0 END AS bit);
            """, cancellationToken: ct));

    private static async Task RequireEsquemaAsync(SqlConnection cn, CancellationToken ct)
    {
        if (!await EsquemaListoAsync(cn, ct))
            throw new InvalidOperationException("Falta aplicar en ALFA_CENTRAL el script 2026-11-27-042__alfa_central_mcp_multibase.sql.");
    }

    // ---- llave común entre servidores ----------------------------------------------------------------------------------
    /// <summary>
    /// Vuelve a cifrar con la llave común (ALFACORE_LLAVE_COMUN) las claves de MCP_BASE guardadas con DPAPI que ESTE servidor
    /// puede leer. No toca los logins SQL ni revoca conexiones de Claude/ChatGPT. Las que se habilitaron desde otro servidor
    /// quedan como estaban: hay que apretar lo mismo en ese servidor.
    /// </summary>
    public Task<McpLlaveComunResultadoDto> PasarALlaveComunAsync(CancellationToken ct = default)
        => LoggedAsync("PasarALlaveComun", async () =>
        {
            EnsureAdmin();
            if (ClaveBaseMcp.LlaveComun() is null)
                throw new InvalidOperationException($"Este servidor no tiene cargada la variable {ClaveBaseMcp.VariableLlaveComun}: cargala, reiniciá y volvé a intentar.");
            return await PasarALlaveComunCoreAsync(siempreAuditar: true, ct);
        }, ct);

    public Task<McpLlaveComunResultadoDto?> PasarALlaveComunAlArrancarAsync(CancellationToken ct = default)
        => LoggedAsync<McpLlaveComunResultadoDto?>("PasarALlaveComunAlArrancar", async () =>
        {
            if (ClaveBaseMcp.LlaveComun() is null) return null;
            await using (var cn = new SqlConnection(CentralCs))
                if (!await EsquemaListoAsync(cn, ct)) return null;
            return await PasarALlaveComunCoreAsync(siempreAuditar: false, ct);
        }, ct);

    private async Task<McpLlaveComunResultadoDto> PasarALlaveComunCoreAsync(bool siempreAuditar, CancellationToken ct)
        {
            await using var cn = new SqlConnection(CentralCs);
            await RequireEsquemaAsync(cn, ct);
            var filas = (await cn.QueryAsync<(int IdBase, string ClaveCifrada)>(new CommandDefinition(
                $"SELECT IdBase, ClaveCifrada FROM dbo.MCP_BASE WHERE ClaveCifrada LIKE '{ClaveBaseMcp.Prefijo}%';", cancellationToken: ct))).ToList();

            var pasadas = new List<int>();
            var deOtroServidor = new List<int>();
            foreach (var fila in filas)
            {
                string clave;
                try { clave = ClaveBaseMcp.Descifrar(fila.ClaveCifrada); }
                catch (System.Security.Cryptography.CryptographicException) { deOtroServidor.Add(fila.IdBase); continue; }

                var nueva = ClaveBaseMcp.Cifrar(clave);
                if (!ClaveBaseMcp.EstaCifradaConLlaveComun(nueva) || ClaveBaseMcp.Descifrar(nueva) != clave)
                    throw new InvalidOperationException("La llave común no cifró bien la clave: no se cambió nada más. Revisá la variable del servidor.");

                // Solo si nadie la cambió mientras tanto (por ejemplo, otro servidor haciendo lo mismo).
                var n = await cn.ExecuteAsync(new CommandDefinition(
                    "UPDATE dbo.MCP_BASE SET ClaveCifrada = @nueva WHERE IdBase = @IdBase AND ClaveCifrada = @vieja;",
                    new { nueva, fila.IdBase, vieja = fila.ClaveCifrada }, cancellationToken: ct));
                if (n == 1) pasadas.Add(fila.IdBase);
            }

            var conLlaveComun = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(*) FROM dbo.MCP_BASE WHERE ClaveCifrada LIKE '{ClaveBaseMcp.PrefijoAes}%';", cancellationToken: ct));

            if (siempreAuditar || pasadas.Count > 0)
                await events.LogAuditAsync("Central", "McpPasarALlaveComun", "MCP_BASE", Environment.MachineName,
                    $"Claves pasadas a la llave común desde {Environment.MachineName}: {pasadas.Count}. De otro servidor: {deOtroServidor.Count}.",
                    new { Pasadas = pasadas, DeOtroServidor = deOtroServidor, ConLlaveComun = conLlaveComun }, ct);
            return new McpLlaveComunResultadoDto(Environment.MachineName, pasadas, deOtroServidor, conLlaveComun);
        }

    private async Task<T> LoggedAsync<T>(string action, Func<Task<T>> operation, CancellationToken ct)
    {
        try { return await operation(); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AppUserFacingException) { throw; }
        catch (Exception ex)
        {
            var message = ex is InvalidOperationException or ArgumentException ? ex.Message : "No se pudo completar la operación del Asistente IA.";
            var incident = await events.LogErrorAsync(Modulo, action, ex, message, ct: ct);
            throw new AppUserFacingException(message, incident, ex);
        }
    }

    private sealed class BaseRow
    {
        public int IdBase { get; init; }
        public string IdCliente { get; init; } = string.Empty;
        public string Nombre { get; init; } = string.Empty;
        public string DbServer { get; init; } = string.Empty;
        public string DbName { get; init; } = string.Empty;
        public string DbUser { get; init; } = string.Empty;
        public string DbPassword { get; init; } = string.Empty;
    }
}
