using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IVentaDemoAdminService
{
    /// <summary>Una fila por familia de <see cref="VentaRubrosCatalogo"/>, tenga o no demo creada.</summary>
    Task<IReadOnlyList<VentaDemoAdminDto>> ListarAsync(CancellationToken ct = default);

    /// <summary>
    /// Crea (o completa) la demo de una familia: cliente y usuario central, base restaurada desde la
    /// plantilla del registro público, módulos activos, permisos limitados y fila en VentaDemos.
    /// Idempotente: si ya existe, actualiza negocio/ruta y vuelve a aplicar permisos y módulos.
    /// </summary>
    Task<VentaDemoAdminDto> CrearOActualizarAsync(string familia, string negocioEjemplo, string usuario, CancellationToken ct = default);

    /// <summary>Guarda el estado actual de la base demo como "dorado": lo que se restaura cada noche.</summary>
    Task GuardarBackupDoradoAsync(string familia, string usuario, CancellationToken ct = default);

    /// <summary>Restaura ya la base demo desde su backup dorado (corta las sesiones abiertas).</summary>
    Task RestaurarAsync(string familia, string motivo, CancellationToken ct = default);

    /// <summary>Activa o pausa la demo (pausada, /demo/{rubro} muestra "todavía no está lista").</summary>
    Task CambiarActivoAsync(string familia, bool activo, string usuario, CancellationToken ct = default);

    /// <summary>
    /// Para el proceso nocturno: restaura cada demo activa con backup dorado que todavía no se reinició
    /// desde <paramref name="corteUtc"/>. Cada demo se "reserva" con un UPDATE atómico, así dos
    /// servidores web no la restauran a la vez. Devuelve las familias restauradas.
    /// </summary>
    Task<IReadOnlyList<string>> RestaurarPendientesAsync(DateTime corteUtc, CancellationToken ct = default);
}

