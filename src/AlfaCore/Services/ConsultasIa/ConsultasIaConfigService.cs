using System.Globalization;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.ConsultasIa;

public interface IConsultasIaConfigService
{
    /// <summary>Permisos del usuario actual en la base activa.</summary>
    Task<ConsultasIaPermisos> GetPermisosAsync(CancellationToken ct = default);

    /// <summary>Administrador central, administrador del sistema o permiso explícito "Configurar Asistente IA".</summary>
    Task<bool> PuedeConfigurarAsync(CancellationToken ct = default);

    /// <summary>Modelo de OpenAI para la base activa: el de la base, si no el del cliente, si no el estándar.</summary>
    Task<string> GetModeloAsync(CancellationToken ct = default);

    /// <summary>Cómo se mandan emails en la base activa (<see cref="ConsultasIaEmailModo"/>).</summary>
    Task<string> GetEmailModoAsync(CancellationToken ct = default);

    /// <summary>Créditos del mes del cliente y del usuario actual.</summary>
    Task<ConsultasIaCreditosDto?> GetCreditosAsync(ConsultasIaPermisos permisos, CancellationToken ct = default);

    Task<ConsultasIaConfigDto> GetConfigAsync(CancellationToken ct = default);
    /// <summary>¿El usuario de la sesión tiene la marca de administrador en TA_USUARIOS?</summary>
    Task<bool> EsAdministradorAsync(CancellationToken ct = default);
    Task GuardarConfigAsync(ConsultasIaConfigDto config, CancellationToken ct = default);
}

