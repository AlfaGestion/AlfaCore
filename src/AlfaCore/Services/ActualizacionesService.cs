using AlfaCore.Models;
using Microsoft.Data.SqlClient;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AlfaCore.Services;

public sealed class ActualizacionesService(
    IConfiguration configuration,
    ISessionService sessionService,
    IWebHostEnvironment env,
    IAppEventService appEvents,
    ISqlServerEngineCheckService sqlEngineCheck,
    DatabaseUpdatesRuntimeState runtimeState) : IActualizacionesService
{
    private const string ConfigGroup = "SISTEMA";
    private const string FechaUpdateKey = "FECHAUPDATE_CORE";
    private const string RutaRedKey = "ACTUALIZACIONESRUTARED";
    private const string HistoryTable = "dbo.AUX_ACTUALIZACION_HIST";
    private const string LockResourcePrefix = "ALFACORE_DB_UPDATES";

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    private string RutaLocalUpdates => Path.Combine(env.ContentRootPath, "App_Data", "updates");

    public Task<ActualizacionesSettingsDto> GetSettingsAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("Actualizaciones", "GetSettings", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            var rutaRed = await GetConfigValueAsync(cn, detailColumn, RutaRedKey, token);
            return new ActualizacionesSettingsDto
            {
                RutaRed = rutaRed
            };
        }, "No se pudo cargar la configuración de actualizaciones.", ct);

    public Task SaveSettingsAsync(ActualizacionesSettingsDto settings, CancellationToken ct = default)
        => ExecuteLoggedAsync("Actualizaciones", "SaveSettings", async token =>
        {
            ArgumentNullException.ThrowIfNull(settings);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await UpsertConfigValueAsync(cn, detailColumn, RutaRedKey, NormalizePath(settings.RutaRed), token);

            await appEvents.LogAuditAsync(
                "Actualizaciones",
                "SaveSettings",
                "TA_CONFIGURACION",
                RutaRedKey,
                "Configuración de actualizaciones actualizada.",
                new { RutaRed = NormalizePath(settings.RutaRed) },
                token);

            return true;
        }, "No se pudo guardar la ruta de actualizaciones.", ct);

    public Task<ActualizacionesDashboardDto> GetDashboardAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("Actualizaciones", "GetDashboard", async token =>
        {
            var source = ResolveSource(await GetSettingsAsync(token), validateAvailability: false);
            var scripts = GetScripts(source, requireAvailability: false);
            var activeSession = sessionService.GetActiveSession();

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await EnsureHistoryTableAsync(cn, token);

            var fechaUpdate = await GetConfigValueAsync(cn, detailColumn, FechaUpdateKey, token);
            var currentVersion = ParseVersionToken(fechaUpdate);
            var historial = await GetHistoryAsync(cn, token);
            var (aplicadosOk, primeraVersion) = await GetAplicadosOkAsync(cn, token);
            var salteados = CalcularSalteados(
                scripts,
                currentVersion is { } cv ? $"{cv.Date:yyyy-MM-dd}-{cv.Sequence:000}" : null,
                aplicadosOk,
                primeraVersion);
            var motorSql = await sqlEngineCheck.GetActiveEngineInfoAsync(token);

            return new ActualizacionesDashboardDto
            {
                FechaUpdateActual = NormalizeVersionText(currentVersion),
                RutaLocal = source.RutaLocal,
                RutaRed = source.RutaRed,
                RutaOrigenActiva = source.RutaOrigenActiva,
                RutaRedDisponible = source.RutaRedDisponible,
                UsaRutaRed = source.UsaRutaRed,
                BaseActiva = activeSession is null
                    ? "Sin base activa"
                    : $"{activeSession.Nombre} · {activeSession.Servidor} · {activeSession.BaseDatos}",
                MotorEstado = runtimeState.GetSnapshot(),
                MotorSql = motorSql,
                Scripts = scripts,
                Pendientes = currentVersion.HasValue
                    ? scripts.Where(x => CompareScriptToVersion(x, currentVersion.Value) > 0).ToArray()
                    : scripts,
                Salteados = salteados,
                Historial = historial
            };
        }, "No se pudo cargar el panel de actualizaciones.", ct);

    public Task<int> IgnorarSalteadosAsync(string? usuario, string? pc, CancellationToken ct = default)
        => ExecuteLoggedAsync("Actualizaciones", "IgnorarSalteados", async token =>
        {
            var source = ResolveSource(await GetSettingsAsync(token), validateAvailability: false);
            var scripts = GetScripts(source, requireAvailability: false);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await EnsureHistoryTableAsync(cn, token);

            var fechaUpdate = await GetConfigValueAsync(cn, detailColumn, FechaUpdateKey, token);
            var currentVersion = ParseVersionToken(fechaUpdate);
            var (aplicadosOk, primeraVersion) = await GetAplicadosOkAsync(cn, token);
            var salteados = CalcularSalteados(
                scripts,
                currentVersion is { } cv ? $"{cv.Date:yyyy-MM-dd}-{cv.Sequence:000}" : null,
                aplicadosOk,
                primeraVersion);

            var actor = NormalizeActor(usuario, Environment.UserName, 50);
            var equipo = NormalizeActor(pc, Environment.MachineName, 100);
            var version = NormalizeVersionText(currentVersion);
            foreach (var script in salteados)
                await InsertHistoryAsync(cn, script, version, version, source.RutaOrigenActiva, "IGNORADO",
                    "Script salteado marcado como ignorado: no se ejecutó en esta base.", actor, equipo, null, token);

            return salteados.Count;
        }, "No se pudieron ignorar los scripts salteados.", ct);

    /// <summary>
    /// Ejecuta a mano los scripts salteados (versión igual o anterior a la actual, nunca aplicados). No cambia
    /// FECHAUPDATE_CORE: la versión de la base no retrocede. Deja cada uno en el historial como OK y se detiene en el primer error.
    /// </summary>
    public Task<ActualizacionesRunResultDto> AplicarSalteadosAsync(string? usuario, string? pc, CancellationToken ct = default)
        => ExecuteLoggedAsync("Actualizaciones", "AplicarSalteados", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveDetailColumnAsync(cn, token);
            await EnsureHistoryTableAsync(cn, token);
            var source = ResolveSource(await GetSettingsAsync(token), validateAvailability: false);
            var lockHandle = await AcquireLockAsync(cn, token);
            try
            {
                var scripts = GetScripts(source, requireAvailability: false);
                var currentVersionText = await GetConfigValueAsync(cn, detailColumn, FechaUpdateKey, token);
                var currentVersion = ParseVersionToken(currentVersionText);
                var (aplicadosOk, primeraVersion) = await GetAplicadosOkAsync(cn, token);
                var salteados = CalcularSalteados(
                    scripts,
                    currentVersion is { } cv ? $"{cv.Date:yyyy-MM-dd}-{cv.Sequence:000}" : null,
                    aplicadosOk,
                    primeraVersion);
                var version = NormalizeVersionText(currentVersion);
                var actor = NormalizeActor(usuario, Environment.UserName, 50);
                var equipo = NormalizeActor(pc, Environment.MachineName, 100);
                var applied = new List<string>();
                if (salteados.Count == 0)
                    return new ActualizacionesRunResultDto { CantidadAplicada = 0, VersionAnterior = version, VersionFinal = version, RutaOrigen = source.RutaOrigenActiva, SinCambios = true };

                var legacyGuard = await LegacyTablesUpdateGuard.BeginAsync(cn, token);
                try
                {
                    foreach (var script in salteados.OrderBy(s => s.VersionKey, StringComparer.Ordinal))
                    {
                        try
                        {
                            var sql = await File.ReadAllTextAsync(script.RutaCompleta, token);
                            foreach (var batch in SplitSqlBatches(sql))
                            {
                                if (string.IsNullOrWhiteSpace(batch)) continue;
                                await using var cmd = new SqlCommand(LegacyTablesUpdateGuard.Rewrite(batch), cn) { CommandTimeout = 1200 };
                                await cmd.ExecuteNonQueryAsync(token);
                            }
                            await InsertHistoryAsync(cn, script, version, version, source.RutaOrigenActiva, "OK",
                                "Script salteado aplicado a mano desde el panel (no cambia la versión de la base).", actor, equipo, null, token);
                            applied.Add(script.Archivo);
                        }
                        catch (Exception ex)
                        {
                            await InsertHistoryAsync(cn, script, version, version, source.RutaOrigenActiva, "ERROR",
                                "La aplicación manual del script salteado falló.", actor, equipo, ex.ToString(), token);
                            var incidentId = await appEvents.LogErrorAsync("Actualizaciones", "AplicarSalteados", ex,
                                $"No se pudo aplicar el script salteado {script.Archivo}.", new { script.Archivo }, AppEventSeverity.Error, token);
                            throw new AppUserFacingException($"No se pudo aplicar {script.Archivo}. Revisá el historial del módulo.", incidentId, ex);
                        }
                    }
                }
                finally
                {
                    await RestoreLegacyTablesAsync(legacyGuard, applied);
                }
                return new ActualizacionesRunResultDto { CantidadAplicada = applied.Count, VersionAnterior = version, VersionFinal = version, RutaOrigen = source.RutaOrigenActiva, SinCambios = false, ScriptsAplicados = applied };
            }
            finally
            {
                await ReleaseLockAsync(cn, lockHandle, token);
            }
        }, "No se pudieron aplicar los scripts salteados.", ct);

    public Task<ActualizacionesRunResultDto> ExecutePendingAsync(ActualizacionesRunRequest request, CancellationToken ct = default)
        => ExecuteLoggedAsync("Actualizaciones", "ExecutePending", async token =>
        {
            ArgumentNullException.ThrowIfNull(request);
            var activeSession = sessionService.GetActiveSession();
            runtimeState.MarkStarted(activeSession, request);

            try
            {
                await using var cn = new SqlConnection(ConnectionString);
                await cn.OpenAsync(token);
                var detailColumn = await ResolveDetailColumnAsync(cn, token);
                await EnsureHistoryTableAsync(cn, token);

                var settings = await GetSettingsAsync(token);
                var source = ResolveSource(settings, validateAvailability: !request.ForzarRutaLocal, request.ForzarRutaLocal);
                var lockHandle = await AcquireLockAsync(cn, token);

                try
                {
                var scripts = GetScripts(source, requireAvailability: true);
                var currentVersionText = await GetConfigValueAsync(cn, detailColumn, FechaUpdateKey, token);
                var currentVersion = ParseVersionToken(currentVersionText);
                var pending = currentVersion.HasValue
                    ? scripts.Where(x => CompareScriptToVersion(x, currentVersion.Value) > 0).ToList()
                    : scripts.ToList();

                if (pending.Count == 0)
                {
                    var noChanges = new ActualizacionesRunResultDto
                    {
                        CantidadAplicada = 0,
                        VersionAnterior = NormalizeVersionText(currentVersion),
                        VersionFinal = NormalizeVersionText(currentVersion),
                        RutaOrigen = source.RutaOrigenActiva,
                        SinCambios = true
                    };
                    runtimeState.MarkCompleted(activeSession, request, noChanges);
                    return noChanges;
                }

                var applied = new List<string>();
                var versionAnterior = NormalizeVersionText(currentVersion);
                var actor = NormalizeActor(request.UsuarioAccion, Environment.UserName, 50);
                var pc = NormalizeActor(request.PcAccion, Environment.MachineName, 100);

                // El menu y los permisos del legacy (TA_MENU / TA_TAREAS) no los toca ningun script: los scripts
                // trabajan sobre copias (ALFACORE_SANDBOX_TA_*) y AlfaCore nunca escribe las reales (ver LegacyTablesUpdateGuard).
                // Las copias duran toda la tanda: algunos scripts leen filas que creo uno anterior.
                var legacyGuard = await LegacyTablesUpdateGuard.BeginAsync(cn, token);
                try
                {
                foreach (var script in pending)
                {
                    try
                    {
                        var sql = await File.ReadAllTextAsync(script.RutaCompleta, token);
                        foreach (var batch in SplitSqlBatches(sql))
                        {
                            if (string.IsNullOrWhiteSpace(batch))
                                continue;

                            await using var cmd = new SqlCommand(LegacyTablesUpdateGuard.Rewrite(batch), cn)
                            {
                                CommandTimeout = 1200
                            };
                            await cmd.ExecuteNonQueryAsync(token);
                        }

                        await UpsertConfigValueAsync(cn, detailColumn, FechaUpdateKey, script.VersionKey, token);
                        await InsertHistoryAsync(cn, script, versionAnterior, script.VersionKey, source.RutaOrigenActiva, "OK",
                            "Actualización aplicada correctamente.", actor, pc, null, token);

                        // El log de auditoría es informativo: si falla (p.ej. permisos del archivo de
                        // diagnóstico), no debe hacer pasar por "ERROR" una actualización que ya se
                        // aplicó y ya quedó registrada como OK arriba.
                        try
                        {
                            await appEvents.LogAuditAsync(
                                "Actualizaciones",
                                "ApplyScript",
                                HistoryTable,
                                script.Archivo,
                                "Actualización SQL aplicada.",
                                new
                                {
                                    script.Archivo,
                                    VersionAnterior = versionAnterior,
                                    VersionNueva = script.VersionKey,
                                    RutaOrigen = source.RutaOrigenActiva
                                },
                                token);
                        }
                        catch
                        {
                            // Ignorado a propósito: ver comentario arriba.
                        }

                        versionAnterior = script.VersionKey;
                        applied.Add(script.Archivo);
                    }
                    catch (Exception ex)
                    {
                        await InsertHistoryAsync(cn, script, versionAnterior, script.VersionKey, source.RutaOrigenActiva, "ERROR",
                            "La actualización falló y quedó registrada para revisión.", actor, pc, ex.ToString(), token);

                        var incidentId = await appEvents.LogErrorAsync(
                            "Actualizaciones",
                            "ApplyScript",
                            ex,
                            $"No se pudo aplicar la actualización {script.Archivo}.",
                            new
                            {
                                script.Archivo,
                                script.RutaCompleta,
                                VersionAnterior = versionAnterior,
                                VersionObjetivo = script.VersionKey
                            },
                            AppEventSeverity.Error,
                            token);

                        throw new AppUserFacingException(
                            $"No se pudo aplicar la actualización {script.Archivo}. Revisá el historial del módulo.",
                            incidentId,
                            ex);
                    }
                }

                }
                finally
                {
                    await RestoreLegacyTablesAsync(legacyGuard, applied);
                }

                var completed = new ActualizacionesRunResultDto
                {
                    CantidadAplicada = applied.Count,
                    VersionAnterior = currentVersionText,
                    VersionFinal = versionAnterior,
                    RutaOrigen = source.RutaOrigenActiva,
                    SinCambios = false,
                    ScriptsAplicados = applied
                };
                runtimeState.MarkCompleted(activeSession, request, completed);
                return completed;
                }
                finally
                {
                    await ReleaseLockAsync(cn, lockHandle, token);
                }
            }
            catch (Exception ex)
            {
                runtimeState.MarkFailed(activeSession, request, ex);
                throw;
            }
        }, "No se pudieron aplicar las actualizaciones pendientes.", ct);

    private UpdateSource ResolveSource(ActualizacionesSettingsDto settings, bool validateAvailability, bool forceLocal = false)
    {
        var rutaLocal = RutaLocalUpdates;
        var rutaRed = NormalizePath(settings.RutaRed);
        var rutaRedDisponible = !string.IsNullOrWhiteSpace(rutaRed) && Directory.Exists(rutaRed);

        if (!Directory.Exists(rutaLocal))
            Directory.CreateDirectory(rutaLocal);

        if (!forceLocal && rutaRedDisponible)
        {
            return new UpdateSource
            {
                RutaLocal = rutaLocal,
                RutaRed = rutaRed,
                RutaRedDisponible = true,
                UsaRutaRed = true,
                RutaOrigenActiva = rutaRed
            };
        }

        if (validateAvailability && !forceLocal && !string.IsNullOrWhiteSpace(rutaRed) && !rutaRedDisponible)
            throw new InvalidOperationException("La ruta de red configurada para actualizaciones no está disponible.");

        return new UpdateSource
        {
            RutaLocal = rutaLocal,
            RutaRed = rutaRed,
            RutaRedDisponible = rutaRedDisponible,
            UsaRutaRed = false,
            RutaOrigenActiva = rutaLocal
        };
    }

    /// <summary>
    /// Scripts renombrados (nombre viejo → nombre nuevo, mismo SQL). Lo usan GetScripts, la detección de
    /// salteados y ActualizacionesScriptsTests (un número de versión no se reusa salvo por estos renombres).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> ScriptsRenombrados = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // Colisiones de versiones publicadas en paralelo: se conservan aliases y SQL idéntico.
        // 2026-12-02: el 001 lo usó también soporte_partes_horas_origen; los del POS pasaron a 091/092 sin haberse aplicado en ninguna base.
        // 2026-12-14: el 2026-12-11-003 de la burbuja de ayuda chocaba con stock_reposicion_config; nunca salió de la rama de prueba.
        // 2026-12-15/16: la rama principal usó 040, 041 y 16-001 en paralelo; la burbuja pasa a 2026-12-16-090 (no se aplicó en ninguna base real).
        // 2026-12-26: el 001 lo usó también logistica_guia_carga_menu_web, que lo conserva.
        ["2026-12-26-001__ventas_carga_bultos_config.sql"] = "2026-12-26-002__ventas_carga_bultos_config.sql",
        ["2026-12-11-003__ayuda_asistente_burbuja_config.sql"] = "2026-12-16-090__ayuda_asistente_burbuja_config.sql",
        ["2026-12-14-001__ayuda_asistente_burbuja_config.sql"] = "2026-12-16-090__ayuda_asistente_burbuja_config.sql",
        ["2026-12-15-041__ayuda_asistente_burbuja_config.sql"] = "2026-12-16-090__ayuda_asistente_burbuja_config.sql",
        ["2026-12-15-090__ayuda_asistente_burbuja_config.sql"] = "2026-12-16-090__ayuda_asistente_burbuja_config.sql",
        ["2026-12-02-001__ventas_pos_claves_autorizacion.sql"] = "2026-12-02-091__ventas_pos_claves_autorizacion.sql",
        ["2026-12-02-002__ventas_pos_comprobantes_nota_credito_tareas.sql"] = "2026-12-02-092__ventas_pos_comprobantes_nota_credito_tareas.sql",
        ["2026-11-03-010__compras_recepcion_registrada.sql"] = "2026-11-03-019__compras_recepcion_registrada.sql",
        ["2026-11-03-004__compras_recepcion_registrada.sql"] = "2026-11-03-019__compras_recepcion_registrada.sql",
        ["2026-11-03-007__compras_borradores_anulacion.sql"] = "2026-11-03-015__compras_borradores_anulacion.sql",
        ["2026-11-03-008__ventas_libro_iva_menu_web.sql"] = "2026-11-03-005__ventas_libro_iva_menu_web.sql",
        ["2026-11-03-009__compras_libro_iva_menu_web.sql"] = "2026-11-03-006__compras_libro_iva_menu_web.sql",
        ["2026-11-03-002__compras_carga_servicios_menu_web.sql"] = "2026-11-03-020__compras_carga_servicios_menu_web.sql",
        ["2026-11-03-003__compras_registro_operaciones.sql"] = "2026-11-03-021__compras_registro_operaciones.sql",
        ["2026-11-03-011__compras_borradores_anulacion.sql"] = "2026-11-03-015__compras_borradores_anulacion.sql",
        ["2026-11-03-012__ventas_libro_iva_menu_web.sql"] = "2026-11-03-005__ventas_libro_iva_menu_web.sql",
        ["2026-11-03-013__compras_libro_iva_menu_web.sql"] = "2026-11-03-006__compras_libro_iva_menu_web.sql",
        ["2026-11-03-016__ventas_libro_iva_menu_web.sql"] = "2026-11-03-005__ventas_libro_iva_menu_web.sql",
        ["2026-11-03-018__compras_libro_iva_menu_web.sql"] = "2026-11-03-006__compras_libro_iva_menu_web.sql",
        ["2026-11-03-014__compras_recepcion_registrada.sql"] = "2026-11-03-019__compras_recepcion_registrada.sql",
        ["2026-11-03-005__compras_carga_servicios_menu_web.sql"] = "2026-11-03-020__compras_carga_servicios_menu_web.sql",
        ["2026-11-03-006__compras_registro_operaciones.sql"] = "2026-11-03-021__compras_registro_operaciones.sql",
        ["2026-11-24-001__ventas_pos_mesas_formato.sql"] = "2026-11-24-004__ventas_pos_mesas_formato.sql",
        ["2026-11-26-012__archivos_tabla_comprobantes_menu_web.sql"] = "2026-11-26-020__archivos_tabla_comprobantes_menu_web.sql",
        ["2026-11-26-004__ventas_pos_salon_predeterminado.sql"] = "2026-11-26-021__ventas_pos_salon_predeterminado.sql",
        ["2026-11-16-001__ventas_pos_puntoventa_rubros_lista.sql"] = "2026-11-16-002__ventas_pos_puntoventa_rubros_lista.sql",
        ["2026-11-17-001__ventas_pos_turno_transferencia.sql"] = "2026-11-18-080__ventas_pos_turno_transferencia.sql",
        ["2026-11-17-052__conversaciones_bot_alta_clientes.sql"] = "2026-11-17-053__conversaciones_bot_alta_clientes.sql",

        ["2026-10-30-001__caja_tarjetas_anular_importacion.sql"] = "2026-10-30-004__caja_tarjetas_anular_importacion.sql",
        ["2026-10-30-001__caja_conciliaciones_asistidas_ia_menu_web.sql"] = "2026-10-30-003__caja_conciliaciones_asistidas_ia_menu_web.sql",
        ["2026-10-22-002__caja_conciliacion_asientos.sql"] = "2026-10-25-001__caja_conciliacion_asientos.sql",
        ["2026-10-19-001__conversaciones_encuestas_satisfaccion.sql"] = "2026-10-20-004__conversaciones_encuestas_satisfaccion.sql",
        ["2026-10-15-001__ventas_carga_directa_operaciones.sql"] = "2026-10-15-007__ventas_carga_directa_operaciones.sql",
        ["2026-10-15-002__ventas_tipos_carga_directa.sql"] = "2026-10-15-008__ventas_tipos_carga_directa.sql",
        ["2026-10-15-003__ventas_reporte_ventas_menu_web.sql"] = "2026-10-15-009__ventas_reporte_ventas_menu_web.sql",
        ["2026-10-15-004__ventas_carga_directa_operaciones.sql"] = "2026-10-15-007__ventas_carga_directa_operaciones.sql",
        ["2026-10-15-005__ventas_tipos_carga_directa.sql"] = "2026-10-15-008__ventas_tipos_carga_directa.sql",
        ["2026-10-15-006__ventas_reporte_ventas_menu_web.sql"] = "2026-10-15-009__ventas_reporte_ventas_menu_web.sql",
        // 2026-11-03: dos sesiones usaron 002/003 el mismo día; los libros de IVA pasaron a 005/006.
        ["2026-11-03-002__ventas_libro_iva_menu_web.sql"] = "2026-11-03-005__ventas_libro_iva_menu_web.sql",
        ["2026-11-03-003__compras_libro_iva_menu_web.sql"] = "2026-11-03-006__compras_libro_iva_menu_web.sql",
        // 2026-11-26: la 003 la usó también archivos_tabla_comprobantes_menu_web (aplicado en ALFANET desde una copia
        // local) y el historial de la ayuda no corría nunca ahí; pasó a 010.
        ["2026-11-26-003__ayuda_ia_historial.sql"] = "2026-11-26-010__ayuda_ia_historial.sql",
        // Ese mismo día otros dos scripts usaron la 003; las bases que ya pasaron la 003 no los corrían nunca.
        ["2026-11-26-003__ventas_pos_catalogo_top.sql"] = "2026-11-26-011__ventas_pos_catalogo_top.sql",
        // Aplicado en ALFANET desde una copia local con la 003; se publicó como 020 (rama feature/mcp-dir-consulta-ia).
        ["2026-11-26-003__archivos_tabla_comprobantes_menu_web.sql"] = "2026-11-26-020__archivos_tabla_comprobantes_menu_web.sql",
        // 2026-12-01: el maestro de vendedores se publicó con la 001, que ya usaba ventas_facturacion_automatica_config; pasó a 003.
        ["2026-12-01-001__archivos_vendedores_menu_web.sql"] = "2026-12-01-003__archivos_vendedores_menu_web.sql",
        // 2026-12-29: la 001 ya la usó en producción interfaces_costos_importar_menu_web; las plantillas iniciales pasaron a 002.
        ["2026-12-29-001__conversaciones_plantillas_iniciales.sql"] = "2026-12-29-002__conversaciones_plantillas_iniciales.sql",
    };

    /// <summary>
    /// Scripts "salteados" (2026-10-27): el motor sólo corre versiones MAYORES a FECHAUPDATE_CORE, así que un
    /// script con versión menor o igual que nunca se aplicó OK en esta base no corre nunca, sin aviso. Pasa
    /// cuando se reusa un número de versión que la base ya aplicó con otro archivo, o cuando se sube un script
    /// con fecha atrasada. Sólo se miran versiones desde la primera registrada en el historial (antes no hay
    /// datos para saber) y un renombre cuenta como aplicado si se aplicó con el nombre viejo.
    /// </summary>
    internal static IReadOnlyList<ActualizacionScriptDto> CalcularSalteados(
        IReadOnlyList<ActualizacionScriptDto> scripts, string? versionActual, IReadOnlyCollection<string> aplicadosOk, string? primeraVersionHistorial)
    {
        if (string.IsNullOrWhiteSpace(versionActual) || string.IsNullOrWhiteSpace(primeraVersionHistorial))
            return [];

        var aplicados = new HashSet<string>(aplicadosOk, StringComparer.OrdinalIgnoreCase);
        foreach (var (viejo, nuevo) in ScriptsRenombrados)
            if (aplicados.Contains(viejo))
                aplicados.Add(nuevo);

        return scripts
            .Where(s => string.CompareOrdinal(s.VersionKey, versionActual.Trim()) <= 0
                        && string.CompareOrdinal(s.VersionKey, primeraVersionHistorial.Trim()) >= 0
                        && !aplicados.Contains(s.Archivo))
            .ToArray();
    }

    private static async Task<(IReadOnlyCollection<string> Aplicados, string? PrimeraVersion)> GetAplicadosOkAsync(SqlConnection cn, CancellationToken ct)
    {
        var aplicados = new List<string>();
        await using (var cmd = new SqlCommand("SELECT DISTINCT ISNULL(ScriptArchivo, '') FROM dbo.AUX_ACTUALIZACION_HIST WHERE Resultado IN ('OK', 'IGNORADO');", cn))
        await using (var rd = await cmd.ExecuteReaderAsync(ct))
            while (await rd.ReadAsync(ct))
                aplicados.Add(rd.GetString(0));

        await using var cmdMin = new SqlCommand(
            "SELECT MIN(VersionNueva) FROM dbo.AUX_ACTUALIZACION_HIST WHERE Resultado = 'OK' AND VersionNueva LIKE '[12][0-9][0-9][0-9]-[01][0-9]-[0-3][0-9]-[0-9][0-9][0-9]';", cn);
        var primera = await cmdMin.ExecuteScalarAsync(ct) as string;
        return (aplicados, primera);
    }

    private static IReadOnlyList<ActualizacionScriptDto> GetScripts(UpdateSource source, bool requireAvailability)
    {
        var basePath = source.RutaOrigenActiva;

        if (requireAvailability && !Directory.Exists(basePath))
            throw new InvalidOperationException($"No existe la carpeta de actualizaciones: {basePath}");

        if (!Directory.Exists(basePath))
            return [];

        var files = Directory
            .GetFiles(basePath, "*.sql", SearchOption.TopDirectoryOnly)
            .Select(static path => TryParseScript(path, out var script) ? script : null)
            .Where(static script => script is not null)
            .Select(static script => script!)
            .OrderBy(x => x.FechaVersion)
            .ThenBy(x => x.Correlativo)
            .ThenBy(x => x.Archivo, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Publicaciones incrementales pueden conservar el nombre anterior de estos scripts.
        // Solo se omite el alias viejo si la copia nueva tiene exactamente el mismo SQL.
        var aliases = ScriptsRenombrados;
        files = files.Where(file => !aliases.TryGetValue(file.Archivo,out var nuevo) ||
            !files.Any(other => other.Archivo.Equals(nuevo,StringComparison.OrdinalIgnoreCase) &&
                File.ReadAllText(file.RutaCompleta).Replace("\r\n","\n").Trim() == File.ReadAllText(other.RutaCompleta).Replace("\r\n","\n").Trim())).ToArray();

        var duplicates = files
            .GroupBy(x => x.VersionKey, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ",g.Select(x => x.Archivo))}")
            .ToArray();

        if (duplicates.Length > 0)
            throw new VersionDuplicadaException($"Hay más de un script para la misma versión: {string.Join(", ", duplicates)}.");

        return files;
    }

    private static ActualizacionScriptDto ParseScript(string path)
    {
        var fileName = Path.GetFileName(path);
        var match = Regex.Match(fileName, @"^(?<date>\d{4}-\d{2}-\d{2})-(?<seq>\d{3})__(?<desc>.+)\.sql$", RegexOptions.IgnoreCase);
        if (!match.Success)
            throw new InvalidOperationException($"El archivo {fileName} no cumple el formato AAAA-MM-DD-NNN__descripcion.sql.");

        var versionDate = DateTime.ParseExact(match.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var sequence = int.Parse(match.Groups["seq"].Value, CultureInfo.InvariantCulture);
        var description = match.Groups["desc"].Value.Replace('_', ' ').Trim();

        return new ActualizacionScriptDto
        {
            VersionKey = $"{match.Groups["date"].Value}-{match.Groups["seq"].Value}",
            FechaVersion = versionDate,
            Correlativo = sequence,
            Archivo = fileName,
            Descripcion = description,
            RutaCompleta = path
        };
    }

    private static bool TryParseScript(string path, out ActualizacionScriptDto? script)
    {
        var fileName = Path.GetFileName(path);
        var match = Regex.Match(fileName, @"^(?<date>\d{4}-\d{2}-\d{2})-(?<seq>\d{3})__(?<desc>.+)\.sql$", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            script = null;
            return false;
        }

        script = ParseScript(path);
        return true;
    }

    private static IEnumerable<string> SplitSqlBatches(string sql)
    {
        return Regex.Split(sql, @"^\s*GO\s*($|\-\-.*$)", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Where((_, index) => index % 2 == 0)
            .Select(static part => part.Trim())
            .Where(static part => !string.IsNullOrWhiteSpace(part));
    }

    private static ScriptVersion? ParseVersionToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        var versionMatch = Regex.Match(trimmed, @"^(?<date>\d{4}-\d{2}-\d{2})-(?<seq>\d{3})$", RegexOptions.IgnoreCase);
        if (versionMatch.Success)
        {
            return new ScriptVersion(
                DateTime.ParseExact(versionMatch.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                int.Parse(versionMatch.Groups["seq"].Value, CultureInfo.InvariantCulture),
                trimmed);
        }

        if (DateTime.TryParseExact(trimmed, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
            return new ScriptVersion(exact.Date, 999, trimmed);

        if (DateTime.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var isoDate))
            return new ScriptVersion(isoDate.Date, 999, trimmed);

        if (DateTime.TryParse(trimmed, CultureInfo.GetCultureInfo("es-AR"), DateTimeStyles.None, out var parsed))
            return new ScriptVersion(parsed.Date, 999, trimmed);

        return null;
    }

    private static string NormalizeVersionText(ScriptVersion? version)
        => version?.RawValue ?? "Sin versión aplicada";

    private static int CompareScriptToVersion(ActualizacionScriptDto script, ScriptVersion current)
    {
        var byDate = DateTime.Compare(script.FechaVersion.Date, current.Date.Date);
        if (byDate != 0)
            return byDate;

        return script.Correlativo.CompareTo(current.Sequence);
    }

    private static string NormalizePath(string? path)
        => string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim();

    private static string NormalizeActor(string? value, string fallback, int maxLength)
    {
        var source = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return source.Length <= maxLength ? source : source[..maxLength];
    }

    /// <summary>
    /// Pasa a ALFACORE_TAREAS_WEB los permisos de la copia de TA_TAREAS y borra las copias. Corre aunque la tanda
    /// haya fallado o se haya cancelado (por eso no usa el token del pedido).
    /// </summary>
    private async Task RestoreLegacyTablesAsync(LegacyTablesUpdateGuard guard, IReadOnlyList<string> applied)
    {
        try
        {
            var resumen = await guard.RestoreAsync(CancellationToken.None);
            if (!string.IsNullOrEmpty(resumen))
            {
                try
                {
                    await appEvents.LogAuditAsync(
                        "Actualizaciones",
                        "ProtegerLegacy",
                        "TA_MENU",
                        string.Join(",", applied),
                        resumen,
                        new { Scripts = applied },
                        CancellationToken.None);
                }
                catch
                {
                    // informativo
                }
            }
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync(
                "Actualizaciones",
                "ProtegerLegacy",
                ex,
                "No se pudieron cerrar las copias de TA_MENU / TA_TAREAS despues de las actualizaciones.",
                new { Scripts = applied },
                AppEventSeverity.Error,
                CancellationToken.None);
        }
        finally
        {
            await guard.EndAsync(CancellationToken.None);
        }
    }

    private async Task<string> AcquireLockAsync(SqlConnection cn, CancellationToken ct)
    {
        var activeSession = sessionService.GetActiveSession();
        var resource = $"{LockResourcePrefix}:{activeSession?.Servidor}:{activeSession?.BaseDatos}".ToUpperInvariant();

        const string sql = """
            DECLARE @result int;
            EXEC @result = sp_getapplock
                @Resource = @Resource,
                @LockMode = 'Exclusive',
                @LockOwner = 'Session',
                @LockTimeout = 10000;
            SELECT @result;
            """;

        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@Resource", resource);
        var result = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        if (result < 0)
            throw new InvalidOperationException("Otra instancia ya está aplicando actualizaciones sobre esta base. Intentá nuevamente en unos segundos.");

        return resource;
    }

    private static async Task ReleaseLockAsync(SqlConnection cn, string resource, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(resource))
            return;

        const string sql = """
            EXEC sp_releaseapplock
                @Resource = @Resource,
                @LockOwner = 'Session';
            """;

        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@Resource", resource);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string> ResolveDetailColumnAsync(SqlConnection cn, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (1) name
            FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
              AND LOWER(name) IN (N'valoraux', N'valor_aux')
            ORDER BY name
            """;

        await using var cmd = new SqlCommand(sql, cn);
        var result = await cmd.ExecuteScalarAsync(ct);
        var column = Convert.ToString(result) ?? string.Empty;
        return string.IsNullOrWhiteSpace(column) ? "DESCRIPCION" : column;
    }

    private static async Task EnsureHistoryTableAsync(SqlConnection cn, CancellationToken ct)
    {
        const string sql = """
            IF OBJECT_ID(N'dbo.AUX_ACTUALIZACION_HIST', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.AUX_ACTUALIZACION_HIST
                (
                    IdActualizacionHist int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    FechaHora datetime NOT NULL CONSTRAINT DF_AUX_ACTUALIZACION_HIST_FechaHora DEFAULT (GETDATE()),
                    VersionAnterior nvarchar(20) NOT NULL,
                    VersionNueva nvarchar(20) NOT NULL,
                    ScriptArchivo nvarchar(260) NOT NULL,
                    RutaOrigen nvarchar(260) NOT NULL,
                    Resultado nvarchar(20) NOT NULL,
                    Observacion nvarchar(500) NOT NULL,
                    Usuario nvarchar(50) NOT NULL,
                    Pc nvarchar(100) NOT NULL,
                    ErrorDetalle nvarchar(max) NULL
                );

                CREATE INDEX IX_AUX_ACTUALIZACION_HIST_FechaHora
                    ON dbo.AUX_ACTUALIZACION_HIST (FechaHora DESC);
            END
            """;

        await using var cmd = new SqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string> GetConfigValueAsync(SqlConnection cn, string detailColumn, string key, CancellationToken ct)
    {
        var sql = $"""
            SELECT TOP (1)
                ISNULL(VALOR, ''),
                ISNULL({detailColumn}, '')
            FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave
            """;

        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@Clave", key.ToUpperInvariant());
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct))
            return string.Empty;

        var valor = GetString(rd, 0);
        var aux = GetString(rd, 1);
        return ResolveStoredValue(valor, aux);
    }

    private static async Task UpsertConfigValueAsync(SqlConnection cn, string detailColumn, string key, string value, CancellationToken ct)
    {
        var stored = SplitStoredValue(value);
        var sql = $"""
            UPDATE dbo.TA_CONFIGURACION
            SET
                VALOR = @Valor,
                {detailColumn} = @ValorAux,
                GRUPO = @Grupo
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @ClaveNormalizada;

            IF @@ROWCOUNT = 0
            BEGIN
                INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO)
                VALUES (@Clave, @Valor, @ValorAux, @Grupo);
            END;
            """;

        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@ClaveNormalizada", key.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@Clave", key);
        cmd.Parameters.AddWithValue("@Valor", DbNullable(stored.Value));
        cmd.Parameters.AddWithValue("@ValorAux", DbNullable(stored.AuxValue));
        cmd.Parameters.AddWithValue("@Grupo", ConfigGroup);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertHistoryAsync(
        SqlConnection cn,
        ActualizacionScriptDto script,
        string versionAnterior,
        string versionNueva,
        string rutaOrigen,
        string resultado,
        string observacion,
        string usuario,
        string pc,
        string? errorDetalle,
        CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.AUX_ACTUALIZACION_HIST
            (
                VersionAnterior,
                VersionNueva,
                ScriptArchivo,
                RutaOrigen,
                Resultado,
                Observacion,
                Usuario,
                Pc,
                ErrorDetalle
            )
            VALUES
            (
                @VersionAnterior,
                @VersionNueva,
                @ScriptArchivo,
                @RutaOrigen,
                @Resultado,
                @Observacion,
                @Usuario,
                @Pc,
                @ErrorDetalle
            )
            """;

        await using var cmd = new SqlCommand(sql, cn);
        cmd.Parameters.AddWithValue("@VersionAnterior", versionAnterior);
        cmd.Parameters.AddWithValue("@VersionNueva", versionNueva);
        cmd.Parameters.AddWithValue("@ScriptArchivo", script.Archivo);
        cmd.Parameters.AddWithValue("@RutaOrigen", rutaOrigen);
        cmd.Parameters.AddWithValue("@Resultado", resultado);
        cmd.Parameters.AddWithValue("@Observacion", observacion);
        cmd.Parameters.AddWithValue("@Usuario", usuario);
        cmd.Parameters.AddWithValue("@Pc", pc);
        cmd.Parameters.AddWithValue("@ErrorDetalle", DbNullable(errorDetalle));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<IReadOnlyList<ActualizacionHistorialDto>> GetHistoryAsync(SqlConnection cn, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (100)
                IdActualizacionHist,
                FechaHora,
                ISNULL(VersionAnterior, ''),
                ISNULL(VersionNueva, ''),
                ISNULL(ScriptArchivo, ''),
                ISNULL(RutaOrigen, ''),
                ISNULL(Resultado, ''),
                ISNULL(Observacion, ''),
                ISNULL(Usuario, ''),
                ISNULL(Pc, ''),
                ISNULL(ErrorDetalle, '')
            FROM dbo.AUX_ACTUALIZACION_HIST
            ORDER BY FechaHora DESC, IdActualizacionHist DESC
            """;

        var items = new List<ActualizacionHistorialDto>();
        await using var cmd = new SqlCommand(sql, cn);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            items.Add(new ActualizacionHistorialDto
            {
                IdActualizacionHist = GetInt(rd, 0),
                FechaHora = rd.GetDateTime(1),
                VersionAnterior = GetString(rd, 2),
                VersionNueva = GetString(rd, 3),
                ScriptArchivo = GetString(rd, 4),
                RutaOrigen = GetString(rd, 5),
                Resultado = GetString(rd, 6),
                Observacion = GetString(rd, 7),
                Usuario = GetString(rd, 8),
                Pc = GetString(rd, 9),
                ErrorDetalle = GetString(rd, 10)
            });
        }

        return items;
    }

    private static string ResolveStoredValue(string value, string auxValue)
        => !string.IsNullOrWhiteSpace(value) ? value.Trim() : auxValue.Trim();

    private static (string Value, string AuxValue) SplitStoredValue(string value)
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length <= 150)
            return (normalized, string.Empty);

        return (string.Empty, normalized);
    }

    private static object DbNullable(string? value)
        => string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private static string GetString(SqlDataReader rd, int index)
        => rd.IsDBNull(index) ? string.Empty : Convert.ToString(rd.GetValue(index)) ?? string.Empty;

    private static int GetInt(SqlDataReader rd, int index)
        => rd.IsDBNull(index) ? 0 : Convert.ToInt32(rd.GetValue(index));

    private async Task<T> ExecuteLoggedAsync<T>(
        string module,
        string action,
        Func<CancellationToken, Task<T>> operation,
        string userMessage,
        CancellationToken ct)
    {
        try
        {
            return await operation(ct);
        }
        catch (SqlException ex) when (ex.Number == 208)
        {
            var incidentId = await appEvents.LogErrorAsync(module, action, ex, userMessage, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException("La base activa no tiene completo el esquema esperado para el módulo de actualizaciones.", incidentId, ex);
        }
        catch (VersionDuplicadaException ex)
        {
            var incidentId = await appEvents.LogErrorAsync(module,action,ex,userMessage,null,AppEventSeverity.Error,ct);
            throw new AppUserFacingException(ex.Message,incidentId,ex);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var incidentId = await appEvents.LogErrorAsync(module, action, ex, userMessage, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(userMessage, incidentId, ex);
        }
    }

    private sealed class VersionDuplicadaException(string message) : InvalidOperationException(message);

    private sealed class UpdateSource
    {
        public string RutaLocal { get; init; } = string.Empty;
        public string RutaRed { get; init; } = string.Empty;
        public string RutaOrigenActiva { get; init; } = string.Empty;
        public bool RutaRedDisponible { get; init; }
        public bool UsaRutaRed { get; init; }
    }

    private readonly record struct ScriptVersion(DateTime Date, int Sequence, string RawValue);
}
