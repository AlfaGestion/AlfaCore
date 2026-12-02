namespace AlfaCore.Services;

/// <summary>
/// Vuelve a cero las demos de venta cada noche: restaura cada base demo desde su backup dorado
/// (Administrar → Demos → "Guardar estado actual"). Corre en la franja VentaDemo:HoraReset (por defecto
/// 4 a 6, hora local). Si los dos servidores web lo tienen activo, solo uno restaura cada demo: la
/// reserva es un UPDATE atómico en VentaDemos (ver <see cref="IVentaDemoAdminService.RestaurarPendientesAsync"/>).
/// </summary>
public sealed class VentaDemoResetHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<VentaDemoResetHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Intervalo);
        do
        {
            try
            {
                await RevisarAsync(DateTime.Now, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "VentaDemoReset: no se pudo revisar las demos.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RevisarAsync(DateTime ahoraLocal, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("AlfaCentral")))
            return;

        var hora = configuration.GetValue("VentaDemo:HoraReset", 4);
        if (!EnFranja(ahoraLocal, hora))
            return;

        var corteUtc = ahoraLocal.Date.AddHours(hora).ToUniversalTime();
        using var scope = scopeFactory.CreateScope();
        var admin = scope.ServiceProvider.GetRequiredService<IVentaDemoAdminService>();
        var restauradas = await admin.RestaurarPendientesAsync(corteUtc, ct);
        if (restauradas.Count > 0)
            logger.LogInformation("VentaDemoReset: demos restauradas: {Familias}", string.Join(", ", restauradas));
    }

    /// <summary>Franja de dos horas desde la hora configurada (da margen si el servidor estuvo caído un rato).</summary>
    internal static bool EnFranja(DateTime ahoraLocal, int hora)
        => ahoraLocal.Hour >= hora && ahoraLocal.Hour < hora + 2;
}
