using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Lectura y grabación clave por clave de TA_CONFIGURACION (docs/CONFIGURACION_GLOBAL.md): se busca siempre por
/// CLAVE sin distinguir mayúsculas, la fila existente conserva su GRUPO y solo las claves nuevas reciben el grupo indicado.
/// </summary>
public static class ConfiguracionSql
{
    /// <summary>VALOR de cada clave, indexado por CLAVE en mayúsculas (como Cfg() del legacy).</summary>
    public static async Task<Dictionary<string, string>> LeerAsync(SqlConnection cn, SqlTransaction? tx, IEnumerable<string> claves, CancellationToken ct)
    {
        var lista = claves.Select(c => c.Trim().ToUpperInvariant()).Distinct().ToArray();
        var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (lista.Length == 0) return r;
        var filas = await cn.QueryAsync<(string Clave, string? Valor)>(new CommandDefinition("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))), VALOR
            FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN @Claves;
            """, new { Claves = lista }, tx, cancellationToken: ct));
        foreach (var f in filas)
            r[f.Clave] = (f.Valor ?? string.Empty).Trim();
        return r;
    }

    public static string Valor(IReadOnlyDictionary<string, string> cfg, string clave) => cfg.TryGetValue(clave.ToUpperInvariant(), out var v) ? v : string.Empty;

    public static bool EsSi(IReadOnlyDictionary<string, string> cfg, string clave) => Valor(cfg, clave).Equals("SI", StringComparison.OrdinalIgnoreCase);

    /// <summary>Largo máximo de VALOR (nvarchar(150)); lo que lo supera va a la columna auxiliar.</summary>
    public const int LargoValor = 150;

    /// <summary>Nombre real de la columna de valores largos de TA_CONFIGURACION (ValorAux o Valor_Aux según la base),
    /// o null si la base no la tiene.</summary>
    public static async Task<string?> ColumnaAuxiliarAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        var nombre = await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) name FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION') AND LOWER(name) IN (N'valoraux', N'valor_aux')
            ORDER BY name;
            """, transaction: tx, cancellationToken: ct));
        return string.IsNullOrWhiteSpace(nombre) ? null : nombre;
    }

    /// <summary>Valor de una clave que puede ser largo: VALOR si tiene algo; si no, la columna auxiliar
    /// (docs/CONFIGURACION_GLOBAL.md: más de 150 caracteres se graban en ValorAux con VALOR en blanco).</summary>
    public static async Task<string> LeerLargoAsync(SqlConnection cn, SqlTransaction? tx, string clave, CancellationToken ct)
    {
        var aux = await ColumnaAuxiliarAsync(cn, tx, ct);
        var sql = aux is null
            ? "SELECT TOP (1) VALOR FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave);"
            : $"SELECT TOP (1) CASE WHEN LTRIM(RTRIM(ISNULL(VALOR,''))) <> '' THEN VALOR ELSE CONVERT(nvarchar(max), [{aux}]) END FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave);";
        return (await cn.ExecuteScalarAsync<string?>(new CommandDefinition(sql, new { Clave = clave.Trim() }, tx, cancellationToken: ct)) ?? string.Empty).Trim();
    }

    /// <summary>Graba una clave que puede superar los 150 caracteres: si entra en VALOR va ahí (y la auxiliar queda
    /// vacía); si no, VALOR queda en blanco y el texto va a la columna auxiliar. Respeta el GRUPO de la fila existente.</summary>
    public static async Task GrabarLargoAsync(SqlConnection cn, SqlTransaction? tx, string clave, string valor, string grupo, string descripcion, CancellationToken ct)
    {
        var texto = (valor ?? string.Empty).Trim();
        var aux = await ColumnaAuxiliarAsync(cn, tx, ct);
        if (aux is null && texto.Length > LargoValor)
            throw new InvalidOperationException($"La configuración {clave} supera {LargoValor} caracteres y la base no tiene la columna ValorAux.");
        var corto = texto.Length <= LargoValor;
        var asignarAux = aux is null ? string.Empty : $", [{aux}] = @Aux";
        var columnaAux = aux is null ? string.Empty : $", [{aux}]";
        var valorAux = aux is null ? string.Empty : ", @Aux";
        await cn.ExecuteAsync(new CommandDefinition($"""
            IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave))
                UPDATE dbo.TA_CONFIGURACION SET VALOR = @Valor{asignarAux}, FechaHora_Modificacion = GETDATE()
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave);
            ELSE
                INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion{columnaAux})
                VALUES (@Grupo, @Clave, @Valor, @Descripcion, GETDATE(){valorAux});
            """, new
        {
            Clave = clave.Trim(),
            Valor = corto ? texto : string.Empty,
            Aux = corto ? null : texto,
            Grupo = grupo,
            Descripcion = descripcion.Length > 50 ? descripcion[..50] : descripcion
        }, tx, cancellationToken: ct));
    }

    /// <summary>Actualiza la clave si existe (sin tocar su GRUPO) o la agrega con el grupo indicado.</summary>
    public static Task GrabarAsync(SqlConnection cn, SqlTransaction tx, string clave, string valor, string grupo, string descripcion, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave))
                UPDATE dbo.TA_CONFIGURACION SET VALOR = @Valor, FechaHora_Modificacion = GETDATE()
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = UPPER(@Clave);
            ELSE
                INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
                VALUES (@Grupo, @Clave, @Valor, @Descripcion, GETDATE());
            """, new
        {
            Clave = clave.Trim(),
            Valor = valor.Trim(),
            Grupo = grupo,
            Descripcion = descripcion.Length > 50 ? descripcion[..50] : descripcion
        }, tx, cancellationToken: ct));
}