/// <summary>
/// Configuración del Asistente IA. Los permisos por usuario están en la base del cliente (CONSULTAS_IA_USUARIO); el
/// modelo, en ALFA_CENTRAL (CONSULTAS_IA_MODELO: por cliente, IdBase = 0, y opcionalmente por base), porque lo decide ALFA NET.
/// </summary>
public sealed class ConsultasIaConfigService(
    IConfiguration configuration,
    ISessionService session,
    IAppUserSessionService usuario,
    IIaConsumoService iaConsumo,
    ConsultasIaConexionResolver conexionDatos,
    IAppEventService events) : IConsultasIaConfigService
{
    private const string Modulo = "ConsultasIA";
    private static int _esquemaCentralListo;

    /// <summary>Modelos que se pueden elegir: los mismos del asistente de Conversaciones (tienen precio en IA_PRECIO_MODELO).</summary>
    public static IReadOnlyList<ConsultasIaModeloOpcion> Modelos { get; } = ConversacionAutomatizacionesConfigDto.AsistenteModelosDisponibles
        .Select(m => new ConsultasIaModeloOpcion(m.Codigo, m.Nombre)).ToList();

    public static string ModeloPorDefecto => ConversacionAutomatizacionesConfigDto.AsistenteModeloPorDefecto;

    private string ConexionBase => session.GetConnectionString() is { Length: > 0 } cs ? cs
        : throw new InvalidOperationException("No hay una base activa en la sesión.");

    private string? Central => configuration.GetConnectionString("AlfaCentral") is { Length: > 0 } cs ? cs : null;

    private string UsuarioActual => (usuario.CurrentUser?.UserName ?? string.Empty).Trim();

    // ---- permisos ----------------------------------------------------------------------------------------------------

    public async Task<ConsultasIaPermisos> GetPermisosAsync(CancellationToken ct = default)
    {
        var u = usuario.CurrentUser;
        if (u is null || UsuarioActual.Length == 0) return ConsultasIaPermisos.Ninguno;
        if (u.SuperAdmin) return ConsultasIaPermisos.Todos;

        await using var cn = new SqlConnection(ConexionBase);
        await cn.OpenAsync(ct);
        await RequerirTablasAsync(cn, ct);
        var fila = await cn.QuerySingleOrDefaultAsync<FilaPermiso>(new CommandDefinition($"""
            SELECT PuedeUsar, VeCreditos, VeCostos, TopeCreditosMes, {(await TieneEmailAsync(cn, ct) ? "EnviaEmails" : "CAST(0 AS bit)")} AS EnviaEmails,
                   {(await TieneTareasAsync(cn, ct) ? "HaceTareas" : "CAST(0 AS bit)")} AS HaceTareas
            FROM dbo.CONSULTAS_IA_USUARIO
            WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Usuario);
            """, new { Usuario = UsuarioActual }, cancellationToken: ct));
        if (fila is not null) return new ConsultasIaPermisos(fila.PuedeUsar, fila.VeCreditos, fila.VeCostos, fila.TopeCreditosMes, fila.EnviaEmails, fila.HaceTareas);
        // Sin configurar: solo el administrador del sistema (con todo); el resto, hasta que lo habiliten.
        return await EsAdministradorAsync(cn, ct) ? ConsultasIaPermisos.Todos : ConsultasIaPermisos.Ninguno;
    }

    public async Task<bool> PuedeConfigurarAsync(CancellationToken ct = default)
    {
        var u = usuario.CurrentUser;
        if (u is null) return false;
        if (u.SuperAdmin) return true;
        await using var cn = new SqlConnection(ConexionBase);
        await cn.OpenAsync(ct);
        if (await EsAdministradorAsync(cn, ct)) return true;
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS', N'U') IS NULL SELECT 0;
            ELSE SELECT COUNT(*) FROM dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS
                 WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(Sistema))) = UPPER(@Sistema)
                   AND UPPER(LTRIM(RTRIM(Clave))) = @Clave;
            """, new { Usuario = UsuarioActual, Sistema = (u.SystemCode ?? string.Empty).Trim(), Clave = ConsultasIaClaves.Configurar }, cancellationToken: ct)) > 0;
    }

    public async Task<bool> EsAdministradorAsync(CancellationToken ct = default)
    {
        if (usuario.CurrentUser is null || UsuarioActual.Length == 0) return false;
        await using var cn = new SqlConnection(ConexionBase);
        await cn.OpenAsync(ct);
        return await EsAdministradorAsync(cn, ct);
    }

    private async Task<bool> EsAdministradorAsync(SqlConnection cn, CancellationToken ct) =>
        await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.TA_USUARIOS', N'U') IS NULL OR COL_LENGTH(N'dbo.TA_USUARIOS', N'Administrador') IS NULL SELECT 0;
            ELSE SELECT COUNT(*) FROM dbo.TA_USUARIOS
                 WHERE UPPER(LTRIM(RTRIM(ISNULL(NOMBRE, N'')))) = UPPER(@Usuario) AND UPPER(LTRIM(RTRIM(ISNULL(SISTEMA, N'')))) = UPPER(@Sistema)
                   AND ISNULL(Administrador, 0) <> 0;
            """, new { Usuario = UsuarioActual, Sistema = (usuario.CurrentUser?.SystemCode ?? string.Empty).Trim() }, cancellationToken: ct)) > 0;

    // ---- modelo ------------------------------------------------------------------------------------------------------

    public async Task<string> GetModeloAsync(CancellationToken ct = default)
    {
        var idBase = session.GetActiveSession()?.BaseId ?? 0;
        if (Central is null || idBase <= 0) return ModeloPorDefecto;
        try
        {
            await using var cn = new SqlConnection(Central);
            await cn.OpenAsync(ct);
            await AsegurarEsquemaCentralAsync(cn, ct);
            var (cliente, baseModelo) = await LeerModelosAsync(cn, idBase, ct);
            return Efectivo(cliente, baseModelo);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // Sin central se sigue con el estándar: el modelo no debe frenar una consulta.
            return ModeloPorDefecto;
        }
    }

    internal static string Efectivo(string? modeloCliente, string? modeloBase) =>
        !string.IsNullOrWhiteSpace(modeloBase) ? modeloBase.Trim()
        : !string.IsNullOrWhiteSpace(modeloCliente) ? modeloCliente.Trim()
        : ModeloPorDefecto;

    private static async Task<(string? Cliente, string? Base)> LeerModelosAsync(SqlConnection cn, int idBase, CancellationToken ct)
    {
        var filas = (await cn.QueryAsync<(int IdBase, string Modelo)>(new CommandDefinition("""
            SELECT m.IdBase, m.Modelo
            FROM dbo.CONSULTAS_IA_MODELO m
            JOIN dbo.bases b ON LTRIM(RTRIM(b.idcliente)) = m.IdCliente
            WHERE b.id = @idBase AND (m.IdBase = 0 OR m.IdBase = @idBase);
            """, new { idBase }, cancellationToken: ct))).ToList();
        return (filas.FirstOrDefault(f => f.IdBase == 0).Modelo, filas.FirstOrDefault(f => f.IdBase == idBase).Modelo);
    }

    /// <summary>Tabla central del modelo por cliente / base. Se crea sola la primera vez (mismo criterio que CentralIaSchema).</summary>
    internal const string EsquemaCentral = """
        IF OBJECT_ID(N'dbo.CONSULTAS_IA_MODELO', N'U') IS NULL
            CREATE TABLE dbo.CONSULTAS_IA_MODELO
            (
                IdCliente nvarchar(40) NOT NULL,
                IdBase int NOT NULL CONSTRAINT DF_CONSULTAS_IA_MODELO_IdBase DEFAULT (0),
                Modelo nvarchar(80) NOT NULL,
                FechaModificacion datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_MODELO_Fecha DEFAULT (GETDATE()),
                UsuarioModificacion nvarchar(100) NULL,
                CONSTRAINT PK_CONSULTAS_IA_MODELO PRIMARY KEY CLUSTERED (IdCliente, IdBase)
            );
        """;

    private static async Task AsegurarEsquemaCentralAsync(SqlConnection cn, CancellationToken ct)
    {
        if (Volatile.Read(ref _esquemaCentralListo) == 1) return;
        await cn.ExecuteAsync(new CommandDefinition(EsquemaCentral, cancellationToken: ct));
        Volatile.Write(ref _esquemaCentralListo, 1);
    }

    // ---- emails ------------------------------------------------------------------------------------------------------

    public async Task<string> GetEmailModoAsync(CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(ConexionBase);
        await cn.OpenAsync(ct);
        return await LeerEmailModoAsync(cn, ct);
    }

    private static async Task<string> LeerEmailModoAsync(SqlConnection cn, CancellationToken ct) =>
        ConsultasIaEmailModo.Normalizar(await CorreoSalienteService.LeerConfigAsync(cn, ConsultasIaEmailModo.Clave, ct));

    /// <summary>¿La base ya tiene la actualización 2026-12-04-071 (permiso de emails y email preparado por la IA)?</summary>
    internal static async Task<bool> TieneEmailAsync(SqlConnection cn, CancellationToken ct) =>
        await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT CASE WHEN COL_LENGTH(N'dbo.CONSULTAS_IA_USUARIO', N'EnviaEmails') IS NOT NULL
                         AND COL_LENGTH(N'dbo.CONSULTAS_IA_MENSAJE', N'EmailJson') IS NOT NULL THEN 1 ELSE 0 END;
            """, cancellationToken: ct)) == 1;

    /// <summary>¿La base ya tiene la actualización 2026-12-09-001 (permiso "Hace tareas" del Asistente IA)?</summary>
    internal static async Task<bool> TieneTareasAsync(SqlConnection cn, CancellationToken ct) =>
        await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.CONSULTAS_IA_USUARIO', N'HaceTareas') IS NOT NULL THEN 1 ELSE 0 END;",
            cancellationToken: ct)) == 1;

    internal const string FaltaActualizacionTareas = "Falta aplicar en esta base la actualización 2026-12-09-001__asistente_ia_tareas.sql " +
                                                     "(Utilidades > Actualizaciones) para que el Asistente IA haga tareas.";

    internal const string FaltaActualizacionEmail = "Falta aplicar en esta base la actualización 2026-12-04-071__consultas_ia_email.sql " +
                                                    "(Utilidades > Actualizaciones) para mandar emails desde el Asistente IA.";

    // ---- créditos ----------------------------------------------------------------------------------------------------

    public async Task<ConsultasIaCreditosDto?> GetCreditosAsync(ConsultasIaPermisos permisos, CancellationToken ct = default)
    {
        var tope = iaConsumo.Disponible ? await iaConsumo.GetTopeEstadoBaseActivaAsync(ct) : null;
        var usadoUsuario = await UsadoUsuarioMesAsync(UsuarioActual, ct);
        return new ConsultasIaCreditosDto
        {
            UsadosCliente = tope?.CreditosUsados ?? 0,
            TopeCliente = tope is { TopeCreditos: > 0 } ? tope.TopeCreditos : null,
            UsadosUsuario = usadoUsuario,
            TopeUsuario = permisos.TopeCreditosMes
        };
    }

    /// <summary>Créditos que gastó el usuario en el Asistente IA en el mes (de los mensajes guardados en la base).</summary>
    internal async Task<decimal> UsadoUsuarioMesAsync(string nombre, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConexionBase);
        await cn.OpenAsync(ct);
        var hoy = DateTime.Today;
        return await cn.ExecuteScalarAsync<decimal>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.CONSULTAS_IA_MENSAJE', N'U') IS NULL SELECT CAST(0 AS decimal(12,2));
            ELSE SELECT ISNULL(SUM(Creditos), 0) FROM dbo.CONSULTAS_IA_MENSAJE
                 WHERE UPPER(Usuario) = UPPER(@Usuario) AND FechaHora >= @Desde AND FechaHora < @Hasta;
            """, new { Usuario = nombre, Desde = new DateTime(hoy.Year, hoy.Month, 1), Hasta = new DateTime(hoy.Year, hoy.Month, 1).AddMonths(1) },
            cancellationToken: ct));
    }

    // ---- pantalla de configuración ---------------------------------------------------------------------------------

    public async Task<ConsultasIaConfigDto> GetConfigAsync(CancellationToken ct = default)
    {
        if (!await PuedeConfigurarAsync(ct))
            throw new InvalidOperationException("No tenés permiso para configurar el Asistente IA.");

        var dto = new ConsultasIaConfigDto
        {
            PuedeCambiarModelo = usuario.CurrentUser?.SuperAdmin == true,
            Modelos = Modelos
        };

        var idBase = session.GetActiveSession()?.BaseId ?? 0;
        if (Central is not null && idBase > 0)
        {
            await using var cn = new SqlConnection(Central);
            await cn.OpenAsync(ct);
            await AsegurarEsquemaCentralAsync(cn, ct);
            var (cliente, baseModelo) = await LeerModelosAsync(cn, idBase, ct);
            dto.ModeloCliente = cliente?.Trim() ?? string.Empty;
            dto.ModeloBase = baseModelo?.Trim() ?? string.Empty;
        }

        if (iaConsumo.Disponible)
        {
            var hoy = DateTime.Today;
            var resumen = await iaConsumo.GetResumenBaseActivaAsync(hoy.Year, hoy.Month, ct);
            if (resumen?.Plan is { } plan)
            {
                dto.Plan = plan.PlanNombre;
                dto.CreditosIncluidos = plan.CreditosIncluidos;
            }
            var tope = await iaConsumo.GetTopeEstadoBaseActivaAsync(ct);
            dto.CreditosUsadosCliente = tope?.CreditosUsados ?? resumen?.CreditosCliente ?? 0;
            dto.TopeCliente = tope is { TopeCreditos: > 0 } ? tope.TopeCreditos : null;
        }

        await using (var cn = new SqlConnection(ConexionBase))
        {
            await cn.OpenAsync(ct);
            await RequerirTablasAsync(cn, ct);
            dto.EmailModo = await LeerEmailModoAsync(cn, ct);
            var conEmail = await TieneEmailAsync(cn, ct);
            var conTareas = await TieneTareasAsync(cn, ct);
            var hoy = DateTime.Today;
            var desde = new DateTime(hoy.Year, hoy.Month, 1);
            dto.Usuarios = (await cn.QueryAsync<ConsultasIaUsuarioConfigDto>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(t.NOMBRE)) AS Usuario,
                       CAST(ISNULL(t.Administrador, 0) AS bit) AS Administrador,
                       CAST(COALESCE(c.PuedeUsar, CASE WHEN ISNULL(t.Administrador, 0) <> 0 THEN 1 ELSE 0 END) AS bit) AS PuedeUsar,
                       CAST(COALESCE(c.VeCreditos, CASE WHEN ISNULL(t.Administrador, 0) <> 0 THEN 1 ELSE 0 END) AS bit) AS VeCreditos,
                       CAST(COALESCE(c.VeCostos, CASE WHEN ISNULL(t.Administrador, 0) <> 0 THEN 1 ELSE 0 END) AS bit) AS VeCostos,
                       CAST({(conEmail ? "COALESCE(c.EnviaEmails, CASE WHEN ISNULL(t.Administrador, 0) <> 0 THEN 1 ELSE 0 END)" : "0")} AS bit) AS EnviaEmails,
                       CAST({(conTareas ? "COALESCE(c.HaceTareas, CASE WHEN ISNULL(t.Administrador, 0) <> 0 THEN 1 ELSE 0 END)" : "0")} AS bit) AS HaceTareas,
                       c.TopeCreditosMes,
                       ISNULL((SELECT SUM(m.Creditos) FROM dbo.CONSULTAS_IA_MENSAJE m
                               WHERE UPPER(m.Usuario) = UPPER(LTRIM(RTRIM(t.NOMBRE))) AND m.FechaHora >= @Desde AND m.FechaHora < @Hasta), 0) AS UsadoMes
                FROM dbo.TA_USUARIOS t
                LEFT JOIN dbo.CONSULTAS_IA_USUARIO c ON UPPER(LTRIM(RTRIM(c.Usuario))) = UPPER(LTRIM(RTRIM(t.NOMBRE)))
                WHERE UPPER(LTRIM(RTRIM(t.SISTEMA))) = UPPER(@Sistema) AND ISNULL(t.EsGrupo, 0) = 0
                  {(await TieneColumnaAsync(cn, "TA_USUARIOS", "Activo", ct) ? "AND ISNULL(t.Activo, 1) = 1" : "")}
                ORDER BY t.NOMBRE;
                """, new { Sistema = (usuario.CurrentUser?.SystemCode ?? string.Empty).Trim(), Desde = desde, Hasta = desde.AddMonths(1) },
                cancellationToken: ct))).ToList();
        }

        var (_, error) = await conexionDatos.ResolverAsync(ct);
        dto.BaseHabilitada = error is null;
        dto.MotivoBase = error;
        return dto;
    }

    public async Task GuardarConfigAsync(ConsultasIaConfigDto config, CancellationToken ct = default)
    {
        if (!await PuedeConfigurarAsync(ct))
            throw new InvalidOperationException("No tenés permiso para configurar el Asistente IA.");
        foreach (var u in config.Usuarios)
            if (u.TopeCreditosMes is < 0)
                throw new InvalidOperationException($"El tope de {u.Usuario} no puede ser negativo.");
        var modoEmail = ConsultasIaEmailModo.Normalizar(config.EmailModo);

        var quien = UsuarioActual;
        await using (var cn = new SqlConnection(ConexionBase))
        {
            await cn.OpenAsync(ct);
            await RequerirTablasAsync(cn, ct);
            var conEmail = await TieneEmailAsync(cn, ct);
            if (!conEmail && config.Usuarios.Any(u => u.EnviaEmails))
                throw new InvalidOperationException(FaltaActualizacionEmail);
            var conTareas = await TieneTareasAsync(cn, ct);
            if (!conTareas && config.Usuarios.Any(u => u.HaceTareas))
                throw new InvalidOperationException(FaltaActualizacionTareas);
            await using var tx = await cn.BeginTransactionAsync(ct);
            foreach (var u in config.Usuarios.Where(u => !string.IsNullOrWhiteSpace(u.Usuario)))
                await cn.ExecuteAsync(new CommandDefinition($"""
                    UPDATE dbo.CONSULTAS_IA_USUARIO
                       SET PuedeUsar = @PuedeUsar, VeCreditos = @VeCreditos, VeCostos = @VeCostos, TopeCreditosMes = @TopeCreditosMes,
                           {(conEmail ? "EnviaEmails = @EnviaEmails," : "")} {(conTareas ? "HaceTareas = @HaceTareas," : "")} FechaModificacion = GETDATE(), UsuarioModificacion = @Quien
                     WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Usuario);
                    IF @@ROWCOUNT = 0
                        INSERT INTO dbo.CONSULTAS_IA_USUARIO (Usuario, PuedeUsar, VeCreditos, VeCostos, TopeCreditosMes, {(conEmail ? "EnviaEmails, " : "")}{(conTareas ? "HaceTareas, " : "")}UsuarioModificacion)
                        VALUES (@Usuario, @PuedeUsar, @VeCreditos, @VeCostos, @TopeCreditosMes, {(conEmail ? "@EnviaEmails, " : "")}{(conTareas ? "@HaceTareas, " : "")}@Quien);
                    """, new { Usuario = u.Usuario.Trim(), u.PuedeUsar, u.VeCreditos, u.VeCostos, u.TopeCreditosMes, u.EnviaEmails, u.HaceTareas, Quien = quien },
                    (SqlTransaction)tx, cancellationToken: ct));
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.TA_CONFIGURACION SET VALOR = @Valor, FechaHora_Modificacion = GETDATE() WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
                IF @@ROWCOUNT = 0 INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'CONSULTAS_IA', @Clave, @Valor, GETDATE());
                """, new { Clave = ConsultasIaEmailModo.Clave, Valor = modoEmail }, (SqlTransaction)tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
        }

        if (usuario.CurrentUser?.SuperAdmin == true && Central is not null && session.GetActiveSession()?.BaseId is > 0 and var idBase)
        {
            foreach (var m in new[] { config.ModeloCliente, config.ModeloBase })
                if (!string.IsNullOrWhiteSpace(m) && Modelos.All(o => o.Modelo != m.Trim()))
                    throw new InvalidOperationException($"El modelo {m} no está en la lista de modelos disponibles.");
            await using var cn = new SqlConnection(Central);
            await cn.OpenAsync(ct);
            await AsegurarEsquemaCentralAsync(cn, ct);
            var idCliente = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT LTRIM(RTRIM(idcliente)) FROM dbo.bases WHERE id = @idBase;", new { idBase }, cancellationToken: ct));
            if (string.IsNullOrWhiteSpace(idCliente))
                throw new InvalidOperationException("La base activa no tiene cliente en la central: no se puede grabar el modelo.");
            foreach (var (idB, modelo) in new[] { (0, config.ModeloCliente), (idBase, config.ModeloBase) })
                await cn.ExecuteAsync(new CommandDefinition("""
                    IF @Modelo = N''
                        DELETE FROM dbo.CONSULTAS_IA_MODELO WHERE IdCliente = @IdCliente AND IdBase = @IdBase;
                    ELSE IF EXISTS (SELECT 1 FROM dbo.CONSULTAS_IA_MODELO WHERE IdCliente = @IdCliente AND IdBase = @IdBase)
                        UPDATE dbo.CONSULTAS_IA_MODELO SET Modelo = @Modelo, FechaModificacion = GETDATE(), UsuarioModificacion = @Quien
                        WHERE IdCliente = @IdCliente AND IdBase = @IdBase;
                    ELSE
                        INSERT INTO dbo.CONSULTAS_IA_MODELO (IdCliente, IdBase, Modelo, UsuarioModificacion) VALUES (@IdCliente, @IdBase, @Modelo, @Quien);
                    """, new { IdCliente = idCliente, IdBase = idB, Modelo = (modelo ?? string.Empty).Trim(), Quien = quien }, cancellationToken: ct));
        }

        await events.LogAuditAsync(Modulo, "GuardarConfiguracion", "CONSULTAS_IA_USUARIO", session.GetActiveSession()?.BaseId.ToString(CultureInfo.InvariantCulture) ?? "",
            "Configuración del Asistente IA grabada.",
            new { Usuarios = config.Usuarios.Select(u => new { u.Usuario, u.PuedeUsar, u.VeCreditos, u.VeCostos, u.EnviaEmails, u.HaceTareas, u.TopeCreditosMes }), EmailModo = modoEmail,
                  config.ModeloCliente, config.ModeloBase },
            ct);
    }

    // ---- utilidades --------------------------------------------------------------------------------------------------

    internal static async Task RequerirTablasAsync(SqlConnection cn, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.CONSULTAS_IA_USUARIO', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.CONSULTAS_IA_FRECUENTE', N'U') IS NOT NULL THEN 1 ELSE 0 END;",
                cancellationToken: ct)) != 1)
            throw new InvalidOperationException("Falta aplicar en esta base la actualización 2026-12-03-071__consultas_ia_historial_menu_web.sql " +
                                                "(Utilidades > Actualizaciones).");
    }

    private static async Task<bool> TieneColumnaAsync(SqlConnection cn, string tabla, string columna, CancellationToken ct) =>
        await cn.ExecuteScalarAsync<int?>(new CommandDefinition("SELECT COL_LENGTH(@T, @C);", new { T = "dbo." + tabla, C = columna }, cancellationToken: ct)) is not null;

    private sealed class FilaPermiso
    {
        public bool PuedeUsar { get; set; }
        public bool VeCreditos { get; set; }
        public bool VeCostos { get; set; }
        public int? TopeCreditosMes { get; set; }
        public bool EnviaEmails { get; set; }
        public bool HaceTareas { get; set; }
    }
}
