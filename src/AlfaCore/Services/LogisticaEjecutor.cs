using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Lo común de los servicios de Logística: sesión, permiso, conexión y errores (mismo criterio que Caja y bancos).</summary>
public abstract class LogisticaEjecutor(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events)
{
    private const string Modulo = "Logistica";
    private protected static AsientosService.ReglaException Regla(string mensaje) => new(mensaje);
    protected string Usuario => users.GetCurrentUserName();
    protected string Empresa => sessions.GetActiveSession()?.Nombre ?? "";

    protected static CommandDefinition Cmd(string sql, object? p, SqlTransaction? tx, CancellationToken ct, int segundos = 60)
        => new(sql, p, tx, commandTimeout: segundos, cancellationToken: ct);

    protected async Task<T> EjecutarAsync<T>(string menuKey, string accion, Func<SqlConnection, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var sesion)) throw Regla("Ingresá en la base activa.");
        try
        {
            if (!await permissions.HasAccessAsync(menuKey, ct)) throw Regla("Tu usuario no tiene permiso para esta opción de Logística.");
            await using var cn = new SqlConnection(sessions.GetConnectionString());
            await cn.OpenAsync(ct);
            var resultado = await operacion(cn);
            if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var actual) || actual != sesion) throw new OperationCanceledException("La sesión cambió.");
            return resultado;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AsientosService.ReglaException) { throw; }
        catch (AppUserFacingException) { throw; }
        // Mensajes de los triggers del Alfa Gestión (fecha operativa, cierre de stock): se muestran tal cual.
        catch (SqlException ex) when (ex.Number == 50000) { throw Regla(ex.Message.Split('\n')[0].Trim()); }
        catch (Exception ex)
        {
            var codigo = await events.LogErrorAsync(Modulo, accion, ex, "No se pudo completar la operación de Logística.", ct: ct);
            throw new AppUserFacingException("No se pudo completar la operación de Logística.", codigo, ex);
        }
    }

    protected static async Task<bool> ExisteTablaAsync(SqlConnection cn, SqlTransaction? tx, string tabla, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(Cmd("SELECT CASE WHEN OBJECT_ID(N'dbo.' + @tabla) IS NULL THEN 0 ELSE 1 END;", new { tabla }, tx, ct)) == 1;

    protected static async Task<HashSet<string>> ColumnasAsync(SqlConnection cn, SqlTransaction? tx, string tabla, CancellationToken ct)
        => (await cn.QueryAsync<string>(Cmd("SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.' + @tabla);", new { tabla }, tx, ct)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Corta el texto a la medida de la columna: los inputs ya limitan, esto cubre lo pegado.</summary>
    protected static string Corto(string? texto, int max)
    {
        var v = (texto ?? "").Trim();
        return v.Length <= max ? v : v[..max];
    }
    protected static string? Nulo(string? texto, int max) => Corto(texto, max) is { Length: > 0 } v ? v : null;
}
