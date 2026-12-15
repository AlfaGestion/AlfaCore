using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Net.Http.Json;

namespace AlfaCore.Services;

public sealed class CentralAdminService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppUserSessionService appUserSession,
    IAppModeService appMode,
    IAppEventService appEvents,
    IConversacionesConfigService conversacionesConfigService,
    IHttpClientFactory httpClientFactory) : ICentralAdminService
{
    private const string AlfaKnowledgeModuloCodigo = "ALFAKNOWLEDGE";

    private string ConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaCentral'.");

    /// <summary>Registro oficial de clientes (CUIT incluido) — vive en ALFANET2007, no en ALFA_CENTRAL.</summary>
    private string AlfaGestionConnectionString => configuration.GetConnectionString("AlfaGestion")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public async Task<IReadOnlyList<AdminClienteDto>> GetClientesAsync(CancellationToken ct = default)
    {
        const string sql = $"""
            SELECT
                idcliente AS IdCliente,
                ISNULL(nombre, '') AS RazonSocial,
                ISNULL(idweb, '') AS IdWeb,
                ISNULL(superadmin, 0) AS SuperAdmin,
                {ClienteLicenciaColumnsSql}
            FROM dbo.Clientes
            ORDER BY ISNULL(nombre, ''), idcliente;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var rows = await cn.QueryAsync<AdminClienteDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToArray();
    }

    public Task<AdminClienteDto?> GetClienteAsync(string idCliente, CancellationToken ct = default)
        => QueryClienteAsync("WHERE idcliente = @IdCliente", new { IdCliente = NormalizeKey(idCliente) }, ct);

    public async Task<IReadOnlyList<ClienteAlfaLookupDto>> SearchVtClientesAsync(string term, int take = 25, CancellationToken ct = default)
    {
        var normalizedTerm = NormalizeText(term);
        if (take <= 0)
            take = 25;

        var sql = $"""
            SELECT TOP ({take})
                ISNULL(LTRIM(RTRIM(CONVERT(nvarchar(100), CODIGO))), '') AS Codigo,
                ISNULL(LTRIM(RTRIM(CONVERT(nvarchar(250), RAZON_SOCIAL))), '') AS RazonSocial,
                ISNULL(LTRIM(RTRIM(CONVERT(nvarchar(50), NUMERO_DOCUMENTO))), '') AS Documento,
                ISNULL(LTRIM(RTRIM(CONVERT(nvarchar(250), MAIL))), '') AS Mail
            FROM dbo.VT_CLIENTES
            WHERE
                @Term = ''
                OR UPPER(LTRIM(RTRIM(CONVERT(nvarchar(100), CODIGO)))) LIKE @Like
                OR UPPER(LTRIM(RTRIM(CONVERT(nvarchar(250), RAZON_SOCIAL)))) LIKE @Like
                OR UPPER(LTRIM(RTRIM(CONVERT(nvarchar(50), NUMERO_DOCUMENTO)))) LIKE @Like
                OR UPPER(LTRIM(RTRIM(CONVERT(nvarchar(250), MAIL)))) LIKE @Like
            ORDER BY
                CASE WHEN UPPER(LTRIM(RTRIM(CONVERT(nvarchar(250), RAZON_SOCIAL)))) LIKE @Prefix THEN 0 ELSE 1 END,
                ISNULL(RAZON_SOCIAL, ''),
                ISNULL(CODIGO, '');
            """;

        try
        {
            var connectionString = sessionService.GetConnectionString();
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new AppUserFacingException("Seleccioná una base activa para buscar clientes de Alfa Gestión.", "ADMIN_VT_CLIENTES_BASE");

            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            var rows = await cn.QueryAsync<ClienteAlfaLookupDto>(new CommandDefinition(sql, new
            {
                Term = normalizedTerm,
                Like = $"%{normalizedTerm.ToUpperInvariant()}%",
                Prefix = $"{normalizedTerm.ToUpperInvariant()}%"
            }, cancellationToken: ct)).ConfigureAwait(false);
            return rows.ToArray();
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(
                "Central",
                "AdminClienteLookup",
                ex,
                "No se pudo buscar en VT_CLIENTES desde la base activa.",
                new { Term = normalizedTerm, Take = take },
                AppEventSeverity.Error,
                ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task CreateClienteAsync(CrearClienteRequest request, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(request.IdCliente);
        var razonSocial = NormalizeText(request.RazonSocial);
        var idWeb = NormalizeHostWeb(request.IdWeb);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El ID del cliente es obligatorio.", "ADMIN_CLIENTE_ID");
        if (string.IsNullOrWhiteSpace(razonSocial))
            throw new AppUserFacingException("La razón social es obligatoria.", "ADMIN_CLIENTE_RAZON");
        if (string.IsNullOrWhiteSpace(idWeb))
            throw new AppUserFacingException("El id web es obligatorio.", "ADMIN_CLIENTE_WEB");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        if (await ExistsClienteAsync(cn, normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("Ya existe un cliente con ese ID.", "ADMIN_CLIENTE_DUPLICADO");

        if (await ExistsClienteByWebAsync(cn, idWeb, ct).ConfigureAwait(false))
            throw new AppUserFacingException("Ya existe un cliente con ese id web.", "ADMIN_CLIENTE_WEB_DUPLICADO");

        // Por defecto la licencia del legacy es el código de cliente (no el NEWID() de la columna).
        var licencia = NormalizeLicencia(request.LicenciaPrincipal);
        if (string.IsNullOrWhiteSpace(licencia))
            licencia = normalizedIdCliente;
        await EnsureLicenciaDisponibleAsync(cn, null, licencia, normalizedIdCliente, ct).ConfigureAwait(false);

        var initialPassword = NormalizeText(request.PasswordInicial);
        if (string.IsNullOrWhiteSpace(initialPassword))
            initialPassword = await TryResolveInitialPasswordAsync(normalizedIdCliente, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(initialPassword))
            throw new AppUserFacingException("No se encontró CUIT/documento en la base activa. Cargá la contraseña inicial manualmente.", "ADMIN_CLIENTE_PASSWORD");

        await using var tx = cn.BeginTransaction();
        try
        {
            const string insertClienteSql = """
                INSERT INTO dbo.Clientes (idcliente, nombre, idweb, superadmin, LicenciaPrincipal, FTP_Server, FTP_Usuario, FTP_Clave)
                VALUES (@IdCliente, @RazonSocial, @IdWeb, @SuperAdmin, @Licencia, @FtpServer, @FtpUsuario, @FtpClave);
                """;

            await cn.ExecuteAsync(new CommandDefinition(insertClienteSql, new
            {
                IdCliente = normalizedIdCliente,
                RazonSocial = razonSocial,
                IdWeb = idWeb,
                SuperAdmin = request.SuperAdmin ? 1 : 0,
                Licencia = licencia,
                FtpServer = NullIfBlank(request.FtpServer),
                FtpUsuario = NullIfBlank(request.FtpUsuario),
                FtpClave = NullIfBlank(request.FtpClave)
            }, tx, cancellationToken: ct)).ConfigureAwait(false);

            await UpsertInitialUserAsync(cn, tx, normalizedIdCliente, normalizedIdCliente, initialPassword, ct).ConfigureAwait(false);
            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task UpdateClienteAsync(CrearClienteRequest request, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(request.IdCliente);
        var razonSocial = NormalizeText(request.RazonSocial);
        var idWeb = NormalizeHostWeb(request.IdWeb);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El ID del cliente es obligatorio.", "ADMIN_CLIENTE_ID");
        if (string.IsNullOrWhiteSpace(razonSocial))
            throw new AppUserFacingException("La razón social es obligatoria.", "ADMIN_CLIENTE_RAZON");
        // Al editar, el host web puede quedar vacío: los clientes legacy migrados desde ESTADISTICAS
        // (solo licencia y FTP) no tienen acceso web.

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        if (!await ExistsClienteAsync(cn, normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente no existe.", "ADMIN_CLIENTE_NO_EXISTE");

        if (!string.IsNullOrWhiteSpace(idWeb)
            && await ExistsClienteByWebAsync(cn, idWeb, ct, normalizedIdCliente).ConfigureAwait(false))
            throw new AppUserFacingException("Ya existe otro cliente con ese id web.", "ADMIN_CLIENTE_WEB_DUPLICADO");

        var licencia = NormalizeLicencia(request.LicenciaPrincipal);
        if (!string.IsNullOrWhiteSpace(licencia))
            await EnsureLicenciaDisponibleAsync(cn, null, licencia, normalizedIdCliente, ct).ConfigureAwait(false);

        // Licencia o clave FTP vacías = se conservan las actuales.
        const string sql = """
            UPDATE dbo.Clientes
            SET nombre = @RazonSocial,
                idweb = @IdWeb,
                superadmin = @SuperAdmin,
                LicenciaPrincipal = ISNULL(@Licencia, LicenciaPrincipal),
                FTP_Server = @FtpServer,
                FTP_Usuario = @FtpUsuario,
                FTP_Clave = ISNULL(@FtpClave, FTP_Clave)
            WHERE idcliente = @IdCliente;
            """;

        var initialPassword = NormalizeText(request.PasswordInicial);
        await using var tx = cn.BeginTransaction();
        try
        {
            await cn.ExecuteAsync(new CommandDefinition(sql, new
            {
                IdCliente = normalizedIdCliente,
                RazonSocial = razonSocial,
                IdWeb = NullIfBlank(idWeb),
                SuperAdmin = request.SuperAdmin ? 1 : 0,
                Licencia = NullIfBlank(licencia),
                FtpServer = NullIfBlank(request.FtpServer),
                FtpUsuario = NullIfBlank(request.FtpUsuario),
                FtpClave = NullIfBlank(request.FtpClave)
            }, tx, cancellationToken: ct)).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(initialPassword))
            {
                await UpsertInitialUserAsync(cn, tx, normalizedIdCliente, normalizedIdCliente, initialPassword, ct).ConfigureAwait(false);
            }

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task UpdateLicenciaClienteAsync(string idCliente, string licenciaPrincipal, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(idCliente);
        var licencia = NormalizeLicencia(licenciaPrincipal);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El ID del cliente es obligatorio.", "ADMIN_CLIENTE_ID");
        if (string.IsNullOrWhiteSpace(licencia))
            licencia = normalizedIdCliente;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        if (!await ExistsClienteAsync(cn, normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente no existe.", "ADMIN_CLIENTE_NO_EXISTE");
        await EnsureLicenciaDisponibleAsync(cn, null, licencia, normalizedIdCliente, ct).ConfigureAwait(false);

        const string sql = "UPDATE dbo.Clientes SET LicenciaPrincipal = @Licencia WHERE idcliente = @IdCliente;";
        await cn.ExecuteAsync(new CommandDefinition(sql, new { IdCliente = normalizedIdCliente, Licencia = licencia }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<string?> TryResolveInitialPasswordAsync(string idCliente, CancellationToken ct = default)
    {
        var connectionString = sessionService.GetConnectionString();
        if (string.IsNullOrWhiteSpace(connectionString))
            return null;

        const string sql = """
            SELECT TOP (1)
                LTRIM(RTRIM(ISNULL(NUMERO_DOCUMENTO, ''))) AS PasswordInicial
            FROM dbo.VT_CLIENTES
            WHERE UPPER(LTRIM(RTRIM(CONVERT(nvarchar(50), CODIGO)))) = UPPER(LTRIM(RTRIM(@IdCliente)));
            """;

        try
        {
            await using var cn = new SqlConnection(connectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            var row = await cn.QuerySingleOrDefaultAsync<ClientInitialPasswordRow>(new CommandDefinition(sql, new { IdCliente = NormalizeKey(idCliente) }, cancellationToken: ct)).ConfigureAwait(false);
            return NormalizeText(row?.PasswordInicial);
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(
                "Central",
                "AdminClientePassword",
                ex,
                "No se pudo verificar el CUIT/documento en la base activa.",
                new { IdCliente = NormalizeKey(idCliente) },
                AppEventSeverity.Warning,
                ct).ConfigureAwait(false);
            return null;
        }
    }

    public async Task<IReadOnlyList<AdminBaseDto>> GetBasesAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                id AS IdBase,
                idcliente AS IdCliente,
                ISNULL(nombre, '') AS Nombre,
                ISNULL(dbserver, '') AS DbServer,
                ISNULL(dbname, '') AS DbName,
                ISNULL(dbuser, '') AS DbUser,
                ISNULL(dbpassword, '') AS DbPassword
            FROM dbo.bases
            ORDER BY idcliente, ISNULL(nombre, ''), id;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var rows = await cn.QueryAsync<AdminBaseDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToArray();
    }

    public Task<AdminBaseDto?> GetBaseAsync(int idBase, CancellationToken ct = default)
        => QueryBaseAsync("WHERE id = @IdBase", new { IdBase = idBase }, ct);

    public async Task<int> CreateBaseAsync(CrearBaseRequest request, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(request.IdCliente);
        var nombre = NormalizeText(request.Nombre);
        var dbServer = NormalizeText(request.DbServer);
        var dbName = NormalizeText(request.DbName);
        var dbUser = NormalizeText(request.DbUser);
        var dbPassword = request.DbPassword ?? string.Empty;

        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_BASE_CLIENTE");
        if (!await ExistsClienteAsync(normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_BASE_CLIENTE_NO_EXISTE");
        if (string.IsNullOrWhiteSpace(nombre))
            throw new AppUserFacingException("El nombre de la base es obligatorio.", "ADMIN_BASE_NOMBRE");
        if (string.IsNullOrWhiteSpace(dbServer))
            throw new AppUserFacingException("El servidor es obligatorio.", "ADMIN_BASE_SERVER");
        if (string.IsNullOrWhiteSpace(dbName))
            throw new AppUserFacingException("El nombre de la base es obligatorio.", "ADMIN_BASE_DBNAME");
        if (string.IsNullOrWhiteSpace(dbUser))
            throw new AppUserFacingException("El usuario SQL es obligatorio.", "ADMIN_BASE_DBUSER");
        if (string.IsNullOrWhiteSpace(dbPassword))
            throw new AppUserFacingException("La contraseña SQL es obligatoria.", "ADMIN_BASE_DBPASSWORD");

        const string sql = """
            INSERT INTO dbo.bases (idcliente, nombre, dbserver, dbname, dbuser, dbpassword)
            VALUES (@IdCliente, @Nombre, @DbServer, @DbName, @DbUser, @DbPassword);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var newId = await cn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new
        {
            IdCliente = normalizedIdCliente,
            Nombre = nombre,
            DbServer = dbServer,
            DbName = dbName,
            DbUser = dbUser,
            DbPassword = dbPassword
        }, cancellationToken: ct)).ConfigureAwait(false);

        if (newId <= 0)
            throw new AppUserFacingException("No se pudo crear la base.", "ADMIN_BASE_INSERT");
        return newId;
    }

    public async Task UpdateBaseAsync(CrearBaseRequest request, CancellationToken ct = default)
    {
        if (request.IdBase is not int idBase || idBase <= 0)
            throw new AppUserFacingException("La base seleccionada es inválida.", "ADMIN_BASE_ID");

        var normalizedIdCliente = NormalizeKey(request.IdCliente);
        var nombre = NormalizeText(request.Nombre);
        var dbServer = NormalizeText(request.DbServer);
        var dbName = NormalizeText(request.DbName);
        var dbUser = NormalizeText(request.DbUser);
        var dbPassword = NormalizeText(request.DbPassword);

        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_BASE_CLIENTE");
        if (!await ExistsClienteAsync(normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_BASE_CLIENTE_NO_EXISTE");
        if (string.IsNullOrWhiteSpace(nombre))
            throw new AppUserFacingException("El nombre de la base es obligatorio.", "ADMIN_BASE_NOMBRE");
        if (string.IsNullOrWhiteSpace(dbServer))
            throw new AppUserFacingException("El servidor es obligatorio.", "ADMIN_BASE_SERVER");
        if (string.IsNullOrWhiteSpace(dbName))
            throw new AppUserFacingException("El nombre de la base es obligatorio.", "ADMIN_BASE_DBNAME");
        if (string.IsNullOrWhiteSpace(dbUser))
            throw new AppUserFacingException("El usuario SQL es obligatorio.", "ADMIN_BASE_DBUSER");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var current = await GetBaseAsync(idBase, ct).ConfigureAwait(false);
        if (current is null)
            throw new AppUserFacingException("La base seleccionada no existe.", "ADMIN_BASE_NO_EXISTE");

        if (string.IsNullOrWhiteSpace(dbPassword))
            dbPassword = await GetBasePasswordAsync(cn, idBase, ct).ConfigureAwait(false);

        const string sql = """
            UPDATE dbo.bases
            SET idcliente = @IdCliente,
                nombre = @Nombre,
                dbserver = @DbServer,
                dbname = @DbName,
                dbuser = @DbUser,
                dbpassword = @DbPassword
            WHERE id = @IdBase;
            """;

        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            IdBase = idBase,
            IdCliente = normalizedIdCliente,
            Nombre = nombre,
            DbServer = dbServer,
            DbName = dbName,
            DbUser = dbUser,
            DbPassword = dbPassword
        }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task DeleteBaseAsync(int idBase, CancellationToken ct = default)
    {
        if (idBase <= 0)
            throw new AppUserFacingException("La base seleccionada es inválida.", "ADMIN_BASE_ID");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var current = await GetBaseAsync(idBase, ct).ConfigureAwait(false);
        if (current is null)
            throw new AppUserFacingException("La base seleccionada no existe.", "ADMIN_BASE_NO_EXISTE");

        const string sql = "DELETE FROM dbo.bases WHERE id = @IdBase;";
        await cn.ExecuteAsync(new CommandDefinition(sql, new { IdBase = idBase }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Borra por completo un cliente de prueba para poder reusar el mismo CUIT/email en un alta
    /// pública nueva — a diferencia de <see cref="DeleteBaseAsync"/>/<see cref="DeleteUserAsync"/>
    /// (que solo desvinculan una fila puntual), esto limpia TODO lo que <c>/registrarme</c> dejó:
    /// pruebas de módulos, logins centrales, la(s) base(s) registradas y el registro oficial
    /// (CUIT) en ALFANET2007. Si el cliente ya tiene actividad real (conversaciones, comprobantes,
    /// asientos...) el borrado del registro oficial falla por FK — se informa sin abortar el resto,
    /// porque para ese caso no tiene sentido "reciclar" el CUIT igual.
    /// </summary>
    public async Task<ResetClientePruebaResult> ResetClientePruebaAsync(ResetClientePruebaRequest request, CancellationToken ct = default)
    {
        var idCliente = NormalizeKey(request.IdCliente);
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_RESET_CLIENTE_ID");
        if (!await ExistsClienteAsync(idCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_RESET_CLIENTE_NO_EXISTE");

        var bases = (await GetBasesAsync(ct).ConfigureAwait(false))
            .Where(b => string.Equals(b.IdCliente, idCliente, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        await using (var central = new SqlConnection(ConnectionString))
        {
            await central.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = central.BeginTransaction();
            try
            {
                await central.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.ClienteModulos WHERE IdCliente = @IdCliente;", new { IdCliente = idCliente }, tx, cancellationToken: ct)).ConfigureAwait(false);
                await central.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.users WHERE idcliente = @IdCliente;", new { IdCliente = idCliente }, tx, cancellationToken: ct)).ConfigureAwait(false);
                await central.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.bases WHERE idcliente = @IdCliente;", new { IdCliente = idCliente }, tx, cancellationToken: ct)).ConfigureAwait(false);
                await central.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.Clientes WHERE idcliente = @IdCliente;", new { IdCliente = idCliente }, tx, cancellationToken: ct)).ConfigureAwait(false);
                await tx.CommitAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(ct).ConfigureAwait(false);
                throw;
            }
        }

        bool registroOficialEliminado;
        string? motivoNoEliminado = null;
        await using (var gestion = new SqlConnection(AlfaGestionConnectionString))
        {
            await gestion.OpenAsync(ct).ConfigureAwait(false);
            try
            {
                await gestion.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.MA_CUENTASADIC WHERE CODIGO = @IdCliente;", new { IdCliente = idCliente }, cancellationToken: ct)).ConfigureAwait(false);
                var filas = await gestion.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.MA_CUENTAS WHERE CODIGO = @IdCliente;", new { IdCliente = idCliente }, cancellationToken: ct)).ConfigureAwait(false);
                registroOficialEliminado = filas > 0;
            }
            catch (SqlException ex) when (ex.Number is 547) // FK constraint violation
            {
                registroOficialEliminado = false;
                motivoNoEliminado = "El cliente ya tiene actividad real asociada (conversaciones, comprobantes, asientos, etc.), así que el registro oficial con el CUIT no se pudo borrar. El CUIT sigue marcado como usado.";
            }
        }

        var basesFisicasEliminadas = new List<string>();
        if (request.EliminarBaseFisica)
        {
            foreach (var b in bases)
            {
                if (await TryDropBaseFisicaAsync(b, ct).ConfigureAwait(false))
                    basesFisicasEliminadas.Add(b.DbName);
            }
        }

        await appEvents.LogAuditAsync(
            "Central",
            "ResetClientePrueba",
            "Clientes",
            idCliente,
            "Reset completo de cliente de prueba.",
            new { idCliente, request.EliminarBaseFisica, registroOficialEliminado, motivoNoEliminado, basesFisicasEliminadas },
            ct).ConfigureAwait(false);

        return new ResetClientePruebaResult
        {
            RegistroOficialEliminado = registroOficialEliminado,
            MotivoRegistroOficialNoEliminado = motivoNoEliminado,
            BasesFisicasEliminadas = basesFisicasEliminadas
        };
    }

    /// <summary>
    /// DROP DATABASE + DROP LOGIN de una base de prueba. Nunca lanza — si algo falla (server
    /// inalcanzable, permisos, etc.) devuelve <c>false</c> y el resto del reset ya se aplicó igual.
    /// Valida que DbName/DbUser sean alfanuméricos antes de interpolarlos en el DDL (no se pueden
    /// parametrizar nombres de base/login) — nunca deberían ser otra cosa, los genera el propio
    /// sistema al aprovisionar, pero es la única defensa real contra inyección acá.
    /// </summary>
    private async Task<bool> TryDropBaseFisicaAsync(AdminBaseDto b, CancellationToken ct)
    {
        if (!EsIdentificadorSqlSeguro(b.DbName) || (!string.IsNullOrWhiteSpace(b.DbUser) && !EsIdentificadorSqlSeguro(b.DbUser)))
        {
            await appEvents.LogAuditAsync("Central", "ResetClientePruebaDropFisico", "bases", b.DbName, "DbName/DbUser con caracteres no seguros, no se intentó el DROP físico.", new { b.DbName, b.DbUser }, ct).ConfigureAwait(false);
            return false;
        }

        try
        {
            var master = new SqlConnectionStringBuilder(AlfaGestionConnectionString)
            {
                DataSource = b.DbServer,
                InitialCatalog = "master",
                ApplicationName = "AlfaCore-ResetClientePrueba"
            }.ConnectionString;

            await using var cn = new SqlConnection(master);
            await cn.OpenAsync(ct).ConfigureAwait(false);

            var sql = $"""
                IF DB_ID(N'{b.DbName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE {QuoteIdent(b.DbName)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE {QuoteIdent(b.DbName)};
                END
                """;
            await cn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(b.DbUser))
            {
                var dropLoginSql = $"""
                    IF EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'{b.DbUser}')
                        DROP LOGIN {QuoteIdent(b.DbUser)};
                    """;
                await cn.ExecuteAsync(new CommandDefinition(dropLoginSql, cancellationToken: ct)).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync("Central", "ResetClientePruebaDropFisico", ex, "No se pudo eliminar la base física de un cliente de prueba.", new { b.DbName, b.DbServer }, AppEventSeverity.Warning, ct).ConfigureAwait(false);
            return false;
        }
    }

    private static bool EsIdentificadorSqlSeguro(string value)
        => !string.IsNullOrWhiteSpace(value) && value.All(c => char.IsLetterOrDigit(c) || c == '_');

    private static string QuoteIdent(string identifier) => $"[{identifier.Replace("]", "]]")}]";

    public async Task<IReadOnlyList<AdminUserDto>> GetUsersAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                u.[user] AS UserName,
                u.idcliente AS IdCliente,
                ISNULL(c.nombre, '') AS RazonSocial,
                ISNULL(u.password, '') AS Password
            FROM dbo.users u
            LEFT JOIN dbo.Clientes c ON c.idcliente = u.idcliente
            ORDER BY u.[user];
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var rows = await cn.QueryAsync<AdminUserDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToArray();
    }

    public Task<AdminUserDto?> GetUserAsync(string userName, CancellationToken ct = default)
        => QueryUserAsync("WHERE u.[user] = @UserName", new { UserName = NormalizeKey(userName) }, ct);

    public async Task CreateUserAsync(CrearUserRequest request, CancellationToken ct = default)
    {
        var userName = NormalizeKey(request.UserName);
        var idCliente = NormalizeKey(request.IdCliente);
        var password = NormalizeText(request.Password);
        if (string.IsNullOrWhiteSpace(userName))
            throw new AppUserFacingException("El usuario es obligatorio.", "ADMIN_USER_NAME");
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_USER_CLIENTE");
        if (!await ExistsClienteAsync(idCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_USER_CLIENTE_NO_EXISTE");
        if (string.IsNullOrWhiteSpace(password))
            throw new AppUserFacingException("La contraseña es obligatoria.", "ADMIN_USER_PASSWORD");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        var ownerCliente = await GetUserOwnerClienteAsync(cn, userName, ct).ConfigureAwait(false);
        if (ownerCliente is not null)
        {
            var ownerDescripcion = string.IsNullOrWhiteSpace(ownerCliente.RazonSocial)
                ? ownerCliente.IdCliente
                : $"{ownerCliente.IdCliente} - {ownerCliente.RazonSocial}";
            throw new AppUserFacingException(
                $"Ya existe un usuario con ese nombre, asignado al cliente {ownerDescripcion}. Editalo desde el listado si querés pasarlo a este cliente.",
                "ADMIN_USER_DUPLICADO");
        }

        const string sql = """
            INSERT INTO dbo.users ([user], password, idcliente)
            VALUES (@UserName, @Password, @IdCliente);
            """;

        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            UserName = userName,
            Password = password,
            IdCliente = idCliente
        }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task UpdateUserAsync(CrearUserRequest request, CancellationToken ct = default)
    {
        var userName = NormalizeKey(request.UserName);
        var idCliente = NormalizeKey(request.IdCliente);
        var password = NormalizeText(request.Password);
        if (string.IsNullOrWhiteSpace(userName))
            throw new AppUserFacingException("El usuario es obligatorio.", "ADMIN_USER_NAME");
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_USER_CLIENTE");
        if (!await ExistsClienteAsync(idCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_USER_CLIENTE_NO_EXISTE");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        if (!await ExistsUserAsync(cn, userName, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El usuario no existe.", "ADMIN_USER_NO_EXISTE");

        if (string.IsNullOrWhiteSpace(password))
        {
            password = await GetUserPasswordAsync(cn, userName, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(password))
                throw new AppUserFacingException("La contraseña es obligatoria.", "ADMIN_USER_PASSWORD");
        }

        const string sql = """
            UPDATE dbo.users
            SET password = @Password,
                idcliente = @IdCliente
            WHERE [user] = @UserName;
            """;

        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            UserName = userName,
            Password = password,
            IdCliente = idCliente
        }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task DeleteUserAsync(string userName, CancellationToken ct = default)
    {
        var normalized = NormalizeKey(userName);
        if (string.IsNullOrWhiteSpace(normalized))
            throw new AppUserFacingException("El usuario es obligatorio.", "ADMIN_USER_NAME");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        if (!await ExistsUserAsync(cn, normalized, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El usuario no existe.", "ADMIN_USER_NO_EXISTE");

        const string sql = "DELETE FROM dbo.users WHERE [user] = @UserName;";
        await cn.ExecuteAsync(new CommandDefinition(sql, new { UserName = normalized }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MenuRaizOptionDto>> GetMenuRaizOptionsAsync(CancellationToken ct = default)
    {
        var defaultConnectionString = configuration.GetConnectionString("AlfaGestion")
            ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

        const string sql = """
            ;WITH nodos AS (
                SELECT
                    w.Clave,
                    w.PadreClave,
                    ISNULL(NULLIF(w.NombreWeb, ''), w.Clave) AS Nombre,
                    CAST(ISNULL(NULLIF(w.NombreWeb, ''), w.Clave) AS nvarchar(400)) AS Ruta,
                    CAST(CASE WHEN ISNULL(w.HabilitadoWeb, 1) = 1 AND NULLIF(LTRIM(RTRIM(w.RutaWeb)), '') IS NOT NULL
                        THEN 1 ELSE 0 END AS bit) AS TienePantalla
                FROM dbo.ALFACORE_MENU_WEB w
                WHERE UPPER(LTRIM(RTRIM(ISNULL(w.Menu, '')))) = N'ALFA'
                  AND (w.PadreClave IS NULL OR LTRIM(RTRIM(w.PadreClave)) = '')
                  AND ISNULL(w.Clave, '') <> ''

                UNION ALL

                SELECT
                    w.Clave,
                    w.PadreClave,
                    ISNULL(NULLIF(w.NombreWeb, ''), w.Clave),
                    CAST(n.Ruta + N' > ' + ISNULL(NULLIF(w.NombreWeb, ''), w.Clave) AS nvarchar(400)),
                    CAST(CASE WHEN ISNULL(w.HabilitadoWeb, 1) = 1 AND NULLIF(LTRIM(RTRIM(w.RutaWeb)), '') IS NOT NULL
                        THEN 1 ELSE 0 END AS bit)
                FROM dbo.ALFACORE_MENU_WEB w
                JOIN nodos n ON w.PadreClave = n.Clave
                WHERE UPPER(LTRIM(RTRIM(ISNULL(w.Menu, '')))) = N'ALFA'
                  AND ISNULL(w.Clave, '') <> ''
            ), ramasVisibles AS (
                SELECT Clave, PadreClave FROM nodos WHERE TienePantalla = 1
                UNION ALL
                SELECT n.Clave, n.PadreClave
                FROM nodos n
                JOIN ramasVisibles r ON n.Clave = r.PadreClave
            )
            SELECT LTRIM(RTRIM(n.Clave)) AS Clave,
                   ISNULL(LTRIM(RTRIM(n.PadreClave)), '') AS PadreClave,
                   n.Nombre, n.Ruta
            FROM nodos n
            WHERE EXISTS (SELECT 1 FROM ramasVisibles r WHERE r.Clave = n.Clave)
            ORDER BY n.Ruta;
            """;

        await using var cn = new SqlConnection(defaultConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var rows = await cn.QueryAsync<MenuRaizOptionDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToArray();
    }

    public async Task<IReadOnlyList<ModuloDto>> GetModulosAsync(CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await QueryModulosAsync(cn, ct).ConfigureAwait(false);
    }

    public async Task<ModuloDto?> GetModuloAsync(int idModulo, CancellationToken ct = default)
    {
        var modulos = await GetModulosAsync(ct).ConfigureAwait(false);
        return modulos.FirstOrDefault(m => m.Id == idModulo);
    }

    public async Task CreateModuloAsync(CrearModuloRequest request, CancellationToken ct = default)
    {
        VerificarAdministradorModulos();
        var codigo = NormalizeKey(request.Codigo).ToUpperInvariant();
        var nombre = NormalizeText(request.Nombre);
        var clavesMenu = NormalizarOpcionesMenu(request.ClavesMenu);

        if (string.IsNullOrWhiteSpace(codigo))
            throw new AppUserFacingException("El código del módulo es obligatorio.", "ADMIN_MODULO_CODIGO");
        if (string.IsNullOrWhiteSpace(nombre))
            throw new AppUserFacingException("El nombre del módulo es obligatorio.", "ADMIN_MODULO_NOMBRE");
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        if (await ExistsModuloCodigoAsync(cn, codigo, null, ct).ConfigureAwait(false))
            throw new AppUserFacingException("Ya existe un módulo con ese código.", "ADMIN_MODULO_DUPLICADO");

        if (clavesMenu.Length > 0)
            await PrepararOpcionesMenuAsync(cn, ct).ConfigureAwait(false);

        await using var tx = cn.BeginTransaction();
        try
        {
            const string insertSql = """
                INSERT INTO dbo.Modulos (Codigo, Nombre, Descripcion, MenuKeyRaiz, Precio, Activo)
                VALUES (@Codigo, @Nombre, @Descripcion, NULL, @Precio, 1);
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """;

            var newId = await cn.ExecuteScalarAsync<int>(new CommandDefinition(insertSql, new
            {
                Codigo = codigo,
                Nombre = nombre,
                Descripcion = string.IsNullOrWhiteSpace(request.Descripcion) ? null : request.Descripcion.Trim(),
                request.Precio
            }, tx, cancellationToken: ct)).ConfigureAwait(false);

            if (clavesMenu.Length > 0)
                await ReplaceOpcionesMenuAsync(cn, tx, newId, clavesMenu, ct).ConfigureAwait(false);
            await ReplaceDependenciasAsync(cn, tx, newId, request.Dependencias, ct).ConfigureAwait(false);
            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task UpdateModuloAsync(CrearModuloRequest request, CancellationToken ct = default)
    {
        VerificarAdministradorModulos();
        if (request.Id is not int id || id <= 0)
            throw new AppUserFacingException("El módulo seleccionado es inválido.", "ADMIN_MODULO_ID");

        var codigo = NormalizeKey(request.Codigo).ToUpperInvariant();
        var nombre = NormalizeText(request.Nombre);
        var clavesMenu = NormalizarOpcionesMenu(request.ClavesMenu);

        if (string.IsNullOrWhiteSpace(codigo))
            throw new AppUserFacingException("El código del módulo es obligatorio.", "ADMIN_MODULO_CODIGO");
        if (string.IsNullOrWhiteSpace(nombre))
            throw new AppUserFacingException("El nombre del módulo es obligatorio.", "ADMIN_MODULO_NOMBRE");
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        if (await ExistsModuloCodigoAsync(cn, codigo, id, ct).ConfigureAwait(false))
            throw new AppUserFacingException("Ya existe otro módulo con ese código.", "ADMIN_MODULO_DUPLICADO");

        if (clavesMenu.Length > 0)
            await PrepararOpcionesMenuAsync(cn, ct).ConfigureAwait(false);

        await using var tx = cn.BeginTransaction();
        try
        {
            const string sql = """
                UPDATE dbo.Modulos
                SET Codigo = @Codigo,
                    Nombre = @Nombre,
                    Descripcion = @Descripcion,
                    MenuKeyRaiz = CASE WHEN UPPER(LTRIM(RTRIM(MenuKeyRaiz))) IN @ClavesMenu THEN MenuKeyRaiz END,
                    Precio = @Precio
                WHERE Id = @Id;

                SELECT ISNULL(UPPER(LTRIM(RTRIM(MenuKeyRaiz))), '') FROM dbo.Modulos WHERE Id = @Id;
                """;

            var raizHistorica = await cn.QuerySingleOrDefaultAsync<string>(new CommandDefinition(sql, new
            {
                Id = id,
                Codigo = codigo,
                Nombre = nombre,
                Descripcion = string.IsNullOrWhiteSpace(request.Descripcion) ? null : request.Descripcion.Trim(),
                ClavesMenu = clavesMenu,
                request.Precio
            }, tx, cancellationToken: ct)).ConfigureAwait(false);

            if (raizHistorica is null)
                throw new AppUserFacingException("El módulo ya no existe. Actualizá el listado.", "ADMIN_MODULO_NO_EXISTE");

            await ReplaceOpcionesMenuAsync(cn, tx, id, clavesMenu.Where(clave => clave != raizHistorica).ToArray(), ct).ConfigureAwait(false);
            await ReplaceDependenciasAsync(cn, tx, id, request.Dependencias, ct).ConfigureAwait(false);
            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public async Task DeleteModuloAsync(int idModulo, CancellationToken ct = default)
    {
        if (idModulo <= 0)
            throw new AppUserFacingException("El módulo seleccionado es inválido.", "ADMIN_MODULO_ID");

        // Baja lógica: un DELETE físico chocaría con la FK de ClienteModulos/ModulosDependencias
        // en cuanto algún cliente lo tenga activo o algún otro módulo dependa de él.
        const string sql = "UPDATE dbo.Modulos SET Activo = 0 WHERE Id = @Id;";
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await cn.ExecuteAsync(new CommandDefinition(sql, new { Id = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ClienteModuloDto>> GetClienteModulosAsync(string idCliente, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(idCliente);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            return [];

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        var modulos = await QueryModulosAsync(cn, ct).ConfigureAwait(false);
        var esLegacy = await IsClienteLegacyAsync(cn, normalizedIdCliente, ct).ConfigureAwait(false);

        const string activosSql = """
            SELECT cm.IdModulo, cm.Estado, cm.ActivadoUtc, cm.ActivadoPor, cm.SolicitadoUtc, cm.SolicitadoPor,
                   cm.PruebaVenceUtc, cm.IdPlan, p.Nombre AS PlanNombre, p.TipoFacturacion AS PlanTipoFacturacion,
                   cm.PrecioContratado, cm.MonedaContratada, cm.FechaProximoCobro,
                   ISNULL(cm.RenovacionAutomatica, 1) AS RenovacionAutomatica
            FROM dbo.ClienteModulos cm
            LEFT JOIN dbo.Planes p ON p.Id = cm.IdPlan
            WHERE cm.IdCliente = @IdCliente;
            """;
        var activos = (await cn.QueryAsync<ClienteModuloRow>(new CommandDefinition(activosSql, new { IdCliente = normalizedIdCliente }, cancellationToken: ct)).ConfigureAwait(false))
            .ToDictionary(x => x.IdModulo);

        const string dependenciaSql = "SELECT DISTINCT IdModuloDependeDe FROM dbo.ModulosDependencias;";
        var esDependenciaSet = (await cn.QueryAsync<int>(new CommandDefinition(dependenciaSql, cancellationToken: ct)).ConfigureAwait(false)).ToHashSet();

        return modulos
            .Where(m => m.Activo)
            .Select(m =>
            {
                activos.TryGetValue(m.Id, out var activoRow);
                var explicito = CompraIaHabilitacion.RequiereActivacionExplicita(m.Codigo);
                var legacyHabilita = esLegacy && !explicito;
                var estaActivo = legacyHabilita || (explicito
                    ? CompraIaHabilitacion.EstaActivo(activoRow?.Estado, activoRow?.PruebaVenceUtc, DateTime.UtcNow)
                    : string.Equals(activoRow?.Estado, ClienteModuloEstados.Activo, StringComparison.OrdinalIgnoreCase)
                      || EstaEnPruebaVigente(activoRow?.Estado, activoRow?.PruebaVenceUtc));

                return new ClienteModuloDto
                {
                    IdModulo = m.Id,
                    Codigo = m.Codigo,
                    Nombre = m.Nombre,
                    Precio = m.Precio,
                    EsDependenciaDeOtro = esDependenciaSet.Contains(m.Id),
                    EstaActivo = estaActivo,
                    Estado = legacyHabilita ? ClienteModuloEstados.Activo : (activoRow?.Estado ?? string.Empty),
                    ActivadoUtc = activoRow?.ActivadoUtc,
                    ActivadoPor = activoRow?.ActivadoPor,
                    SolicitadoUtc = activoRow?.SolicitadoUtc,
                    SolicitadoPor = activoRow?.SolicitadoPor,
                    PruebaVenceUtc = activoRow?.PruebaVenceUtc,
                    IdPlan = activoRow?.IdPlan,
                    PlanNombre = activoRow?.PlanNombre,
                    PlanTipoFacturacion = activoRow?.PlanTipoFacturacion,
                    PrecioContratado = activoRow?.PrecioContratado,
                    MonedaContratada = activoRow?.MonedaContratada,
                    FechaProximoCobro = activoRow?.FechaProximoCobro,
                    RenovacionAutomatica = activoRow?.RenovacionAutomatica ?? true
                };
            })
            .OrderBy(x => x.Nombre)
            .ToArray();
    }

    /// <summary>Mismas 3 ramas que GetClienteModulosAsync (legacy/explícito/prueba vigente), pivotadas
    /// por módulo: 3 consultas (clientes+legacy, el módulo, ClienteModulos de ese módulo) en vez de
    /// N+1 -- una por cliente.</summary>
    public async Task<IReadOnlyList<AdminClienteConModuloDto>> GetClientesPorModuloAsync(int idModulo, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        const string clientesSql = """
            SELECT idcliente AS IdCliente, ISNULL(nombre,'') AS RazonSocial, ISNULL(idweb,'') AS IdWeb,
                   ISNULL(EsClienteLegacy,0) AS EsClienteLegacy
            FROM dbo.Clientes
            ORDER BY ISNULL(nombre, ''), idcliente;
            """;
        var clientes = (await cn.QueryAsync<ClienteLegacyRow>(
            new CommandDefinition(clientesSql, cancellationToken: ct)).ConfigureAwait(false)).ToArray();

        var modulo = (await QueryModulosAsync(cn, ct).ConfigureAwait(false)).FirstOrDefault(m => m.Id == idModulo);
        if (modulo is null)
            return [];

        const string activosSql = "SELECT IdCliente, Estado, ActivadoUtc, PruebaVenceUtc FROM dbo.ClienteModulos WHERE IdModulo = @IdModulo;";
        var activos = (await cn.QueryAsync<ClienteModuloPorModuloRow>(new CommandDefinition(activosSql, new { IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false))
            .ToDictionary(x => x.IdCliente, StringComparer.OrdinalIgnoreCase);

        var explicito = CompraIaHabilitacion.RequiereActivacionExplicita(modulo.Codigo);

        return clientes.Select(c =>
        {
            activos.TryGetValue(c.IdCliente, out var activoRow);
            var legacyHabilita = c.EsClienteLegacy && !explicito;
            var estaActivo = legacyHabilita || (explicito
                ? CompraIaHabilitacion.EstaActivo(activoRow?.Estado, activoRow?.PruebaVenceUtc, DateTime.UtcNow)
                : string.Equals(activoRow?.Estado, ClienteModuloEstados.Activo, StringComparison.OrdinalIgnoreCase)
                  || EstaEnPruebaVigente(activoRow?.Estado, activoRow?.PruebaVenceUtc));

            return new AdminClienteConModuloDto
            {
                IdCliente = c.IdCliente,
                RazonSocial = c.RazonSocial,
                IdWeb = c.IdWeb,
                EsClienteLegacy = c.EsClienteLegacy,
                EstaActivo = estaActivo,
                Estado = legacyHabilita ? ClienteModuloEstados.Activo : (activoRow?.Estado ?? string.Empty),
                ActivadoUtc = activoRow?.ActivadoUtc,
                PruebaVenceUtc = activoRow?.PruebaVenceUtc
            };
        }).ToArray();
    }

    public async Task ActivarModuloAsync(ActivarModuloRequest request, CancellationToken ct = default)
    {
        var idCliente = NormalizeKey(request.IdCliente);
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_CLIENTEMODULO_CLIENTE");
        if (!await ExistsClienteAsync(idCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_CLIENTEMODULO_CLIENTE_NO_EXISTE");

        await ActivarConEstadoAsync(idCliente, request.IdModulo, ClienteModuloEstados.Activo, NormalizeText(request.ActivadoPor), pruebaVenceUtc: null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Autoservicio: arranca la prueba gratuita de <see cref="PruebaModuloDefaults.DiasDuracion"/>
    /// días para los módulos elegidos al confirmar el registro público. Las dependencias
    /// obligatorias (Clientes/Técnicos) se activan directo como <c>Activo</c> sin cargo, igual
    /// que en <see cref="ActivarModuloAsync"/> — solo el/los módulo(s) elegidos por el cliente
    /// quedan en <c>Prueba</c> con vencimiento. No baja de categoría un módulo que ya esté
    /// <c>Activo</c> (pagado) para ese cliente.
    /// </summary>
    public async Task IniciarPruebaModulosAsync(IniciarPruebaModulosRequest request, CancellationToken ct = default)
    {
        var idCliente = NormalizeKey(request.IdCliente);
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_CLIENTEMODULO_CLIENTE");
        if (!await ExistsClienteAsync(idCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_CLIENTEMODULO_CLIENTE_NO_EXISTE");

        var idsElegidos = (request.IdsModulos ?? []).Distinct().ToArray();
        if (idsElegidos.Length == 0)
            return;

        // Cada módulo se activa de forma independiente: si a uno le falla el aprovisionamiento
        // externo (hoy solo AlfaKnowledge llama a otro servicio), el módulo en sí queda igual en
        // Prueba (el commit a ClienteModulos ya pasó antes de intentar aprovisionar) y el resto de
        // los módulos elegidos no se ven afectados. Recién al final, si hubo fallas, se informa
        // cuáles para que el usuario sepa que esos puntualmente necesitan reintentarse.
        var pruebaVenceUtc = DateTime.UtcNow.AddDays(PruebaModuloDefaults.DiasDuracion);
        var fallas = new List<string>();
        foreach (var idModulo in idsElegidos)
        {
            try
            {
                await ActivarConEstadoAsync(idCliente, idModulo, ClienteModuloEstados.Prueba, activadoPor: "auto-registro", pruebaVenceUtc, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await appEvents.LogErrorAsync(
                    "Central",
                    "IniciarPruebaModulo",
                    ex,
                    "Un módulo de la prueba gratuita autoservicio no se pudo activar del todo.",
                    new { idCliente, idModulo },
                    AppEventSeverity.Warning,
                    ct).ConfigureAwait(false);
                fallas.Add(ex.Message);
            }
        }

        if (fallas.Count > 0)
        {
            throw new AppUserFacingException(
                $"Se activó la prueba de los módulos elegidos, pero hubo un problema con {fallas.Count} de ellos: {string.Join(" | ", fallas)}",
                "ADMIN_PRUEBA_MODULOS_PARCIAL");
        }
    }

    /// <summary>
    /// Núcleo compartido por <see cref="ActivarModuloAsync"/> (activación real, pagada) y
    /// <see cref="IniciarPruebaModulosAsync"/> (prueba gratuita autoservicio): resuelve la
    /// cascada de dependencias obligatorias (siempre se activan como <c>Activo</c>, sin cargo),
    /// aplica el estado pedido al módulo elegido y dispara el aprovisionamiento de AlfaKnowledge
    /// si corresponde. No baja de categoría un módulo que ya esté <c>Activo</c> para ese cliente
    /// (evita que una prueba iniciada por error retroceda un contrato pago).
    /// </summary>
    private async Task ActivarConEstadoAsync(string idCliente, int idModulo, string estado, string? activadoPor, DateTime? pruebaVenceUtc, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        var modulos = await QueryModulosAsync(cn, ct).ConfigureAwait(false);
        if (modulos.All(m => m.Id != idModulo || !m.Activo))
            throw new AppUserFacingException("El módulo seleccionado no existe o está dado de baja.", "ADMIN_CLIENTEMODULO_MODULO_NO_EXISTE");

        // Las dependencias se activan en cascada junto con el módulo pedido, sin cargo aparte
        // (decisión de producto — ver docs/gestion/CONTINUIDAD_MODULOS_ADMINISTRAR.md).
        var idsAActivar = ResolveDependenciasTransitivas(modulos, idModulo);

        const string estadoActualSql = "SELECT Estado FROM dbo.ClienteModulos WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;";
        const string upsertSql = """
            IF EXISTS (SELECT 1 FROM dbo.ClienteModulos WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo)
                UPDATE dbo.ClienteModulos
                SET Estado = @Estado, ActivadoUtc = GETUTCDATE(), ActivadoPor = @ActivadoPor, PruebaVenceUtc = @PruebaVenceUtc
                WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;
            ELSE
                INSERT INTO dbo.ClienteModulos (IdCliente, IdModulo, Estado, ActivadoPor, PruebaVenceUtc)
                VALUES (@IdCliente, @IdModulo, @Estado, @ActivadoPor, @PruebaVenceUtc);
            """;

        await using var tx = cn.BeginTransaction();
        try
        {
            foreach (var id in idsAActivar)
            {
                // El módulo pedido directamente recibe el estado pedido (Activo o Prueba); las
                // dependencias arrastradas siempre van directo a Activo sin cargo.
                var esModuloDirecto = id == idModulo;
                if (!esModuloDirecto && CompraIaHabilitacion.RequiereActivacionExplicita(modulos.First(m => m.Id == id).Codigo))
                    continue; // Esta autorización no se hereda de otros módulos.
                var estadoAAplicar = esModuloDirecto ? estado : ClienteModuloEstados.Activo;
                var venceAAplicar = esModuloDirecto ? pruebaVenceUtc : null;

                var estadoActual = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(estadoActualSql, new { IdCliente = idCliente, IdModulo = id }, tx, cancellationToken: ct)).ConfigureAwait(false);
                if (string.Equals(estadoActual, ClienteModuloEstados.Activo, StringComparison.OrdinalIgnoreCase))
                    continue; // ya es un contrato pago activo — nunca lo retrocedemos a Prueba.

                await cn.ExecuteAsync(new CommandDefinition(upsertSql, new
                {
                    IdCliente = idCliente,
                    IdModulo = id,
                    Estado = estadoAAplicar,
                    ActivadoPor = string.IsNullOrWhiteSpace(activadoPor) ? null : activadoPor,
                    PruebaVenceUtc = venceAAplicar
                }, tx, cancellationToken: ct)).ConfigureAwait(false);
            }

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }

        // Si el módulo activado directamente (no una dependencia arrastrada) es AlfaKnowledge,
        // aprovisionamos su base de conocimiento en el momento del contrato (o de la prueba) en
        // vez de dejarlo para carga manual — ver docs/gestion/CONTINUIDAD_MODULOS_ADMINISTRAR.md.
        var moduloActivado = modulos.FirstOrDefault(m => m.Id == idModulo);
        if (moduloActivado is not null && string.Equals(moduloActivado.Codigo, AlfaKnowledgeModuloCodigo, StringComparison.OrdinalIgnoreCase))
        {
            await ProvisionAlfaKnowledgeAsync(idCliente, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Crea (si todavía no existe) la base de conocimiento del cliente en AlfaKnowledge y guarda
    /// la conexión resultante en su propia base (TA_CONFIGURACION), sin depender de que el
    /// superadmin tenga esa base como sesión activa. No aborta la activación del módulo si algo
    /// sale mal — el módulo queda activo igual, y esto se puede reintentar volviendo a activar.
    /// </summary>
    private async Task ProvisionAlfaKnowledgeAsync(string idCliente, CancellationToken ct)
    {
        var tenantConnectionString = await ResolveClienteConnectionStringAsync(idCliente, ct).ConfigureAwait(false);
        if (tenantConnectionString is null)
        {
            throw new AppUserFacingException(
                "El módulo AlfaKnowledge quedó activo, pero el cliente todavía no tiene una base de ERP registrada para guardar la conexión. Cargala en Administrar y volvé a activar el módulo.",
                "ADMIN_ALFAKNOWLEDGE_SIN_BASE");
        }

        if (await TieneAlfaKnowledgeConfiguradoAsync(tenantConnectionString, ct).ConfigureAwait(false))
            return;

        var baseUrl = configuration["AlfaKnowledge:BaseUrl"];
        var externalApiKey = configuration["AlfaKnowledge:ExternalApiKey"];
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(externalApiKey))
        {
            throw new AppUserFacingException(
                "El módulo AlfaKnowledge quedó activo, pero falta configurar AlfaKnowledge:BaseUrl / AlfaKnowledge:ExternalApiKey en el servidor para poder aprovisionar la base automáticamente.",
                "ADMIN_ALFAKNOWLEDGE_SIN_CONFIG");
        }

        var databaseName = BuildAlfaKnowledgeDatabaseName(idCliente);

        var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Add("X-Api-Key", externalApiKey);

        HttpResponseMessage response;
        try
        {
            response = await client.PostAsJsonAsync(
                $"{baseUrl.TrimEnd('/')}/api/external/knowledge-bases",
                new { name = $"Cliente {idCliente}", databaseName, qdrantCollectionName = (string?)null, setAsDefault = false },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new AppUserFacingException(
                "El módulo AlfaKnowledge quedó activo, pero no se pudo contactar al servidor de AlfaKnowledge para crear la base. Reintentá más tarde volviendo a activar el módulo.",
                "ADMIN_ALFAKNOWLEDGE_SIN_CONEXION",
                ex);
        }

        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new AppUserFacingException(
                $"El módulo AlfaKnowledge quedó activo, pero AlfaKnowledge rechazó la creación de la base ({(int)response.StatusCode}). Detalle: {detail}",
                "ADMIN_ALFAKNOWLEDGE_PROVISION_FALLO");
        }

        var payload = await response.Content.ReadFromJsonAsync<AlfaKnowledgeProvisionResponse>(cancellationToken: ct).ConfigureAwait(false);
        var knowledgeBaseId = payload?.KnowledgeBase?.Id;
        if (knowledgeBaseId is null)
        {
            throw new AppUserFacingException(
                "El módulo AlfaKnowledge quedó activo, pero la respuesta de AlfaKnowledge no incluyó el id de la base creada.",
                "ADMIN_ALFAKNOWLEDGE_RESPUESTA_INVALIDA");
        }

        await conversacionesConfigService.SaveAlfaKnowledgeConfigForConnectionAsync(
            tenantConnectionString,
            new ConversacionAlfaKnowledgeConfigDto
            {
                BaseUrl = baseUrl,
                ApiKey = externalApiKey,
                KnowledgeBaseId = knowledgeBaseId.Value.ToString(),
                TimeoutSeconds = 15
            },
            ct).ConfigureAwait(false);
    }

    private async Task<bool> TieneAlfaKnowledgeConfiguradoAsync(string tenantConnectionString, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (1) VALOR
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'CONV_ALFAKNOWLEDGE_KNOWLEDGE_BASE_ID';
            """;

        await using var cn = new SqlConnection(tenantConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var value = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(value);
    }

    /// <summary>
    /// Cliente dueño de la base actualmente activa en la sesión — NO el cliente de la cuenta
    /// central con la que se logueó. Para un superadmin de Alfa parado en la base de otro
    /// cliente (caso normal en Administrar), son cosas distintas: <c>appUserSession.CurrentUser.IdCliente</c>
    /// es "quién soy yo", esto es "de qué cliente son los datos que estoy mirando ahora" — lo
    /// segundo es lo que hay que usar para filtrar módulos/menú. Cae a
    /// <c>appUserSession.CurrentUser.IdCliente</c> si todavía no hay una base activa resuelta.
    /// </summary>
    private async Task<string?> ResolveIdClienteDeBaseActivaAsync(CancellationToken ct)
    {
        var activeSession = sessionService.GetActiveSession();
        if (activeSession is not null && activeSession.BaseId > 0)
        {
            const string sql = "SELECT idcliente FROM dbo.bases WHERE id = @IdBase;";
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            var idClienteDeBase = await cn.ExecuteScalarAsync<string?>(
                new CommandDefinition(sql, new { IdBase = activeSession.BaseId }, cancellationToken: ct)).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(idClienteDeBase))
                return idClienteDeBase;
        }

        return appUserSession.CurrentUser?.IdCliente;
    }

    private async Task<string?> ResolveClienteConnectionStringAsync(string idCliente, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (1)
                id AS IdBase,
                idcliente AS IdCliente,
                ISNULL(nombre, '') AS Nombre,
                ISNULL(dbserver, '') AS DbServer,
                ISNULL(dbname, '') AS DbName,
                ISNULL(dbuser, '') AS DbUser,
                ISNULL(dbpassword, '') AS DbPassword
            FROM dbo.bases
            WHERE idcliente = @IdCliente
            ORDER BY id;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var row = await cn.QuerySingleOrDefaultAsync<AdminBaseDto>(
            new CommandDefinition(sql, new { IdCliente = idCliente }, cancellationToken: ct)).ConfigureAwait(false);

        if (row is null || string.IsNullOrWhiteSpace(row.DbServer) || string.IsNullOrWhiteSpace(row.DbName))
            return null;

        return new SqlConnectionStringBuilder
        {
            DataSource = row.DbServer,
            InitialCatalog = row.DbName,
            UserID = row.DbUser,
            Password = row.DbPassword,
            TrustServerCertificate = true,
            ApplicationName = "AlfaCore"
        }.ConnectionString;
    }

    private static string BuildAlfaKnowledgeDatabaseName(string idCliente)
    {
        var sanitized = new string(idCliente.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return $"AK_{sanitized}";
    }

    private sealed class AlfaKnowledgeProvisionResponse
    {
        public AlfaKnowledgeProvisionKnowledgeBase? KnowledgeBase { get; set; }
    }

    private sealed class AlfaKnowledgeProvisionKnowledgeBase
    {
        public Guid Id { get; set; }
    }

    public async Task SuspenderModuloAsync(string idCliente, int idModulo, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(idCliente);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_CLIENTEMODULO_CLIENTE");

        const string sql = """
            UPDATE dbo.ClienteModulos
            SET Estado = N'Suspendido'
            WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await cn.ExecuteAsync(new CommandDefinition(sql, new { IdCliente = normalizedIdCliente, IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Contrata un Plan para un cliente — ver <see cref="ICentralAdminService.ContratarPlanAsync"/>.
    /// Reusa <see cref="ActivarConEstadoAsync"/> para la cascada de dependencias obligatorias y el
    /// aprovisionamiento de AlfaKnowledge; después sella el contrato (Plan/precio/próximo cobro)
    /// con un UPDATE aparte, igual de simple que el resto de las operaciones de este servicio.
    /// </summary>
    public async Task ContratarPlanAsync(string idCliente, int idPlan, string contratadoPor, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(idCliente);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_PLAN_CLIENTE");
        if (!await ExistsClienteAsync(normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_PLAN_CLIENTE_NO_EXISTE");

        var plan = await GetPlanRowAsync(idPlan, ct).ConfigureAwait(false);
        if (plan is null || !plan.Activo)
            throw new AppUserFacingException("El plan seleccionado no existe o está dado de baja.", "ADMIN_PLAN_NO_EXISTE");

        var normalizedContratadoPor = NormalizeText(contratadoPor);

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        // "No usó prueba antes para ese módulo" = nunca se cargó PruebaVenceUtc en su fila de
        // ClienteModulos (sea cual sea el estado actual). Si ya lo tuvo, esta contratación arranca
        // directo en Activo aunque el plan tenga DiasPrueba > 0. Ver ClienteYaUsoPruebaModuloAsync
        // (misma lógica, expuesta públicamente para que el registro público la reuse).
        var yaUsoPrueba = await ClienteYaUsoPruebaModuloAsync(normalizedIdCliente, plan.IdModulo, ct).ConfigureAwait(false);
        var arrancaEnPrueba = plan.DiasPrueba > 0 && !yaUsoPrueba;
        var pruebaVenceUtc = arrancaEnPrueba ? DateTime.UtcNow.AddDays(plan.DiasPrueba) : (DateTime?)null;
        var estado = arrancaEnPrueba ? ClienteModuloEstados.Prueba : ClienteModuloEstados.Activo;

        await ActivarConEstadoAsync(normalizedIdCliente, plan.IdModulo, estado, normalizedContratadoPor, pruebaVenceUtc, ct).ConfigureAwait(false);

        // El primer cobro se calcula desde el fin de la prueba (si arrancó en Prueba) o desde ahora
        // (contratación directa). Ver PlanBillingHelper para el detalle de cada TipoFacturacion.
        var baseCiclo = pruebaVenceUtc ?? DateTime.UtcNow;
        var fechaProximoCobro = PlanBillingHelper.CalcularProximoCobro(plan.TipoFacturacion, baseCiclo, plan.CantidadIncluida);
        // Cobro por adelantado: el primer cargo sale al contratar (o al terminar la prueba).
        if (fechaProximoCobro is not null && await CobroSuscripcionesReglas.EsAdelantadoAsync(cn, plan.Id, ct).ConfigureAwait(false))
            fechaProximoCobro = baseCiclo;

        const string contratoSql = """
            UPDATE dbo.ClienteModulos
            SET IdPlan = @IdPlan,
                PrecioContratado = @Precio,
                MonedaContratada = @Moneda,
                FechaProximoCobro = @FechaProximoCobro,
                RenovacionAutomatica = @RenovacionAutomatica
            WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;
            """;
        await cn.ExecuteAsync(new CommandDefinition(contratoSql, new
        {
            IdPlan = plan.Id,
            plan.Precio,
            plan.Moneda,
            FechaProximoCobro = fechaProximoCobro,
            RenovacionAutomatica = plan.RenovacionAutomaticaDefault,
            IdCliente = normalizedIdCliente,
            IdModulo = plan.IdModulo
        }, cancellationToken: ct)).ConfigureAwait(false);

        await appEvents.LogAuditAsync(
            "Central", "ContratarPlan", "ClienteModulos", normalizedIdCliente,
            $"Plan '{plan.Codigo}' contratado para el módulo {plan.IdModulo} (estado {estado}).",
            new { normalizedIdCliente, plan.Id, plan.IdModulo, estado, fechaProximoCobro }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Cambia el plan contratado — ver <see cref="ICentralAdminService.CambiarPlanAsync"/>. Sin
    /// prorrateo: solo actualiza el contrato, el período en curso (y su cargo ya emitido, si lo
    /// hay) no se tocan.
    /// </summary>
    public async Task CambiarPlanAsync(string idCliente, int idModulo, int nuevoIdPlan, string cambiadoPor, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(idCliente);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_PLAN_CLIENTE");
        if (!await ExistsClienteAsync(normalizedIdCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_PLAN_CLIENTE_NO_EXISTE");

        var plan = await GetPlanRowAsync(nuevoIdPlan, ct).ConfigureAwait(false);
        if (plan is null || !plan.Activo)
            throw new AppUserFacingException("El plan seleccionado no existe o está dado de baja.", "ADMIN_PLAN_NO_EXISTE");
        if (plan.IdModulo != idModulo)
            throw new AppUserFacingException("El plan elegido no pertenece a este módulo.", "ADMIN_PLAN_MODULO_MISMATCH");

        const string sql = """
            UPDATE dbo.ClienteModulos
            SET IdPlan = @IdPlan, PrecioContratado = @Precio, MonedaContratada = @Moneda
            WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var filas = await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            IdPlan = plan.Id,
            plan.Precio,
            plan.Moneda,
            IdCliente = normalizedIdCliente,
            IdModulo = idModulo
        }, cancellationToken: ct)).ConfigureAwait(false);

        if (filas == 0)
            throw new AppUserFacingException("El cliente no tiene contratado ese módulo todavía.", "ADMIN_PLAN_MODULO_NO_CONTRATADO");

        await appEvents.LogAuditAsync(
            "Central", "CambiarPlan", "ClienteModulos", normalizedIdCliente,
            $"Plan cambiado a '{plan.Codigo}' para el módulo {idModulo}. Efectivo desde el próximo período (sin prorrateo).",
            new { normalizedIdCliente, idModulo, nuevoIdPlan = plan.Id, cambiadoPor = NormalizeText(cambiadoPor) }, ct).ConfigureAwait(false);
    }

    public async Task<bool> ClienteYaUsoPruebaModuloAsync(string idCliente, int idModulo, CancellationToken ct = default)
    {
        var normalizedIdCliente = NormalizeKey(idCliente);
        if (string.IsNullOrWhiteSpace(normalizedIdCliente))
            return false;

        const string sql = "SELECT PruebaVenceUtc FROM dbo.ClienteModulos WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;";
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var pruebaPrevia = await cn.ExecuteScalarAsync<DateTime?>(new CommandDefinition(sql, new { IdCliente = normalizedIdCliente, IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
        return pruebaPrevia is not null;
    }

    private async Task<PlanContratoRow?> GetPlanRowAsync(int idPlan, CancellationToken ct)
    {
        const string sql = """
            SELECT Id, IdModulo, Codigo, TipoFacturacion, Precio, Moneda, DiasPrueba, DiasGracia,
                   CantidadIncluida, RenovacionAutomaticaDefault, Activo
            FROM dbo.Planes
            WHERE Id = @IdPlan;
            """;
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await cn.QuerySingleOrDefaultAsync<PlanContratoRow>(new CommandDefinition(sql, new { IdPlan = idPlan }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Pruebas gratuitas vigentes que vencen dentro de <paramref name="diasAntes"/> días y todavía
    /// no recibieron un aviso en las últimas 24hs — para el job de recordatorios. El email sale
    /// de <c>dbo.users</c> (mismo login con el que el cliente se registró), no de <c>dbo.Clientes</c>
    /// (que no tiene columna de email).
    /// </summary>
    public async Task<IReadOnlyList<PruebaModuloRecordatorioDto>> GetPruebasPorVencerAsync(int diasAntes, CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                cm.IdCliente,
                ISNULL(c.nombre, '') AS ClienteNombre,
                ISNULL(u.[user], '') AS Email,
                cm.IdModulo,
                m.Codigo,
                m.Nombre,
                -- Precio y moneda salen siempre del mismo origen, en este orden: lo contratado, el plan
                -- contratado y el plan mensual más barato del catálogo del módulo (los planes sí tienen
                -- moneda). El precio de lista de Modulos no tiene moneda: solo se usa si no hay ningún
                -- plan, y se informa en USD.
                COALESCE(cm.PrecioContratado, p.Precio, pd.Precio, m.Precio) AS Precio,
                COALESCE(NULLIF(LTRIM(RTRIM(cm.MonedaContratada)), ''), NULLIF(LTRIM(RTRIM(p.Moneda)), ''), NULLIF(LTRIM(RTRIM(pd.Moneda)), ''), N'USD') AS Moneda,
                COALESCE(p.Nombre, pd.Nombre) AS PlanNombre,
                COALESCE(p.TipoFacturacion, pd.TipoFacturacion) AS TipoFacturacion,
                cm.PruebaVenceUtc
            FROM dbo.ClienteModulos cm
            JOIN dbo.Modulos m ON m.Id = cm.IdModulo
            LEFT JOIN dbo.Planes p ON p.Id = cm.IdPlan
            OUTER APPLY (
                SELECT TOP (1) x.Nombre, x.Precio, x.Moneda, x.TipoFacturacion
                FROM dbo.Planes x
                WHERE x.IdModulo = cm.IdModulo AND x.Activo = 1 AND x.VisibleCatalogo = 1 AND x.TipoFacturacion = N'MENSUAL'
                ORDER BY x.Precio
            ) pd
            JOIN dbo.Clientes c ON c.idcliente = cm.IdCliente
            LEFT JOIN dbo.users u ON u.idcliente = cm.IdCliente
            WHERE cm.Estado = N'Prueba'
              AND cm.PruebaVenceUtc IS NOT NULL
              AND cm.PruebaVenceUtc > GETUTCDATE()
              AND cm.PruebaVenceUtc <= DATEADD(day, @DiasAntes, GETUTCDATE())
              AND (cm.UltimoRecordatorioUtc IS NULL OR cm.UltimoRecordatorioUtc < DATEADD(hour, -24, GETUTCDATE()))
            ORDER BY cm.PruebaVenceUtc;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var rows = await cn.QueryAsync<PruebaModuloRecordatorioDto>(new CommandDefinition(sql, new { DiasAntes = diasAntes }, cancellationToken: ct)).ConfigureAwait(false);
        return rows.Where(r => !string.IsNullOrWhiteSpace(r.Email)).ToArray();
    }

    public async Task MarcarRecordatorioPruebaEnviadoAsync(string idCliente, int idModulo, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE dbo.ClienteModulos
            SET UltimoRecordatorioUtc = GETUTCDATE()
            WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await cn.ExecuteAsync(new CommandDefinition(sql, new { IdCliente = idCliente, IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Pasa a <c>Suspendido</c> toda prueba vencida que nadie convirtió en contrato pago. Se
    /// llama desde el job diario, antes de mandar los recordatorios del día — así una prueba que
    /// venció esta noche ya no aparece como "vigente" en ninguna pantalla al día siguiente.
    /// </summary>
    public async Task<int> ExpirarPruebasVencidasAsync(CancellationToken ct = default)
    {
        const string sql = """
            UPDATE dbo.ClienteModulos
            SET Estado = N'Suspendido'
            WHERE Estado = N'Prueba' AND PruebaVenceUtc IS NOT NULL AND PruebaVenceUtc <= GETUTCDATE();
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await cn.ExecuteAsync(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SolicitudModuloDto>> GetSolicitudesPendientesAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                cm.IdCliente,
                ISNULL(c.nombre, '') AS ClienteNombre,
                cm.IdModulo,
                m.Codigo,
                m.Nombre,
                m.Precio,
                cm.SolicitadoUtc,
                cm.SolicitadoPor,
                cm.IdPlan,
                p.Nombre AS PlanNombre
            FROM dbo.ClienteModulos cm
            JOIN dbo.Modulos m ON m.Id = cm.IdModulo
            JOIN dbo.Clientes c ON c.idcliente = cm.IdCliente
            LEFT JOIN dbo.Planes p ON p.Id = cm.IdPlan
            WHERE cm.Estado = N'Solicitado'
            ORDER BY cm.SolicitadoUtc;
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var rows = await cn.QueryAsync<SolicitudModuloDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false);
        return rows.ToArray();
    }

    public async Task SolicitarModuloAsync(SolicitarModuloRequest request, CancellationToken ct = default)
    {
        var idCliente = NormalizeKey(request.IdCliente);
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_CLIENTEMODULO_CLIENTE");
        if (!await ExistsClienteAsync(idCliente, ct).ConfigureAwait(false))
            throw new AppUserFacingException("El cliente central no existe.", "ADMIN_CLIENTEMODULO_CLIENTE_NO_EXISTE");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);

        var modulos = await QueryModulosAsync(cn, ct).ConfigureAwait(false);
        if (modulos.All(m => m.Id != request.IdModulo || !m.Activo))
            throw new AppUserFacingException("El módulo seleccionado no existe o está dado de baja.", "ADMIN_CLIENTEMODULO_MODULO_NO_EXISTE");

        // Si se eligió un plan (registro público con Planes reales, o el admin lo carga a mano),
        // validamos que sea del mismo módulo antes de guardarlo — se persiste igual aunque la fila
        // quede en Solicitado, para que AdminSolicitudesModulos.razor sepa qué plan contratar al
        // aprobar (ver ContratarPlanAsync).
        if (request.IdPlan is int idPlanSolicitado)
        {
            var planSolicitado = await GetPlanRowAsync(idPlanSolicitado, ct).ConfigureAwait(false);
            if (planSolicitado is null || planSolicitado.IdModulo != request.IdModulo)
                throw new AppUserFacingException("El plan elegido no pertenece a este módulo.", "ADMIN_SOLICITUD_PLAN_MODULO_MISMATCH");
        }

        var solicitadoPor = NormalizeText(request.SolicitadoPor);

        // El WHERE Estado <> 'Activo' en la rama UPDATE evita que "Solicitar" por error sobre un
        // módulo ya activo lo haga retroceder a Solicitado.
        const string upsertSql = """
            IF EXISTS (SELECT 1 FROM dbo.ClienteModulos WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo)
                UPDATE dbo.ClienteModulos
                SET Estado = N'Solicitado', SolicitadoUtc = GETUTCDATE(), SolicitadoPor = @SolicitadoPor,
                    DecididoUtc = NULL, DecididoPor = NULL, IdPlan = @IdPlan
                WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo AND Estado <> N'Activo';
            ELSE
                INSERT INTO dbo.ClienteModulos (IdCliente, IdModulo, Estado, SolicitadoUtc, SolicitadoPor, IdPlan)
                VALUES (@IdCliente, @IdModulo, N'Solicitado', GETUTCDATE(), @SolicitadoPor, @IdPlan);
            """;

        await cn.ExecuteAsync(new CommandDefinition(upsertSql, new
        {
            IdCliente = idCliente,
            IdModulo = request.IdModulo,
            SolicitadoPor = string.IsNullOrWhiteSpace(solicitadoPor) ? null : solicitadoPor,
            request.IdPlan
        }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task RechazarModuloAsync(RechazarModuloRequest request, CancellationToken ct = default)
    {
        var idCliente = NormalizeKey(request.IdCliente);
        if (string.IsNullOrWhiteSpace(idCliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_CLIENTEMODULO_CLIENTE");

        var decididoPor = NormalizeText(request.DecididoPor);

        const string sql = """
            UPDATE dbo.ClienteModulos
            SET Estado = N'Rechazado', DecididoUtc = GETUTCDATE(), DecididoPor = @DecididoPor
            WHERE IdCliente = @IdCliente AND IdModulo = @IdModulo AND Estado = N'Solicitado';
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            IdCliente = idCliente,
            IdModulo = request.IdModulo,
            DecididoPor = string.IsNullOrWhiteSpace(decididoPor) ? null : decididoPor
        }, cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<(string IdCliente, ClienteModuloDto Modulo)?> GetModuloClienteActualAsync(string codigoModulo, CancellationToken ct = default)
    {
        var cliente = await ResolveIdClienteDeBaseActivaAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(cliente)) return null;
        var modulo = (await GetClienteModulosAsync(cliente, ct).ConfigureAwait(false))
            .FirstOrDefault(m => string.Equals(m.Codigo?.Trim(), codigoModulo.Trim(), StringComparison.OrdinalIgnoreCase));
        return modulo is null ? null : (cliente.Trim(), modulo);
    }

    /// <summary>Días de prueba sin cargo del módulo: el mayor de sus planes activos (0 = no tiene prueba).</summary>
    public async Task<int> GetDiasPruebaModuloAsync(int idModulo, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT ISNULL(MAX(DiasPrueba), 0) FROM dbo.Planes WHERE IdModulo = @IdModulo AND Activo = 1;",
            new { IdModulo = idModulo }, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Prueba sin cargo de un módulo que activa el propio cliente (hoy Asistente IA): queda en <c>Prueba</c> por
    /// <paramref name="dias"/> días. Igual que <see cref="IniciarPruebaModulosAsync"/>, nunca retrocede un módulo ya <c>Activo</c>.
    /// </summary>
    public async Task IniciarPruebaModuloAsync(string idCliente, int idModulo, int dias, string activadoPor, CancellationToken ct = default)
    {
        var cliente = NormalizeKey(idCliente);
        if (string.IsNullOrWhiteSpace(cliente))
            throw new AppUserFacingException("El cliente es obligatorio.", "ADMIN_CLIENTEMODULO_CLIENTE");
        if (dias <= 0)
            throw new AppUserFacingException("El módulo no tiene días de prueba configurados.", "ADMIN_PRUEBA_SIN_DIAS");
        await ActivarConEstadoAsync(cliente, idModulo, ClienteModuloEstados.Prueba, activadoPor, DateTime.UtcNow.AddDays(dias), ct).ConfigureAwait(false);
    }

    public async Task<bool> EsClienteLegacyActualAsync(CancellationToken ct = default)
    {
        var cliente = await ResolveIdClienteDeBaseActivaAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(cliente)) return false;
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await IsClienteLegacyAsync(cn, cliente, ct).ConfigureAwait(false);
    }

    public async Task<bool> IsModuloActivoParaClienteActualAsync(string codigoModulo, CancellationToken ct = default)
    {
        if (CompraIaHabilitacion.RequiereActivacionExplicita(codigoModulo))
        {
            try
            {
                var cliente = await ResolveIdClienteDeBaseActivaAsync(ct);
                if (string.IsNullOrWhiteSpace(cliente)) return false;
                // El módulo pedido: antes alcanzaba con que estuviera activo cualquier módulo de activación explícita.
                return (await GetClienteModulosAsync(cliente, ct)).Any(m =>
                    string.Equals(m.Codigo?.Trim(), codigoModulo.Trim(), StringComparison.OrdinalIgnoreCase) && m.EstaActivo);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                await appEvents.LogErrorAsync("Central", "ComprobantesIaHabilitacion", ex,
                    "No se pudo verificar la habilitación explícita de comprobantes con IA.", ct: ct);
                return false;
            }
        }

        // Instalación clásica de un solo cliente (on-premise, sin ALFA_CENTRAL de por medio):
        // no hay noción de "módulo contratado", todo sigue disponible como siempre.
        if (!appMode.IsSaaSMode)
            return true;

        var idCliente = await ResolveIdClienteDeBaseActivaAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(idCliente))
            return true;

        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);

            if (await IsClienteLegacyAsync(cn, idCliente, ct).ConfigureAwait(false))
                return true;

            // Si el módulo todavía no está definido en el catálogo, nadie configuró esta
            // integración opcional todavía — no bloqueamos por eso (fail-open).
            const string existsSql = """
                SELECT COUNT(1) FROM dbo.Modulos
                WHERE UPPER(LTRIM(RTRIM(Codigo))) = UPPER(LTRIM(RTRIM(@Codigo))) AND Activo = 1;
                """;
            var moduloExiste = await cn.ExecuteScalarAsync<int>(new CommandDefinition(existsSql, new { Codigo = codigoModulo }, cancellationToken: ct)).ConfigureAwait(false) > 0;
            if (!moduloExiste)
                return true;

            const string activoSql = """
                SELECT CASE WHEN EXISTS (
                    SELECT 1
                    FROM dbo.ClienteModulos cm
                    INNER JOIN dbo.Modulos m ON m.Id = cm.IdModulo
                    WHERE UPPER(LTRIM(RTRIM(cm.IdCliente))) = UPPER(LTRIM(RTRIM(@IdCliente)))
                      AND UPPER(LTRIM(RTRIM(m.Codigo))) = UPPER(LTRIM(RTRIM(@Codigo)))
                      AND (cm.Estado = N'Activo' OR (cm.Estado = N'Prueba' AND (cm.PruebaVenceUtc IS NULL OR cm.PruebaVenceUtc > GETUTCDATE())))
                ) THEN 1 ELSE 0 END;
                """;
            return await cn.ExecuteScalarAsync<bool>(new CommandDefinition(activoSql, new { IdCliente = idCliente, Codigo = codigoModulo }, cancellationToken: ct)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(
                "Central",
                "ModuloActivoCheck",
                ex,
                "No se pudo verificar si un módulo opcional está activo; se muestra por defecto.",
                new { idCliente, codigoModulo },
                AppEventSeverity.Warning,
                ct).ConfigureAwait(false);
            return true;
        }
    }

    /// <summary>
    /// Para <c>MenuService</c>: qué nodos raíz del menú caen bajo el sistema de módulos para el
    /// cliente del usuario logueado. Devuelve <c>null</c> cuando NO corresponde filtrar el menú
    /// (modo legacy/on-premise o cliente legacy) — en ese caso el menú se arma completo, como
    /// siempre. Cuando devuelve un valor, cualquier nodo cuya clave (o la de algún ancestro) no
    /// figure en <see cref="ModuloMenuFiltroDto.MenuKeysActivos"/> se oculta — a diferencia de
    /// <see cref="IsModuloActivoParaClienteActualAsync"/>, acá una sección SIN módulo definido
    /// también se oculta (decisión de producto: el menú solo muestra lo que el cliente contrató).
    /// </summary>
    public async Task<ModuloMenuFiltroDto?> GetModuloMenuFiltroParaClienteActualAsync(CancellationToken ct = default)
    {
        if (!appMode.IsSaaSMode)
        {
            await appEvents.LogAuditAsync("Central", "ModuloMenuFiltroCheck", "Modulos", "-", "Sin filtrar: IsSaaSMode=false.", null, ct).ConfigureAwait(false);
            return null;
        }

        var idCliente = await ResolveIdClienteDeBaseActivaAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(idCliente))
        {
            await appEvents.LogAuditAsync("Central", "ModuloMenuFiltroCheck", "Modulos", "-", "Sin filtrar: IdCliente vacío en la sesión actual.", null, ct).ConfigureAwait(false);
            return null;
        }

        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);

            if (await IsClienteLegacyAsync(cn, idCliente, ct).ConfigureAwait(false))
            {
                await appEvents.LogAuditAsync("Central", "ModuloMenuFiltroCheck", "Modulos", idCliente, "Sin filtrar: cliente legacy.", null, ct).ConfigureAwait(false);
                return null;
            }

            var opcionesJoin = await ObtenerJoinOpcionesMenuAsync(cn, ct).ConfigureAwait(false);
            var sql = $"""
                SELECT m.MenuKeyRaiz, om.Clave AS ClaveIncluida, cm.Estado, cm.PruebaVenceUtc
                FROM dbo.Modulos m
                {opcionesJoin}
                LEFT JOIN dbo.ClienteModulos cm
                    ON cm.IdModulo = m.Id AND UPPER(LTRIM(RTRIM(cm.IdCliente))) = UPPER(LTRIM(RTRIM(@IdCliente)))
                WHERE m.Activo = 1 AND (NULLIF(LTRIM(RTRIM(m.MenuKeyRaiz)), '') IS NOT NULL OR om.Clave IS NOT NULL);
                """;

            var rows = (await cn.QueryAsync<(string? MenuKeyRaiz, string? ClaveIncluida, string? Estado, DateTime? PruebaVenceUtc)>(
                new CommandDefinition(sql, new { IdCliente = idCliente }, cancellationToken: ct)).ConfigureAwait(false)).ToList();

            var vigentes = rows.Where(r => string.Equals(r.Estado, ClienteModuloEstados.Activo, StringComparison.OrdinalIgnoreCase)
                || EstaEnPruebaVigente(r.Estado, r.PruebaVenceUtc)).ToArray();
            var definidos = NormalizarClavesMenu(rows.Select(r => r.MenuKeyRaiz));
            var activos = NormalizarClavesMenu(vigentes.Select(r => r.MenuKeyRaiz));
            var incluidas = NormalizarClavesMenu(vigentes.Select(r => r.ClaveIncluida));

            await appEvents.LogAuditAsync(
                "Central",
                "ModuloMenuFiltroCheck",
                "Modulos",
                idCliente,
                "Filtro calculado.",
                new { idCliente, definidos, activos, incluidas },
                ct).ConfigureAwait(false);

            return new ModuloMenuFiltroDto
            {
                MenuKeysDefinidos = definidos,
                MenuKeysActivos = activos,
                OpcionesIncluidasActivas = incluidas
            };
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(
                "Central",
                "ModuloMenuFiltroCheck",
                ex,
                "No se pudo calcular el filtro de menú por módulos; se muestra el menú completo.",
                new { idCliente },
                AppEventSeverity.Warning,
                ct).ConfigureAwait(false);
            return null;
        }
    }

    public async Task<IReadOnlyList<LandingEstadoDto>> GetLandingEstadosAsync(CancellationToken ct = default)
    {
        const string sql = "SELECT Slug, Activo, ModificadoUtc, ModificadoPor FROM dbo.LandingModulos;";

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        var filas = (await cn.QueryAsync<LandingEstadoDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false))
            .ToDictionary(f => f.Slug, StringComparer.OrdinalIgnoreCase);

        return LandingContenidoCatalogo.Todos
            .Select(m => filas.TryGetValue(m.Slug, out var fila)
                ? fila
                : new LandingEstadoDto { Slug = m.Slug, Activo = true })
            .ToArray();
    }

    public async Task SetLandingActivoAsync(string slug, bool activo, CancellationToken ct = default)
    {
        var slugNormalizado = NormalizeText(slug);
        if (string.IsNullOrWhiteSpace(slugNormalizado))
            throw new AppUserFacingException("El slug de la landing es obligatorio.", "ADMIN_LANDING_SLUG");
        if (!LandingContenidoCatalogo.Todos.Any(m => string.Equals(m.Slug, slugNormalizado, StringComparison.OrdinalIgnoreCase)))
            throw new AppUserFacingException("La landing no existe en el catálogo.", "ADMIN_LANDING_NO_EXISTE");

        var actor = appUserSession.CurrentUser?.UserName?.Trim();

        const string sql = """
            MERGE dbo.LandingModulos AS destino
            USING (SELECT @Slug AS Slug) AS origen
                ON destino.Slug = origen.Slug
            WHEN MATCHED THEN
                UPDATE SET Activo = @Activo, ModificadoUtc = GETUTCDATE(), ModificadoPor = @Actor
            WHEN NOT MATCHED THEN
                INSERT (Slug, Activo, ModificadoUtc, ModificadoPor)
                VALUES (@Slug, @Activo, GETUTCDATE(), @Actor);
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await cn.ExecuteAsync(new CommandDefinition(sql, new { Slug = slugNormalizado, Activo = activo, Actor = actor }, cancellationToken: ct)).ConfigureAwait(false);

        await appEvents.LogAuditAsync("Central", "SetLandingActivo", "LandingModulos", slugNormalizado, activo ? "Landing reactivada." : "Landing suspendida.", new { slugNormalizado, activo }, ct).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ModuloDto>> QueryModulosAsync(SqlConnection cn, CancellationToken ct)
    {
        var opcionesJoin = await ObtenerJoinOpcionesMenuAsync(cn, ct).ConfigureAwait(false);
        var modulosSql = $"""
            SELECT m.Id, m.Codigo, m.Nombre, m.Descripcion, m.MenuKeyRaiz, m.Precio, m.Activo, om.Clave AS ClaveIncluida
            FROM dbo.Modulos m
            {opcionesJoin}
            ORDER BY m.Nombre, m.Id, om.Clave;
            """;
        const string depsSql = """
            SELECT d.IdModulo, d.IdModuloDependeDe, m.Codigo, m.Nombre, d.EsObligatoria
            FROM dbo.ModulosDependencias d
            INNER JOIN dbo.Modulos m ON m.Id = d.IdModuloDependeDe;
            """;

        var modulos = (await cn.QueryAsync<ModuloRow>(new CommandDefinition(modulosSql, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        var deps = (await cn.QueryAsync<DependenciaRow>(new CommandDefinition(depsSql, cancellationToken: ct)).ConfigureAwait(false)).ToLookup(x => x.IdModulo);

        return modulos.GroupBy(m => m.Id).Select(grupo =>
        {
            var m = grupo.First();
            return new ModuloDto
            {
                Id = m.Id,
                Codigo = m.Codigo,
                Nombre = m.Nombre,
                Descripcion = m.Descripcion,
                ClavesMenu = NormalizarClavesMenu(grupo.Select(x => x.ClaveIncluida).Prepend(m.MenuKeyRaiz))
                    .OrderBy(clave => clave, StringComparer.OrdinalIgnoreCase).ToArray(),
                Precio = m.Precio,
                Activo = m.Activo,
                Dependencias = deps[m.Id].Select(x => new ModuloDependenciaDto
                {
                    IdModuloDependeDe = x.IdModuloDependeDe,
                    Codigo = x.Codigo,
                    Nombre = x.Nombre,
                    EsObligatoria = x.EsObligatoria
                }).ToList()
            };
        }).ToArray();
    }

    private const string ExisteOpcionesMenuSql =
        "SELECT CAST(CASE WHEN OBJECT_ID(N'dbo.ModulosOpcionesMenu', N'U') IS NULL THEN 0 ELSE 1 END AS bit);";

    private void VerificarAdministradorModulos()
    {
        if (appUserSession.CurrentUser?.SuperAdmin != true)
            throw new AppUserFacingException("Solo un superadministrador puede guardar módulos.", "ADMIN_MODULO_PERMISO");
    }

    private async Task PrepararOpcionesMenuAsync(SqlConnection cn, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<bool>(new CommandDefinition(ExisteOpcionesMenuSql, cancellationToken: ct)).ConfigureAwait(false))
            return;

        const string recurso = "AlfaCore.Central.ModulosOpcionesMenu.sql";
        using var stream = typeof(CentralAdminService).Assembly.GetManifestResourceStream(recurso)
            ?? throw new InvalidOperationException($"Falta el recurso {recurso}.");
        using var reader = new StreamReader(stream);
        var script = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

        try
        {
            await cn.ExecuteAsync(new CommandDefinition(script, commandTimeout: 60, cancellationToken: ct)).ConfigureAwait(false);
        }
        catch (SqlException ex) when (ex.Number is 229 or 262 or 2760)
        {
            const string mensaje = "La conexión central no tiene permiso para preparar el menú de módulos. Pedí al administrador de SQL que aplique la migración de opciones de menú.";
            var referencia = await appEvents.LogErrorAsync("Central", "PrepararOpcionesMenu", ex, mensaje, ct: ct).ConfigureAwait(false);
            throw new AppUserFacingException($"{mensaje} Referencia {referencia}.", "ADMIN_MODULO_MENU_ESQUEMA", ex);
        }
    }

    private static async Task<string> ObtenerJoinOpcionesMenuAsync(SqlConnection cn, CancellationToken ct)
    {
        // Las instalaciones que aún no aplicaron el script conservan la lectura del catálogo histórico.
        var existe = await cn.ExecuteScalarAsync<bool>(new CommandDefinition(ExisteOpcionesMenuSql, cancellationToken: ct)).ConfigureAwait(false);
        return existe
            ? "LEFT JOIN dbo.ModulosOpcionesMenu om ON om.IdModulo = m.Id"
            : "CROSS JOIN (SELECT CAST(NULL AS nvarchar(100)) AS Clave) om";
    }

    private static HashSet<string> NormalizarClavesMenu(IEnumerable<string?> claves)
        => claves.Select(NormalizeKey).Where(clave => clave.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string[] NormalizarOpcionesMenu(IEnumerable<string> claves)
    {
        var opciones = NormalizarClavesMenu(claves);
        if (opciones.Any(clave => clave.Length > 100))
            throw new AppUserFacingException("Hay una opción de menú con una clave inválida.", "ADMIN_MODULO_MENU_CLAVE");

        return opciones.Select(clave => clave.ToUpperInvariant()).ToArray();
    }

    private static async Task ReplaceOpcionesMenuAsync(SqlConnection cn, SqlTransaction tx, int idModulo, string[] claves, CancellationToken ct)
    {
        if (!await cn.ExecuteScalarAsync<bool>(new CommandDefinition(ExisteOpcionesMenuSql, transaction: tx, cancellationToken: ct)).ConfigureAwait(false))
        {
            if (claves.Length > 0)
                throw new AppUserFacingException("Actualizá la base central para poder guardar las opciones seleccionadas.", "ADMIN_MODULO_MENU_ESQUEMA");

            return;
        }

        await cn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dbo.ModulosOpcionesMenu WHERE IdModulo = @IdModulo;",
            new { IdModulo = idModulo }, tx, cancellationToken: ct)).ConfigureAwait(false);

        if (claves.Length > 0)
        {
            await cn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO dbo.ModulosOpcionesMenu (IdModulo, Clave) VALUES (@IdModulo, @Clave);",
                claves.Select(clave => new { IdModulo = idModulo, Clave = clave }), tx, cancellationToken: ct)).ConfigureAwait(false);
        }
    }

    private static IReadOnlyCollection<int> ResolveDependenciasTransitivas(IReadOnlyCollection<ModuloDto> catalogo, int idModulo)
    {
        var porId = catalogo.ToDictionary(m => m.Id);
        var resultado = new HashSet<int>();
        var pendientes = new Queue<int>();
        pendientes.Enqueue(idModulo);

        while (pendientes.Count > 0)
        {
            var actual = pendientes.Dequeue();
            if (!resultado.Add(actual) || !porId.TryGetValue(actual, out var moduloActual))
                continue;

            // Las opcionales (EsObligatoria = false) NO se activan solas: son solo un enganche
            // informativo que las pantallas usan para decidir si mostrar una función puntual.
            foreach (var dependencia in moduloActual.Dependencias.Where(d => d.EsObligatoria))
            {
                if (!resultado.Contains(dependencia.IdModuloDependeDe))
                    pendientes.Enqueue(dependencia.IdModuloDependeDe);
            }
        }

        return resultado;
    }

    private static async Task ReplaceDependenciasAsync(SqlConnection cn, SqlTransaction tx, int idModulo, IReadOnlyCollection<DependenciaSeleccionDto> dependencias, CancellationToken ct)
    {
        const string deleteSql = "DELETE FROM dbo.ModulosDependencias WHERE IdModulo = @IdModulo;";
        await cn.ExecuteAsync(new CommandDefinition(deleteSql, new { IdModulo = idModulo }, tx, cancellationToken: ct)).ConfigureAwait(false);

        var distinctDeps = dependencias
            .Where(d => d.IdModulo != idModulo)
            .GroupBy(d => d.IdModulo)
            .Select(g => g.First())
            .ToArray();
        if (distinctDeps.Length == 0)
            return;

        const string insertSql = """
            INSERT INTO dbo.ModulosDependencias (IdModulo, IdModuloDependeDe, EsObligatoria)
            VALUES (@IdModulo, @IdModuloDependeDe, @EsObligatoria);
            """;

        foreach (var dependencia in distinctDeps)
        {
            await cn.ExecuteAsync(new CommandDefinition(insertSql, new
            {
                IdModulo = idModulo,
                IdModuloDependeDe = dependencia.IdModulo,
                dependencia.EsObligatoria
            }, tx, cancellationToken: ct)).ConfigureAwait(false);
        }
    }

    private static async Task<bool> ExistsModuloCodigoAsync(SqlConnection cn, string codigo, int? excludeId, CancellationToken ct)
    {
        const string sql = """
            SELECT COUNT(1) FROM dbo.Modulos
            WHERE UPPER(LTRIM(RTRIM(Codigo))) = UPPER(LTRIM(RTRIM(@Codigo)))
              AND (@ExcludeId IS NULL OR Id <> @ExcludeId);
            """;
        var count = await cn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { Codigo = codigo, ExcludeId = excludeId }, cancellationToken: ct)).ConfigureAwait(false);
        return count > 0;
    }

    private static async Task<bool> IsClienteLegacyAsync(SqlConnection cn, string idCliente, CancellationToken ct)
    {
        const string sql = """
            SELECT ISNULL(EsClienteLegacy, 0)
            FROM dbo.Clientes
            WHERE UPPER(LTRIM(RTRIM(idcliente))) = UPPER(LTRIM(RTRIM(@IdCliente)));
            """;
        var result = await cn.ExecuteScalarAsync<bool?>(new CommandDefinition(sql, new { IdCliente = idCliente }, cancellationToken: ct)).ConfigureAwait(false);
        return result ?? false;
    }

    private sealed class ModuloRow
    {
        public int Id { get; set; }
        public string Codigo { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public string? Descripcion { get; set; }
        public string? MenuKeyRaiz { get; set; }
        public string? ClaveIncluida { get; set; }
        public decimal Precio { get; set; }
        public bool Activo { get; set; }
    }

    private sealed class DependenciaRow
    {
        public int IdModulo { get; set; }
        public int IdModuloDependeDe { get; set; }
        public string Codigo { get; set; } = string.Empty;
        public string Nombre { get; set; } = string.Empty;
        public bool EsObligatoria { get; set; }
    }

    private sealed class ClienteLegacyRow
    {
        public string IdCliente { get; set; } = string.Empty;
        public string RazonSocial { get; set; } = string.Empty;
        public string IdWeb { get; set; } = string.Empty;
        public bool EsClienteLegacy { get; set; }
    }

    private sealed class ClienteModuloPorModuloRow
    {
        public string IdCliente { get; set; } = string.Empty;
        public string Estado { get; set; } = string.Empty;
        public DateTime? ActivadoUtc { get; set; }
        public DateTime? PruebaVenceUtc { get; set; }
    }

    private sealed class ClienteModuloRow
    {
        public int IdModulo { get; set; }
        public string Estado { get; set; } = string.Empty;
        public DateTime ActivadoUtc { get; set; }
        public string? ActivadoPor { get; set; }
        public DateTime? SolicitadoUtc { get; set; }
        public string? SolicitadoPor { get; set; }
        public DateTime? PruebaVenceUtc { get; set; }
        public int? IdPlan { get; set; }
        public string? PlanNombre { get; set; }
        public string? PlanTipoFacturacion { get; set; }
        public decimal? PrecioContratado { get; set; }
        public string? MonedaContratada { get; set; }
        public DateTime? FechaProximoCobro { get; set; }
        public bool RenovacionAutomatica { get; set; } = true;
    }

    /// <summary>Fila de dbo.Planes usada por ContratarPlanAsync/CambiarPlanAsync.</summary>
    private sealed class PlanContratoRow
    {
        public int Id { get; set; }
        public int IdModulo { get; set; }
        public string Codigo { get; set; } = string.Empty;
        public string TipoFacturacion { get; set; } = string.Empty;
        public decimal Precio { get; set; }
        public string Moneda { get; set; } = string.Empty;
        public int DiasPrueba { get; set; }
        public int DiasGracia { get; set; }
        public int? CantidadIncluida { get; set; }
        public bool RenovacionAutomaticaDefault { get; set; }
        public bool Activo { get; set; }
    }

    /// <summary>
    /// Un módulo cuenta como activo si está en <c>Activo</c>, o en <c>Prueba</c> con una fecha
    /// de vencimiento todavía no cumplida (o sin fecha cargada, defensivo). Único lugar con esta
    /// regla — todos los chequeos de "¿está prendido?" deben pasar por acá.
    /// </summary>
    private static bool EstaEnPruebaVigente(string? estado, DateTime? pruebaVenceUtc)
        => string.Equals(estado, ClienteModuloEstados.Prueba, StringComparison.OrdinalIgnoreCase)
           && (pruebaVenceUtc is null || pruebaVenceUtc.Value > DateTime.UtcNow);

    private async Task<AdminClienteDto?> QueryClienteAsync(string filterSql, object parameters, CancellationToken ct)
    {
        var sql = $"""
            SELECT TOP (1)
                idcliente AS IdCliente,
                ISNULL(nombre, '') AS RazonSocial,
                ISNULL(idweb, '') AS IdWeb,
                ISNULL(superadmin, 0) AS SuperAdmin,
                {ClienteLicenciaColumnsSql}
            FROM dbo.Clientes
            {filterSql};
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await cn.QuerySingleOrDefaultAsync<AdminClienteDto>(new CommandDefinition(sql, parameters, cancellationToken: ct)).ConfigureAwait(false);
    }

    private async Task<AdminBaseDto?> QueryBaseAsync(string filterSql, object parameters, CancellationToken ct)
    {
        var sql = $"""
            SELECT TOP (1)
                id AS IdBase,
                idcliente AS IdCliente,
                ISNULL(nombre, '') AS Nombre,
                ISNULL(dbserver, '') AS DbServer,
                ISNULL(dbname, '') AS DbName,
                ISNULL(dbuser, '') AS DbUser,
                ISNULL(dbpassword, '') AS DbPassword
            FROM dbo.bases
            {filterSql};
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await cn.QuerySingleOrDefaultAsync<AdminBaseDto>(new CommandDefinition(sql, parameters, cancellationToken: ct)).ConfigureAwait(false);
    }

    private async Task<AdminUserDto?> QueryUserAsync(string filterSql, object parameters, CancellationToken ct)
    {
        var sql = $"""
            SELECT TOP (1)
                u.[user] AS UserName,
                u.idcliente AS IdCliente,
                ISNULL(c.nombre, '') AS RazonSocial,
                ISNULL(u.password, '') AS Password
            FROM dbo.users u
            LEFT JOIN dbo.Clientes c ON c.idcliente = u.idcliente
            {filterSql};
            """;

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await cn.QuerySingleOrDefaultAsync<AdminUserDto>(new CommandDefinition(sql, parameters, cancellationToken: ct)).ConfigureAwait(false);
    }

    private async Task<bool> ExistsClienteAsync(string idCliente, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return await ExistsClienteAsync(cn, idCliente, ct).ConfigureAwait(false);
    }

    private static async Task<bool> ExistsClienteAsync(SqlConnection cn, string idCliente, CancellationToken ct)
    {
        const string sql = "SELECT COUNT(1) FROM dbo.Clientes WHERE UPPER(LTRIM(RTRIM(idcliente))) = UPPER(LTRIM(RTRIM(@IdCliente)));";
        var count = await cn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { IdCliente = idCliente }, cancellationToken: ct)).ConfigureAwait(false);
        return count > 0;
    }

    private static async Task<bool> ExistsClienteByWebAsync(SqlConnection cn, string idWeb, CancellationToken ct, string? excludeIdCliente = null)
    {
        const string sql = """
            SELECT COUNT(1)
            FROM dbo.Clientes
            WHERE UPPER(LTRIM(RTRIM(ISNULL(idweb, '')))) = UPPER(LTRIM(RTRIM(@IdWeb)))
              AND (@ExcludeIdCliente IS NULL OR UPPER(LTRIM(RTRIM(idcliente))) <> UPPER(LTRIM(RTRIM(@ExcludeIdCliente))));
            """;

        var count = await cn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new
        {
            IdWeb = idWeb,
            ExcludeIdCliente = excludeIdCliente
        }, cancellationToken: ct)).ConfigureAwait(false);
        return count > 0;
    }

    private static async Task<bool> ExistsUserAsync(SqlConnection cn, string userName, CancellationToken ct)
    {
        const string sql = "SELECT COUNT(1) FROM dbo.users WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(LTRIM(RTRIM(@UserName)));";
        var count = await cn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new { UserName = userName }, cancellationToken: ct)).ConfigureAwait(false);
        return count > 0;
    }

    /// <summary>
    /// Cliente dueño de un [user] ya existente, para poder avisarle al admin a qué cliente está
    /// asignado en vez de solo decir "ya existe" — así sabe si tiene que editarlo para pasarlo al
    /// cliente nuevo en lugar de asumir que es un typo. RazonSocial vacía si el idcliente quedó
    /// huérfano (sin fila en dbo.Clientes, ver incidente 2026-08-22 con altas nunca confirmadas).
    /// </summary>
    private static async Task<UserOwnerClienteRow?> GetUserOwnerClienteAsync(SqlConnection cn, string userName, CancellationToken ct)
    {
        const string sql = """
            SELECT u.idcliente AS IdCliente, ISNULL(c.nombre, '') AS RazonSocial
            FROM dbo.users u
            LEFT JOIN dbo.Clientes c ON c.idcliente = u.idcliente
            WHERE UPPER(LTRIM(RTRIM(u.[user]))) = UPPER(LTRIM(RTRIM(@UserName)));
            """;
        return await cn.QuerySingleOrDefaultAsync<UserOwnerClienteRow>(new CommandDefinition(sql, new { UserName = userName }, cancellationToken: ct)).ConfigureAwait(false);
    }

    private sealed class UserOwnerClienteRow
    {
        public string IdCliente { get; set; } = string.Empty;
        public string RazonSocial { get; set; } = string.Empty;
    }

    private static async Task<string> GetUserPasswordAsync(SqlConnection cn, string userName, CancellationToken ct)
    {
        const string sql = "SELECT TOP (1) ISNULL(password, '') FROM dbo.users WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(LTRIM(RTRIM(@UserName)));";
        return await cn.ExecuteScalarAsync<string>(new CommandDefinition(sql, new { UserName = userName }, cancellationToken: ct)).ConfigureAwait(false) ?? string.Empty;
    }

    private static async Task<string> GetBasePasswordAsync(SqlConnection cn, int idBase, CancellationToken ct)
    {
        const string sql = "SELECT TOP (1) ISNULL(dbpassword, '') FROM dbo.bases WHERE id = @IdBase;";
        return await cn.ExecuteScalarAsync<string>(new CommandDefinition(sql, new { IdBase = idBase }, cancellationToken: ct)).ConfigureAwait(false) ?? string.Empty;
    }

    private static async Task UpsertInitialUserAsync(SqlConnection cn, SqlTransaction tx, string userName, string idCliente, string password, CancellationToken ct)
    {
        const string sql = """
            IF EXISTS (SELECT 1 FROM dbo.users WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(LTRIM(RTRIM(@UserName))))
            BEGIN
                UPDATE dbo.users
                SET password = @Password,
                    idcliente = @IdCliente
                WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(LTRIM(RTRIM(@UserName)));
            END
            ELSE
            BEGIN
                INSERT INTO dbo.users ([user], password, idcliente)
                VALUES (@UserName, @Password, @IdCliente);
            END
            """;

        await cn.ExecuteAsync(new CommandDefinition(sql, new
        {
            UserName = userName,
            Password = password,
            IdCliente = idCliente
        }, tx, cancellationToken: ct)).ConfigureAwait(false);
    }

    /// <summary>Licencia del legacy y datos FTP (2026-10-26-001__alfa_central_licencias_ftp_tpv.sql).
    /// La clave FTP no se devuelve a la pantalla: solo si está cargada.</summary>
    private const string ClienteLicenciaColumnsSql = """
        ISNULL(LTRIM(RTRIM(LicenciaPrincipal)), '') AS LicenciaPrincipal,
                ISNULL(LTRIM(RTRIM(FTP_Server)), '') AS FtpServer,
                ISNULL(LTRIM(RTRIM(FTP_Usuario)), '') AS FtpUsuario,
                CAST(CASE WHEN LTRIM(RTRIM(ISNULL(FTP_Clave, ''))) <> '' THEN 1 ELSE 0 END AS bit) AS TieneFtpClave,
                FechaActivacion
        """;

    /// <summary>LicenciaPrincipal es nchar(20) con índice único (UX_clientes_LicenciaPrincipal).</summary>
    private static async Task EnsureLicenciaDisponibleAsync(SqlConnection cn, SqlTransaction? tx, string licencia, string idCliente, CancellationToken ct)
    {
        if (licencia.Length > 20)
            throw new AppUserFacingException("La licencia no puede tener más de 20 caracteres.", "ADMIN_CLIENTE_LICENCIA_LARGO");

        const string sql = """
            SELECT TOP (1) LTRIM(RTRIM(idcliente))
            FROM dbo.Clientes
            WHERE UPPER(LTRIM(RTRIM(LicenciaPrincipal))) = UPPER(@Licencia)
              AND UPPER(LTRIM(RTRIM(idcliente))) <> UPPER(@IdCliente);
            """;
        var otro = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(sql, new { Licencia = licencia, IdCliente = idCliente }, tx, cancellationToken: ct)).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(otro))
            throw new AppUserFacingException($"La licencia {licencia} ya la usa el cliente {otro}.", "ADMIN_CLIENTE_LICENCIA_DUPLICADA");
    }

    private static string NormalizeLicencia(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string NormalizeKey(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private static string NormalizeText(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private static string NormalizeHostWeb(string? value)
    {
        var text = NormalizeText(value);
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var builder = new System.Text.StringBuilder(text.Length);
        var previousDash = false;
        foreach (var ch in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;

            var lower = char.ToLowerInvariant(ch);
            if (char.IsLetterOrDigit(lower))
            {
                builder.Append(lower);
                previousDash = false;
            }
            else if (!previousDash)
            {
                builder.Append('-');
                previousDash = true;
            }
        }

        return builder.ToString().Trim('-');
    }

    private sealed class ClientInitialPasswordRow
    {
        public string? PasswordInicial { get; set; }
    }
}
