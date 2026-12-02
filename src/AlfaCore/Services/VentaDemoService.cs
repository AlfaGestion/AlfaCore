using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class VentaDemoService(
    IConfiguration configuration,
    IAppEventService appEvents) : IVentaDemoService
{
    // Se consulta en cada navegación del layout (barra DEMO): cache corto para no ir a la central siempre.
    private static readonly TimeSpan CacheDuracion = TimeSpan.FromMinutes(5);
    private static IReadOnlyList<VentaDemoDto>? _cache;
    private static DateTime _cacheVenceUtc = DateTime.MinValue;
    private static readonly SemaphoreSlim CacheLock = new(1, 1);

    private string ConnectionString => configuration.GetConnectionString("AlfaCentral")
        ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaCentral'.");

    public async Task<VentaDemoDto?> GetDemoActivaAsync(string familia, CancellationToken ct = default)
    {
        var clave = (familia ?? string.Empty).Trim();
        if (clave.Length == 0)
            return null;

        var demos = await GetDemosActivasAsync(ct).ConfigureAwait(false);
        return demos.FirstOrDefault(d => string.Equals(d.Familia, clave, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<VentaDemoDto?> GetDemoPorLoginAsync(string? centralLogin, CancellationToken ct = default)
    {
        var login = (centralLogin ?? string.Empty).Trim();
        if (login.Length == 0)
            return null;

        var demos = await GetDemosActivasAsync(ct).ConfigureAwait(false);
        return demos.FirstOrDefault(d => string.Equals(d.CentralLogin, login, StringComparison.OrdinalIgnoreCase));
    }

    public string? GetClaveDemo(VentaDemoDto demo)
    {
        ArgumentNullException.ThrowIfNull(demo);
        var clave = (demo.Familia ?? string.Empty).Trim().ToUpperInvariant();
        if (clave.Length == 0)
            return null;

        var valor = configuration[$"VentaDemo:Claves:{clave}"];
        if (!string.IsNullOrWhiteSpace(valor))
            return valor;

        return string.IsNullOrWhiteSpace(demo.ClaveGuardada) ? null : demo.ClaveGuardada;
    }

    public async Task<bool> EsBaseDemoAsync(int idBase, CancellationToken ct = default)
    {
        if (idBase <= 0)
            return false;

        var demos = await GetDemosActivasAsync(ct).ConfigureAwait(false);
        return demos.Any(d => d.IdBase == idBase);
    }

    public void LimpiarCache()
    {
        _cache = null;
        _cacheVenceUtc = DateTime.MinValue;
    }

    private async Task<IReadOnlyList<VentaDemoDto>> GetDemosActivasAsync(CancellationToken ct)
    {
        if (_cache is not null && DateTime.UtcNow < _cacheVenceUtc)
            return _cache;

        // Sin ALFA_CENTRAL configurada (instalación propia de un cliente) no hay demos: no es un error.
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("AlfaCentral")))
            return [];

        await CacheLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache is not null && DateTime.UtcNow < _cacheVenceUtc)
                return _cache;

            const string sql = """
                SELECT
                    LTRIM(RTRIM(Familia)) AS Familia,
                    IdBase,
                    LTRIM(RTRIM(CentralLogin)) AS CentralLogin,
                    LTRIM(RTRIM(ISNULL(RutaInicial, N''))) AS RutaInicial,
                    LTRIM(RTRIM(ISNULL(NegocioEjemplo, N''))) AS NegocioEjemplo,
                    Activo,
                    Clave AS ClaveGuardada,
                    BackupDorado,
                    BackupDoradoUtc,
                    UltimoResetUtc
                FROM dbo.VentaDemos
                WHERE Activo = 1;
                """;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);

            // Sin tabla todavía (nadie creó una demo): no hay demos, no es un error.
            if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT CASE WHEN OBJECT_ID(N'dbo.VentaDemos', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: ct)).ConfigureAwait(false) == 0)
            {
                _cache = [];
                _cacheVenceUtc = DateTime.UtcNow.Add(CacheDuracion);
                return _cache;
            }

            // Tabla de antes del script actual: se completan las columnas nuevas (idempotente).
            if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(CentralVentaDemosSchema.VerificacionSql, cancellationToken: ct)).ConfigureAwait(false) == 0)
                await cn.ExecuteAsync(new CommandDefinition(CentralVentaDemosSchema.Script, commandTimeout: 120, cancellationToken: ct)).ConfigureAwait(false);

            var filas = (await cn.QueryAsync<VentaDemoDto>(new CommandDefinition(sql, cancellationToken: ct)).ConfigureAwait(false))
                .ToArray();

            _cache = filas;
            _cacheVenceUtc = DateTime.UtcNow.Add(CacheDuracion);
            return filas;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await appEvents.LogErrorAsync(
                "VentaOnline",
                "LeerDemos",
                ex,
                "No se pudieron leer las demos de la página de venta.",
                null,
                AppEventSeverity.Warning,
                ct).ConfigureAwait(false);

            // Sin cache: no se reintenta en cada render durante un corte de la central.
            _cache ??= [];
            _cacheVenceUtc = DateTime.UtcNow.AddMinutes(1);
            return _cache;
        }
        finally
        {
            CacheLock.Release();
        }
    }
}
