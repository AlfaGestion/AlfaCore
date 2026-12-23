using AlfaCore.Compartido;

namespace AlfaCore.Services;

/// <summary>
/// Al arrancar el servidor (2026-12-23): si tiene cargada la llave común (ALFACORE_LLAVE_COMUN), pasa a esa llave las
/// claves de ALFA_CENTRAL.MCP_BASE que este servidor guardó con DPAPI. Así, con cargar la llave y reiniciar alcanza:
/// no hay que apretar nada en Administrar. No toca logins SQL ni conexiones de Claude/ChatGPT. Ver
/// CentralMcpService.PasarALlaveComunAsync y docs/CONFIGURACION_GLOBAL.md → Llave común de los servidores.
/// </summary>
public sealed class McpLlaveComunHostedService(
    IServiceScopeFactory scopes,
    IAppModeService appMode,
    ILogger<McpLlaveComunHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!appMode.IsSaaSMode) return;
        try
        {
            if (ClaveBaseMcp.LlaveComun() is null) return;
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError("La llave común del servidor no es válida: {Mensaje}", ex.Message);
            return;
        }

        // Que termine de arrancar (y de aplicar actualizaciones centrales) antes.
        try { await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken); }
        catch (OperationCanceledException) { return; }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var svc = scope.ServiceProvider.GetRequiredService<ICentralMcpService>();
            var r = await svc.PasarALlaveComunAlArrancarAsync(stoppingToken);
            if (r is not null)
                logger.LogInformation("Llave común: {Pasadas} base(s) pasadas desde {Servidor}; {Otras} de otro servidor; {Total} con la llave común.",
                    r.Pasadas.Count, r.Servidor, r.DeOtroServidor.Count, r.ConLlaveComun);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // CentralMcpService ya lo anotó en AUX_ERR; esto queda en el log del servidor.
            logger.LogError(ex, "No se pudieron pasar las claves del Asistente IA a la llave común.");
        }
    }
}