/// <summary>
/// Administrar → Demos: arma y mantiene las bases de demostración de la página de venta
/// (docs/modulos/venta-online.md). Reusa el aprovisionamiento del registro público
/// (<see cref="ICentralProvisioningService"/>) sin pasar por el alta oficial de clientes.
/// </summary>
public sealed partial class VentaDemoAdminService(
    IConfiguration configuration,
    ICentralProvisioningService provisioning,
    ICentralAdminService centralAdmin,
    IVentaDemoService ventaDemos,
    IServiceScopeFactory scopeFactory,
    IIaConsumoService iaConsumo,
    IAppEventService appEvents) : IVentaDemoAdminService
{
    private const string ModuleName = "VentaOnline";
    private const string SistemaLegacy = "CN000PR";
    private const string AlfabetoClave = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    /// <summary>Claves de menú que el usuario demo nunca ve (si no se configura VentaDemo:MenuExcluido).</summary>
    private static readonly string[] CorrerFechasPorDefecto = ["TICK[_]%", "ALFACORE[_]PARTES[_]HORAS%",
        // Ventas, compras, caja y asientos: sin esto los datos de ejemplo quedan cada día más viejos.
        "C[_]MV[_]CPTE%", "V[_]MV[_]CPTE%", "V[_]MV[_]STOCK", "MV[_]ASIENTOS", "MV[_]APLICACION", "POS[_]TURNO%",
        "ALFACORE[_]%[_]OPERACION"];

    private static readonly string[] MenuExcluidoPorDefecto =
    [
        "D015001", "D015002", "D989003", "DCONFIGGENERAL", "DCONFIGWEBPORTAL", "D010185-WEB-CONV-CONFIG"
    ];

    private string CentralConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaCentral'.");

    private string AlfaGestionConnectionString => configuration.GetConnectionString("AlfaGestion")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public async Task<IReadOnlyList<VentaDemoAdminDto>> ListarAsync(CancellationToken ct = default)
    {
        await using var central = await AbrirCentralAsync(ct);
        var filas = (await central.QueryAsync<FilaDemo>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(v.Familia)) AS Familia, v.IdBase, LTRIM(RTRIM(v.CentralLogin)) AS CentralLogin,
                   LTRIM(RTRIM(ISNULL(v.RutaInicial, N''))) AS RutaInicial, LTRIM(RTRIM(ISNULL(v.NegocioEjemplo, N''))) AS NegocioEjemplo,
                   v.Activo, v.BackupDorado, v.BackupDoradoUtc, v.UltimoResetUtc, ISNULL(b.dbname, N'') AS DbName
            FROM dbo.VentaDemos v
            LEFT JOIN dbo.bases b ON b.id = v.IdBase;
            """, cancellationToken: ct))).ToList();

        return VentaRubrosCatalogo.Demos.Select(f =>
        {
            var fila = filas.FirstOrDefault(x => string.Equals(x.Familia, f.Clave, StringComparison.OrdinalIgnoreCase));
            return new VentaDemoAdminDto
            {
                Familia = f.Clave,
                Titulo = f.Titulo,
                Existe = fila is not null,
                IdBase = fila?.IdBase ?? 0,
                DbName = fila?.DbName ?? string.Empty,
                CentralLogin = fila?.CentralLogin ?? LoginDe(f.Clave),
                NegocioEjemplo = fila?.NegocioEjemplo is { Length: > 0 } n ? n : f.NegocioEjemplo,
                RutaInicial = fila?.RutaInicial ?? f.RutaInicial,
                Activo = fila?.Activo ?? false,
                BackupDorado = fila?.BackupDorado,
                BackupDoradoUtc = fila?.BackupDoradoUtc,
                UltimoResetUtc = fila?.UltimoResetUtc,
                SlugPrueba = f.SlugPrueba
            };
        }).ToList();
    }

    public async Task<VentaDemoAdminDto> CrearOActualizarAsync(string familia, string negocioEjemplo, string usuario, CancellationToken ct = default)
    {
        var fam = BuscarDemo(familia);
        var negocio = string.IsNullOrWhiteSpace(negocioEjemplo) ? fam.NegocioEjemplo : negocioEjemplo.Trim();
        if (negocio.Length > 100)
            negocio = negocio[..100];

        var idCliente = IdClienteDe(fam.Clave);
        var login = LoginDe(fam.Clave);

        try
        {
            await using var central = await AbrirCentralAsync(ct);
            var claveGuardada = await central.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT Clave FROM dbo.VentaDemos WHERE Familia = @Familia;", new { Familia = fam.Clave }, cancellationToken: ct));
            var clave = string.IsNullOrWhiteSpace(claveGuardada) ? GenerarClave() : claveGuardada;

            await AsegurarClienteYUsuarioCentralAsync(central, idCliente, login, clave, negocio, ct);

            // Restaura la plantilla (si la base no existe), crea login SQL, aplica actualizaciones,
            // crea el usuario interno (TA_USUARIOS.NOMBRE = login) y registra la base en dbo.bases.
            var prov = await provisioning.ProvisionAsync(new PublicProvisioningRequest
            {
                IdCliente = idCliente,
                RazonSocial = negocio,
                Email = string.Empty,
                UserName = login,
                Password = clave
            }, ct);
            if (!prov.Success)
                throw new InvalidOperationException(prov.Message);

            var baseDemo = await central.QuerySingleAsync<FilaBase>(new CommandDefinition("""
                SELECT TOP (1) id AS IdBase, dbserver AS DbServer, dbname AS DbName, dbuser AS DbUser, dbpassword AS DbPassword
                FROM dbo.bases WHERE LTRIM(RTRIM(idcliente)) = @IdCliente AND dbname = @DbName ORDER BY id;
                """, new { IdCliente = idCliente, DbName = prov.DatabaseName }, cancellationToken: ct));

            await ActivarModulosAsync(idCliente, fam.Familia, usuario, ct);
            await FijarTopeIaAsync(idCliente, ct);
            await AplicarActualizacionesAsync(baseDemo, usuario, ct);
            await PrepararBaseDemoAsync(baseDemo, login, negocio, ct);
            await DarPermisosAdministradoresAsync(baseDemo, fam.PermisosAdministradores, ct);
            await DarResumenDelDiaAsync(baseDemo, login, fam, ct);
            await FijarFavoritosAsync(baseDemo, login, fam.Favoritos, ct);

            await central.ExecuteAsync(new CommandDefinition("""
                IF EXISTS (SELECT 1 FROM dbo.VentaDemos WHERE Familia = @Familia)
                    UPDATE dbo.VentaDemos
                    SET IdBase = @IdBase, CentralLogin = @Login, RutaInicial = @Ruta, NegocioEjemplo = @Negocio,
                        Clave = @Clave, ModificadoUtc = GETUTCDATE()
                    WHERE Familia = @Familia;
                ELSE
                    INSERT INTO dbo.VentaDemos (Familia, IdBase, CentralLogin, RutaInicial, NegocioEjemplo, Activo, Clave)
                    VALUES (@Familia, @IdBase, @Login, @Ruta, @Negocio, 1, @Clave);
                """, new { Familia = fam.Clave, baseDemo.IdBase, Login = login, Ruta = fam.RutaInicial, Negocio = negocio, Clave = clave },
                cancellationToken: ct));

            ventaDemos.LimpiarCache();
            await appEvents.LogAuditAsync(ModuleName, "DemoCrear", "ALFA_CENTRAL.VentaDemos", fam.Clave,
                $"Demo {fam.Clave} creada o actualizada (base {baseDemo.DbName}).", new { idCliente, login, negocio, usuario }, ct);

            return (await ListarAsync(ct)).First(d => d.Familia == fam.Clave);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var incidente = await appEvents.LogErrorAsync(ModuleName, "DemoCrear", ex, "No se pudo crear la demo.", new { familia = fam.Clave, idCliente }, ct: ct);
            throw new AppUserFacingException($"No se pudo crear la demo: {ex.Message}", incidente, ex);
        }
    }

    public async Task GuardarBackupDoradoAsync(string familia, string usuario, CancellationToken ct = default)
    {
        var fam = BuscarDemo(familia);
        await using var central = await AbrirCentralAsync(ct);
        var demo = await CargarDemoConBaseAsync(central, fam.Clave, ct);
        var carpeta = CarpetaBackups();
        var archivo = $@"{carpeta.TrimEnd('\\')}\{demo.DbName}_dorado.bak";

        await using var master = new SqlConnection(MasterDe(demo.DbServer));
        await master.OpenAsync(ct);
        await master.ExecuteAsync(new CommandDefinition("EXEC master.dbo.xp_create_subdir @Carpeta;", new { Carpeta = carpeta }, cancellationToken: ct));
        await master.ExecuteAsync(new CommandDefinition(
            $"BACKUP DATABASE [{NombreSeguro(demo.DbName)}] TO DISK = @Archivo WITH INIT, COPY_ONLY, FORMAT;",
            new { Archivo = archivo }, commandTimeout: 600, cancellationToken: ct));

        await central.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.VentaDemos SET BackupDorado = @Archivo, BackupDoradoUtc = GETUTCDATE(), ModificadoUtc = GETUTCDATE() WHERE Familia = @Familia;",
            new { Archivo = archivo, Familia = fam.Clave }, cancellationToken: ct));
        ventaDemos.LimpiarCache();
        await appEvents.LogAuditAsync(ModuleName, "DemoBackupDorado", "ALFA_CENTRAL.VentaDemos", fam.Clave,
            $"Estado actual de la demo guardado como dorado ({archivo}).", new { usuario }, ct);
    }

    public async Task RestaurarAsync(string familia, string motivo, CancellationToken ct = default)
    {
        var fam = BuscarDemo(familia);
        await using var central = await AbrirCentralAsync(ct);
        var demo = await CargarDemoConBaseAsync(central, fam.Clave, ct);
        if (string.IsNullOrWhiteSpace(demo.BackupDorado))
            throw new AppUserFacingException("Esta demo todavía no tiene un estado guardado. Usá \"Guardar estado actual\" primero.", string.Empty);

        await RestaurarBaseAsync(demo, fam, ct);
        await central.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.VentaDemos SET UltimoResetUtc = GETUTCDATE() WHERE Familia = @Familia;", new { Familia = fam.Clave }, cancellationToken: ct));
        await appEvents.LogAuditAsync(ModuleName, "DemoRestaurar", "ALFA_CENTRAL.VentaDemos", fam.Clave,
            $"Demo restaurada desde el estado guardado ({motivo}).", null, ct);
    }

    public async Task CambiarActivoAsync(string familia, bool activo, string usuario, CancellationToken ct = default)
    {
        var fam = BuscarDemo(familia);
        await using var central = await AbrirCentralAsync(ct);
        await central.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.VentaDemos SET Activo = @Activo, ModificadoUtc = GETUTCDATE() WHERE Familia = @Familia;",
            new { Activo = activo, Familia = fam.Clave }, cancellationToken: ct));
        ventaDemos.LimpiarCache();
        await appEvents.LogAuditAsync(ModuleName, activo ? "DemoActivar" : "DemoPausar", "ALFA_CENTRAL.VentaDemos", fam.Clave,
            activo ? "Demo activada." : "Demo pausada.", new { usuario }, ct);
    }

    public async Task<IReadOnlyList<string>> RestaurarPendientesAsync(DateTime corteUtc, CancellationToken ct = default)
    {
        await using var central = await AbrirCentralAsync(ct);
        var familias = (await central.QueryAsync<string>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(Familia)) FROM dbo.VentaDemos
            WHERE Activo = 1 AND ISNULL(BackupDorado, N'') <> N'' AND (UltimoResetUtc IS NULL OR UltimoResetUtc < @Corte);
            """, new { Corte = corteUtc }, cancellationToken: ct))).ToList();

        var restauradas = new List<string>();
        foreach (var familia in familias)
        {
            // Reserva atómica: si otro servidor ya la tomó, este UPDATE no toca filas y se sigue.
            var tomada = await central.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.VentaDemos SET UltimoResetUtc = GETUTCDATE()
                WHERE Familia = @Familia AND (UltimoResetUtc IS NULL OR UltimoResetUtc < @Corte);
                """, new { Familia = familia, Corte = corteUtc }, cancellationToken: ct));
            if (tomada == 0)
                continue;

            try
            {
                var demo = await CargarDemoConBaseAsync(central, familia, ct);
                await RestaurarBaseAsync(demo, BuscarDemo(familia), ct);
                restauradas.Add(familia);
                await appEvents.LogAuditAsync(ModuleName, "DemoRestaurar", "ALFA_CENTRAL.VentaDemos", familia,
                    "Demo restaurada por el proceso nocturno.", null, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await appEvents.LogErrorAsync(ModuleName, "DemoRestaurarNocturno", ex,
                    "No se pudo restaurar la demo en el proceso nocturno.", new { familia }, AppEventSeverity.Warning, ct);
            }
        }

        return restauradas;
    }

    // --- Pasos de la creación ---

    private static async Task AsegurarClienteYUsuarioCentralAsync(SqlConnection central, string idCliente, string login, string clave, string negocio, CancellationToken ct)
    {
        await central.ExecuteAsync(new CommandDefinition("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Clientes WHERE LTRIM(RTRIM(idcliente)) = @IdCliente)
                INSERT INTO dbo.Clientes (idcliente, nombre, superadmin, idweb, password, verified, type, verified_code, created)
                VALUES (@IdCliente, @Nombre, 0, N'', @Clave, 1, N'M', N'DEMO-VENTA', GETDATE());
            ELSE
                UPDATE dbo.Clientes SET nombre = @Nombre, password = @Clave, superadmin = 0 WHERE LTRIM(RTRIM(idcliente)) = @IdCliente;

            IF NOT EXISTS (SELECT 1 FROM dbo.users WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(@Login))
                INSERT INTO dbo.users ([user], password, idcliente, isAdmin, name) VALUES (@Login, @Clave, @IdCliente, 0, N'Demo');
            ELSE
                UPDATE dbo.users SET password = @Clave, idcliente = @IdCliente, isAdmin = 0 WHERE UPPER(LTRIM(RTRIM([user]))) = UPPER(@Login);
            """, new { IdCliente = idCliente, Nombre = $"DEMO · {negocio}", Login = login, Clave = clave }, cancellationToken: ct));
    }

    private async Task ActivarModulosAsync(string idCliente, VentaFamilia fam, string usuario, CancellationToken ct)
    {
        var modulos = await centralAdmin.GetModulosAsync(ct);
        foreach (var codigo in fam.Modulos)
        {
            var modulo = modulos.FirstOrDefault(m => string.Equals(m.Codigo, codigo, StringComparison.OrdinalIgnoreCase) && m.Activo);
            if (modulo is null)
                continue;
            try
            {
                await centralAdmin.ActivarModuloAsync(new ActivarModuloRequest { IdCliente = idCliente, IdModulo = modulo.Id, ActivadoPor = $"demo:{usuario}" }, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Ya activo u otra condición no fatal: se registra y se sigue con el resto.
                await appEvents.LogErrorAsync(ModuleName, "DemoModulo", ex, "No se pudo activar un módulo de la demo.",
                    new { idCliente, codigo }, AppEventSeverity.Warning, ct);
            }
        }
    }

    /// <summary>
    /// Tope mensual de créditos de IA de la demo (VentaDemo:TopeIaCreditos, 3.000 por defecto ≈ USD 3):
    /// la demo es pública y "Sugerir con IA" y las consultas consumen OpenAI. No es fatal si falla.
    /// </summary>
    private async Task FijarTopeIaAsync(string idCliente, CancellationToken ct)
    {
        var tope = configuration.GetValue("VentaDemo:TopeIaCreditos", 3000);
        if (tope <= 0)
            return;
        try
        {
            await iaConsumo.SaveTopeAsync(idCliente, tope, 80, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await appEvents.LogErrorAsync(ModuleName, "DemoTopeIa", ex, "No se pudo fijar el tope de IA de la demo.",
                new { idCliente, tope }, AppEventSeverity.Warning, ct);
        }
    }

    /// <summary>
    /// Deja la base demo con todas las actualizaciones de AlfaCore: las pendientes (más nuevas que su
    /// versión) y las "salteadas" (la plantilla puede traer marcada una versión más nueva que scripts que
    /// nunca corrió). Se usa al crear la demo y después de cada restauración: el backup dorado puede ser
    /// anterior a la última actualización del sistema y sin esto la demo quedaría con la estructura vieja
    /// (ej. "No se pudieron cargar los puntos de venta") hasta reiniciar el servidor. Corre en un contexto
    /// aparte apuntado a la base demo (no toca la sesión de quien la usa).
    /// </summary>
    private async Task AplicarActualizacionesAsync(FilaBase b, string usuario, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<ISessionService>();
        session.SetWebhookOverride(new SessionDto
        {
            Id = Guid.Parse($"00000000-0000-0000-0000-{b.IdBase:000000000000}"),
            BaseId = b.IdBase,
            Nombre = b.DbName,
            Servidor = b.DbServer,
            BaseDatos = b.DbName,
            Usuario = b.DbUser,
            Password = b.DbPassword,
            TrustServerCertificate = true
        });
        try
        {
            var actualizaciones = scope.ServiceProvider.GetRequiredService<IActualizacionesService>();
            var pendientes = await actualizaciones.ExecutePendingAsync(new ActualizacionesRunRequest
            {
                UsuarioAccion = $"demo:{usuario}",
                PcAccion = Environment.MachineName,
                ForzarRutaLocal = true,
                EsEjecucionAutomatica = true
            }, ct);
            var salteados = await actualizaciones.AplicarSalteadosAsync($"demo:{usuario}", Environment.MachineName, ct);
            await appEvents.LogAuditAsync(ModuleName, "DemoActualizaciones", "VentaDemo", b.DbName,
                "Actualizaciones aplicadas en la base demo.", new { pendientes.CantidadAplicada, pendientes.VersionFinal, Salteados = salteados.CantidadAplicada }, ct);
        }
        finally
        {
            session.ClearWebhookOverride();
        }
    }

    /// <summary>Marca la base como demo, limita los permisos del usuario demo y le deja el nombre del negocio.</summary>
    private async Task PrepararBaseDemoAsync(FilaBase b, string login, string negocio, CancellationToken ct)
    {
        await using var cn = new SqlConnection(ConexionBase(b));
        await cn.OpenAsync(ct);

        var excluidas = configuration.GetSection("VentaDemo:MenuExcluido").Get<string[]>() is { Length: > 0 } conf ? conf : MenuExcluidoPorDefecto;

        // Permisos: con alguno cargado, el usuario ve solo lo tildado (PermissionService). Se tilda
        // todo el menú web habilitado menos lo de administración.
        await cn.ExecuteAsync(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NOT NULL
            BEGIN
                DELETE FROM dbo.ALFACORE_TAREAS_WEB WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Login);
                INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
                SELECT DISTINCT @Login, @Sistema, LTRIM(RTRIM(m.Clave)), GETDATE(), N'DEMO'
                FROM dbo.ALFACORE_MENU_WEB m
                WHERE m.HabilitadoWeb = 1 AND ISNULL(m.Clave, N'') <> N''
                  AND LTRIM(RTRIM(m.Clave)) NOT IN @Excluidas
                  AND LTRIM(RTRIM(m.Clave)) NOT LIKE N'ADMIN%';
            END;
            """, new { Login = login, Sistema = SistemaLegacy, Excluidas = excluidas }, cancellationToken: ct));

        // Marca de demo: CorreoSalienteService y el punto de venta la miran para no mandar mails reales.
        await GuardarConfigAsync(cn, "VENTA_DEMO", "SI", ct);
        // Barrera para cualquier otro envío: con una cuenta propia (inexistente) cargada, ningún camino
        // cae en la cuenta de respaldo de ALFA NET (RegistroPublico:Email*), así que el envío falla.
        await GuardarConfigAsync(cn, "EMAIL_SERVER", "smtp.demo.invalid", ct);
        await GuardarConfigAsync(cn, "EMAIL_PORT", "25", ct);
        await GuardarConfigAsync(cn, "EMAIL_CTA", "demo@demo.invalid", ct);
        await GuardarConfigAsync(cn, "EMAIL_PASS", "demo", ct);
        await GuardarConfigAsync(cn, "EMAIL_SSL", "NO", ct);
        // Sin certificado de ARCA (una demo nunca usa uno real): el punto de venta arranca en factura
        // proforma, que se cobra de punta a punta sin pasar por ARCA.
        await GuardarConfigAsync(cn, "TPV_COMPROBANTE_DEFAULT", "FP", ct);
        await GuardarConfigAsync(cn, "USAPROFORMA", "SI", ct);
        // Carga de comprobantes (distribuidoras): la proforma tiene que estar entre los tipos ofrecidos.
        await GuardarConfigAsync(cn, "USAFACTURAPROFORMA", "SI", ct);
        // La plantilla trae NoFacturaVencidos = SI y la carga de comprobantes todavía no tiene ese control:
        // con la clave activa frena cualquier grabación ("requiere incorporar sus controles de... deuda vencida").
        await GuardarConfigAsync(cn, "NOFACTURAVENCIDOS", "NO", ct);
        // El comprobante "de esta PC" se guarda por nombre de equipo y le gana al de la base: la plantilla
        // trae los de las PCs donde se armó. En la demo se borran para que mande TPV_COMPROBANTE_DEFAULT.
        await cn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) LIKE N'%[_]GOUR[_]CPTE[_]PC';", cancellationToken: ct));
        await GuardarConfigAsync(cn, "NOMBRE", negocio, ct);
    }

    /// <summary>
    /// Suma esas opciones a los administradores de la base demo. Solo a los que ya tienen permisos cargados:
    /// cargarle el primero a quien no tiene ninguno lo dejaría viendo únicamente eso.
    /// </summary>
    private static async Task DarPermisosAdministradoresAsync(FilaBase b, IReadOnlyList<string> claves, CancellationToken ct)
    {
        if (claves.Count == 0)
            return;

        await using var cn = new SqlConnection(ConexionBase(b));
        await cn.OpenAsync(ct);
        foreach (var clave in claves)
            await cn.ExecuteAsync(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
                    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
                    SELECT DISTINCT LTRIM(RTRIM(u.NOMBRE)), @Sistema, @Clave, GETDATE(), N'DEMO'
                    FROM dbo.TA_USUARIOS u
                    WHERE UPPER(LTRIM(RTRIM(u.SISTEMA))) = @Sistema AND ISNULL(u.Administrador, 0) = 1
                      AND EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB t
                                  WHERE UPPER(LTRIM(RTRIM(t.Usuario))) = UPPER(LTRIM(RTRIM(u.NOMBRE))) AND t.Sistema = @Sistema)
                      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB t
                                      WHERE UPPER(LTRIM(RTRIM(t.Usuario))) = UPPER(LTRIM(RTRIM(u.NOMBRE))) AND t.Sistema = @Sistema AND t.Clave = @Clave);
                """, new { Sistema = SistemaLegacy, Clave = clave }, cancellationToken: ct));
    }

    /// <summary>
    /// Le da al usuario de la demo la franja "Hoy" del Inicio sin hacerlo administrador. Las demos de servicio
    /// técnico quedan afuera: no tienen ventas ni caja y la franja mostraría todo en cero.
    /// </summary>
    private static async Task DarResumenDelDiaAsync(FilaBase b, string login, VentaDemoDefinicion definicion, CancellationToken ct)
    {
        if (definicion.Familia.Clave == VentaRubrosCatalogo.FamiliaServicios)
            return;

        await using var cn = new SqlConnection(ConexionBase(b));
        await cn.OpenAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS
                               WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Login) AND Sistema = @Sistema AND Clave = @Clave)
                INSERT INTO dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS (Usuario, Sistema, Clave, UsuarioGrabacion)
                VALUES (@Login, @Sistema, @Clave, N'DEMO');
            """, new { Login = login, Sistema = SistemaLegacy, Clave = PermisosWebCatalogo.ResumenDelDia }, cancellationToken: ct));
    }

    /// <summary>
    /// Deja esos favoritos, en ese orden, al usuario de la demo y a los administradores de la base. Se llama al
    /// crear la demo y después de cada restauración, así no depende de cuándo se guardó el estado.
    /// </summary>
    private static async Task FijarFavoritosAsync(FilaBase b, string login, IReadOnlyList<string> claves, CancellationToken ct)
    {
        if (claves.Count == 0)
            return;

        await using var cn = new SqlConnection(ConexionBase(b));
        await cn.OpenAsync(ct);
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.ALFACORE_FAVORITOS', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)) == 0)
            return;

        var usuarios = (await cn.QueryAsync<string>(new CommandDefinition("""
            SELECT DISTINCT LTRIM(RTRIM(NOMBRE)) FROM dbo.TA_USUARIOS
            WHERE UPPER(LTRIM(RTRIM(SISTEMA))) = @Sistema
              AND (UPPER(LTRIM(RTRIM(NOMBRE))) = UPPER(@Login) OR ISNULL(Administrador, 0) = 1);
            """, new { Login = login, Sistema = SistemaLegacy }, cancellationToken: ct))).ToList();

        foreach (var usuario in usuarios)
        {
            await cn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM dbo.ALFACORE_FAVORITOS WHERE UPPER(LTRIM(RTRIM(Usuario))) = UPPER(@Usuario) AND Sistema = @Sistema;",
                new { Usuario = usuario, Sistema = SistemaLegacy }, cancellationToken: ct));
            for (var orden = 0; orden < claves.Count; orden++)
                await cn.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO dbo.ALFACORE_FAVORITOS (Usuario, Sistema, Clave, Orden) VALUES (@Usuario, @Sistema, @Clave, @Orden);",
                    new { Usuario = usuario, Sistema = SistemaLegacy, Clave = claves[orden], Orden = orden + 1 }, cancellationToken: ct));

            // Los favoritos "de fábrica" (Clientes, Proveedores...) se muestran igual salvo que estén excluidos con "~".
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.ALFACORE_FAVORITOS (Usuario, Sistema, Clave, Orden)
                SELECT DISTINCT @Usuario, @Sistema, N'~' + LTRIM(RTRIM(m.Clave)), 99
                FROM dbo.ALFACORE_MENU_WEB m
                WHERE m.EsFavoritoDefault = 1 AND LTRIM(RTRIM(m.Clave)) NOT IN @Claves;
                """, new { Usuario = usuario, Sistema = SistemaLegacy, Claves = claves }, cancellationToken: ct));
        }
    }

    private static async Task GuardarConfigAsync(SqlConnection cn, string clave, string valor, CancellationToken ct)
        => await cn.ExecuteAsync(new CommandDefinition("""
            IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave)
                UPDATE dbo.TA_CONFIGURACION SET VALOR = @Valor WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            ELSE
                INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO) VALUES (@Clave, @Valor, N'SISTEMA');
            """, new { Clave = clave, Valor = valor }, cancellationToken: ct));

    private async Task RestaurarBaseAsync(FilaDemoBase demo, VentaDemoDefinicion definicion, CancellationToken ct)
    {
        var db = NombreSeguro(demo.DbName);
        await using var master = new SqlConnection(MasterDe(demo.DbServer));
        await master.OpenAsync(ct);
        await master.ExecuteAsync(new CommandDefinition($"""
            ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            RESTORE DATABASE [{db}] FROM DISK = @Archivo WITH REPLACE;
            ALTER DATABASE [{db}] SET MULTI_USER;
            """, new { Archivo = demo.BackupDorado }, commandTimeout: 900, cancellationToken: ct));

        // El estado guardado puede ser de antes de la última actualización de AlfaCore.
        var baseDemo = new FilaBase
        {
            IdBase = demo.IdBase,
            DbServer = demo.DbServer,
            DbName = demo.DbName,
            DbUser = demo.DbUser,
            DbPassword = demo.DbPassword
        };
        await AplicarActualizacionesAsync(baseDemo, "vuelta-a-cero", ct);
        await DarPermisosAdministradoresAsync(baseDemo, definicion.PermisosAdministradores, ct);
        await DarResumenDelDiaAsync(baseDemo, LoginDe(definicion.Clave), definicion, ct);
        await FijarFavoritosAsync(baseDemo, LoginDe(definicion.Clave), definicion.Favoritos, ct);
        await CorrerFechasAsync(demo, ct);
    }

    /// <summary>
    /// Corre las fechas de las tablas de <c>VentaDemo:CorrerFechasTablas</c> (patrones LIKE) tantos días como
    /// pasaron desde que se guardó el estado. Sin esto, en servicio técnico los tickets se ven cada día más
    /// vencidos y las horas cargadas quedan en semanas viejas.
    /// </summary>
    private async Task CorrerFechasAsync(FilaDemoBase demo, CancellationToken ct)
    {
        var dias = DiasACorrer(demo.BackupDoradoUtc, DateTime.UtcNow);
        if (dias <= 0)
            return;

        var patrones = configuration.GetSection("VentaDemo:CorrerFechasTablas").Get<string[]>() is { Length: > 0 } conf
            ? conf
            : CorrerFechasPorDefecto;
        await using var cn = new SqlConnection(ConexionBase(new FilaBase
        {
            IdBase = demo.IdBase,
            DbServer = demo.DbServer,
            DbName = demo.DbName,
            DbUser = demo.DbUser,
            DbPassword = demo.DbPassword
        }));
        await cn.OpenAsync(ct);
        foreach (var patron in patrones)
        {
            var columnas = await cn.QueryAsync<(string Tabla, string Columna)>(new CommandDefinition("""
                SELECT t.name, c.name
                FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id
                WHERE t.name LIKE @Patron
                  AND TYPE_NAME(c.system_type_id) IN ('datetime', 'datetime2', 'date', 'smalldatetime');
                """, new { Patron = patron }, cancellationToken: ct));
            foreach (var tabla in columnas.GroupBy(x => x.Tabla))
            {
                var sets = string.Join(", ", tabla.Select(x => $"{Corchetes(x.Columna)} = DATEADD(day, @Dias, {Corchetes(x.Columna)})"));
                await cn.ExecuteAsync(new CommandDefinition($"UPDATE dbo.{Corchetes(tabla.Key)} SET {sets};",
                    new { Dias = dias }, commandTimeout: 300, cancellationToken: ct));
            }
        }
    }

    /// <summary>Días enteros entre el guardado del estado y hoy (0 si no hay fecha o es de hoy).</summary>
    public static int DiasACorrer(DateTime? guardadoUtc, DateTime ahoraUtc)
        => guardadoUtc is { } g && ahoraUtc.Date > g.Date ? (ahoraUtc.Date - g.Date).Days : 0;

    private static string Corchetes(string nombre) => "[" + nombre.Replace("]", "]]") + "]";

    // --- Ayudas ---

    private async Task<SqlConnection> AbrirCentralAsync(CancellationToken ct)
    {
        var central = new SqlConnection(CentralConnectionString);
        await central.OpenAsync(ct);
        if (await central.ExecuteScalarAsync<int>(new CommandDefinition(CentralVentaDemosSchema.VerificacionSql, cancellationToken: ct)) == 0)
            await central.ExecuteAsync(new CommandDefinition(CentralVentaDemosSchema.Script, commandTimeout: 120, cancellationToken: ct));
        return central;
    }

    private static async Task<FilaDemoBase> CargarDemoConBaseAsync(SqlConnection central, string familia, CancellationToken ct)
        => await central.QuerySingleOrDefaultAsync<FilaDemoBase>(new CommandDefinition("""
               SELECT v.IdBase, v.BackupDorado, v.BackupDoradoUtc, b.dbserver AS DbServer, b.dbname AS DbName,
                      b.dbuser AS DbUser, b.dbpassword AS DbPassword
               FROM dbo.VentaDemos v JOIN dbo.bases b ON b.id = v.IdBase
               WHERE v.Familia = @Familia;
               """, new { Familia = familia }, cancellationToken: ct))
           ?? throw new AppUserFacingException("Esa demo todavía no está creada.", string.Empty);

    private string MasterDe(string server) => new SqlConnectionStringBuilder(AlfaGestionConnectionString)
    {
        DataSource = server,
        InitialCatalog = "master",
        ApplicationName = "AlfaCore-VentaDemo"
    }.ConnectionString;

    private static string ConexionBase(FilaBase b) => new SqlConnectionStringBuilder
    {
        DataSource = b.DbServer,
        InitialCatalog = b.DbName,
        UserID = b.DbUser,
        Password = b.DbPassword,
        TrustServerCertificate = true,
        ApplicationName = "AlfaCore-VentaDemo"
    }.ConnectionString;

    private string CarpetaBackups()
    {
        var carpeta = configuration["VentaDemo:CarpetaBackups"]?.Trim();
        if (!string.IsNullOrWhiteSpace(carpeta))
            return carpeta;

        // Por defecto, al lado de la plantilla del registro público: ...\Backups\Plantillas → ...\Backups\Demos
        var plantilla = configuration["RegistroPublico:BackupTemplatePath"]?.Trim();
        var dirPlantilla = string.IsNullOrWhiteSpace(plantilla) ? null : Path.GetDirectoryName(plantilla);
        var padre = dirPlantilla is null ? null : Path.GetDirectoryName(dirPlantilla);
        return padre is null
            ? throw new AppUserFacingException("Falta configurar VentaDemo:CarpetaBackups (carpeta en el servidor SQL para los backups de las demos).", string.Empty)
            : Path.Combine(padre, "Demos");
    }

    private static VentaDemoDefinicion BuscarDemo(string clave)
        => VentaRubrosCatalogo.BuscarDemo(clave)
           ?? throw new AppUserFacingException("No existe esa demo.", string.Empty);

    /// <summary>Código de cliente central de la demo: "DEMO" + las primeras letras de la familia (máx. 9).</summary>
    internal static string IdClienteDe(string familia)
    {
        var letras = new string((familia ?? string.Empty).Where(char.IsLetter).ToArray()).ToUpperInvariant();
        return ("DEMO" + letras)[..Math.Min(9, 4 + letras.Length)];
    }

    internal static string LoginDe(string familia) => $"demo.{(familia ?? string.Empty).Trim().ToLowerInvariant()}";

    /// <summary>
    /// 12 caracteres: TA_USUARIOS.PASSWORD es nvarchar(40) y UsuariosPasswordCodec usa 3 dígitos por
    /// carácter, así que entran hasta 13.
    /// </summary>
    internal static string GenerarClave()
    {
        Span<char> c = stackalloc char[12];
        for (var i = 0; i < c.Length; i++)
            c[i] = AlfabetoClave[RandomNumberGenerator.GetInt32(AlfabetoClave.Length)];
        return new string(c);
    }

    /// <summary>Nombres de base que genera el sistema (AW_ + letras/números): única defensa al interpolar DDL.</summary>
    internal static string NombreSeguro(string dbName)
        => NombreBaseRegex().IsMatch(dbName ?? string.Empty) ? dbName! : throw new InvalidOperationException("Nombre de base inválido.");

    [GeneratedRegex("^[A-Za-z0-9_]{1,100}$")]
    private static partial Regex NombreBaseRegex();

    private sealed class FilaDemo
    {
        public string Familia { get; init; } = string.Empty;
        public int IdBase { get; init; }
        public string CentralLogin { get; init; } = string.Empty;
        public string RutaInicial { get; init; } = string.Empty;
        public string NegocioEjemplo { get; init; } = string.Empty;
        public bool Activo { get; init; }
        public string? BackupDorado { get; init; }
        public DateTime? BackupDoradoUtc { get; init; }
        public DateTime? UltimoResetUtc { get; init; }
        public string DbName { get; init; } = string.Empty;
    }

    private sealed class FilaBase
    {
        public int IdBase { get; init; }
        public string DbServer { get; init; } = string.Empty;
        public string DbName { get; init; } = string.Empty;
        public string DbUser { get; init; } = string.Empty;
        public string DbPassword { get; init; } = string.Empty;
    }

    private sealed class FilaDemoBase
    {
        public int IdBase { get; init; }
        public string? BackupDorado { get; init; }
        public DateTime? BackupDoradoUtc { get; init; }
        public string DbServer { get; init; } = string.Empty;
        public string DbName { get; init; } = string.Empty;
        public string DbUser { get; init; } = string.Empty;
        public string DbPassword { get; init; } = string.Empty;
    }
}
