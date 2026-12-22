using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Mensajes de los triggers del Alfa Gestión (RAISERROR con número 50000: fechas de cierre, ejercicio cerrado,
/// BLOQUEA_ELIMINACION…). Cuando el trigger hace ROLLBACK, SQL Server agrega el error 3609 («la transacción terminó
/// en el desencadenador»); acá se toma solo el texto del trigger, que es lo que hay que mostrarle al usuario.
/// </summary>
public static class ErrorTriggerLegacy
{
    public static string? Mensaje(SqlException ex)
    {
        foreach (SqlError e in ex.Errors)
            if (e.Number == 50000 && !string.IsNullOrWhiteSpace(e.Message)) return e.Message.Trim();
        return null;
    }
}
