using Microsoft.Data.SqlClient;

namespace AlfaCore.Common;

/// <summary>
/// Reintento ante interbloqueo de SQL Server (error 1205, "deadlock victim"): SQL cancela una de
/// las dos operaciones trabadas y la otra sigue; repetir la cancelada casi siempre funciona.
/// <para>Usar <b>solo en lecturas</b> o en operaciones que se puedan repetir sin efectos duplicados:
/// el reintento vuelve a ejecutar todo el delegado.</para>
/// <para>Caso que lo originó: la bandeja de Conversaciones fallaba unas 60-70 veces por día en
/// producción (AUX_ERR "Conversaciones.GetInbox", error 1205) y el usuario tenía que apretar F5.</para>
/// </summary>
public static class SqlInterbloqueo
{
    public const int NumeroError = 1205;

    public static bool EsInterbloqueo(Exception ex)
        => ex is SqlException sql && sql.Number == NumeroError;

    public static async Task<T> ReintentarAsync<T>(
        Func<CancellationToken, Task<T>> operacion,
        CancellationToken ct,
        int intentos = 3,
        int esperaBaseMs = 250)
    {
        for (var intento = 1; ; intento++)
        {
            try
            {
                return await operacion(ct).ConfigureAwait(false);
            }
            catch (SqlException ex) when (ex.Number == NumeroError && intento < intentos)
            {
                await Task.Delay(esperaBaseMs * intento, ct).ConfigureAwait(false);
            }
        }
    }
}
