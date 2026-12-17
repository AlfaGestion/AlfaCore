using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Job de los recordatorios de Alfi (2026-12-17). Cada minuto manda la notificación de los recordatorios cuya hora llegó.
/// En SaaS recorre solo las bases con el Asistente IA habilitado (ALFA_CENTRAL.MCP_BASE), que son las únicas donde Alfi
/// puede crearlos; en una instalación local corre sobre la base configurada. Mismo patrón que ConversacionesProgramados.
/// </summary>
public sealed class RecordatoriosHostedService(
    IServiceProvider services,
    IConfiguration configuration,
    IAppModeService appMode,
    ILogger<RecordatoriosHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EjecutarCicloAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error en el job de recordatorios de Alfi.");
            }

            try { await Task.Delay(Intervalo, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task EjecutarCicloAsync(CancellationToken ct)
    {
        var central = configuration.GetConnectionString("AlfaCentral");
        if (!appMode.IsSaaSMode || string.IsNullOrWhiteSpace(central))
        {
            using var scope = services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IRecordatoriosService>().ProcesarVencidosAsync(ct);
            return;
        }

        using (var assignmentScope = services.CreateScope())
        {
            if (!await assignmentScope.ServiceProvider.GetRequiredService<IWorkerAssignmentService>().DebeEjecutarWorkersAsync(ct))
                return;
        }

        foreach (var b in await BasesAsync(central, ct))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var scope = services.CreateScope();
                scope.ServiceProvider.GetRequiredService<ISessionService>().SetWebhookOverride(new SessionDto
                {
                    BaseId = b.IdBase,
                    Nombre = b.Nombre,
                    Servidor = b.DbServer,
                    BaseDatos = b.DbName,
                    Usuario = b.DbUser,
                    Password = b.DbPassword,
                    TrustServerCertificate = true
                });
                var n = await scope.ServiceProvider.GetRequiredService<IRecordatoriosService>().ProcesarVencidosAsync(ct);
                if (n > 0) logger.LogInformation("Recordatorios: {Cantidad} avisado(s) en base {Base}.", n, b.Nombre);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Los recordatorios fallaron en la base {Base}.", b.Nombre);
            }
        }
    }

    private static async Task<IReadOnlyList<BaseCentralDto>> BasesAsync(string central, CancellationToken ct)
    {
        await using var cn = new SqlConnection(central);
        await cn.OpenAsync(ct);
        return (await cn.QueryAsync<BaseCentralDto>(new CommandDefinition("""
            IF OBJECT_ID(N'dbo.MCP_BASE', N'U') IS NOT NULL
                SELECT b.id AS IdBase, b.idcliente AS IdCliente, ISNULL(b.nombre, '') AS Nombre,
                       ISNULL(b.dbserver, '') AS DbServer, ISNULL(b.dbname, '') AS DbName,
                       ISNULL(b.dbuser, '') AS DbUser, ISNULL(b.dbpassword, '') AS DbPassword
                FROM dbo.MCP_BASE mb JOIN dbo.bases b ON b.id = mb.IdBase
                WHERE mb.Habilitada = 1
                ORDER BY b.id;
            """, cancellationToken: ct))).AsList();
    }
}
