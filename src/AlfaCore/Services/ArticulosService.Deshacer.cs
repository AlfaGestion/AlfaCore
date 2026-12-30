using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Deshacer lo que hizo Alfi sobre artículos (2026-12-30): sacar los que se dieron de alta por error (una planilla con las
/// columnas cambiadas) y volver los precios a como estaban. Solo para lo recién creado: la baja normal sigue siendo lógica.
/// </summary>
public sealed partial class ArticulosService
{
    private const int LoteDeshacer = 500;

    // Datos propios del artículo: se borran con él. Lo demás que lo nombre (ventas, stock, pedidos, fórmulas...) lo frena,
    // aunque sea de un artículo anterior con el mismo código: ante la duda, no se borra.
    private static readonly HashSet<string> TablasPropias = new(StringComparer.OrdinalIgnoreCase)
        { "S_TA_EQUIV", "V_MA_PRECIOS", "V_MA_PRECIOS_BORRADOR" };
    // Historiales, auditorías y tablas de trabajo: no son un uso del artículo.
    private static readonly string[] TablasSinUso =
        ["AUD_", "AUX_", "TMP_", "AC_", "ALFACORE_ARTICULOS_AUDITORIA", "V_MV_PRECIOSHIS", "V_MV_PRECIOSPROVHIS", "V_MV_PRECIOSSNAPSHOT", "WEB_ACTUALIZACIONES"];

    internal static bool EsUsoDelArticulo(string tabla) =>
        !tabla.Equals("V_MA_ARTICULOS", StringComparison.OrdinalIgnoreCase) && !TablasPropias.Contains(tabla)
        && !TablasSinUso.Any(p => tabla.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public Task<ArticuloDeshacerResultado> EliminarSinUsoAsync(IReadOnlyCollection<string> codigos, IReadOnlyCollection<string> rubrosCreados, CancellationToken ct = default)
        => ExecuteLoggedAsync("EliminarSinUso", async token =>
        {
            var resultado = new ArticuloDeshacerResultado();
            var pedidos = codigos.Select(c => (c ?? string.Empty).Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (pedidos.Count == 0) return resultado;
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var columnas = (await cn.QueryAsync<(string Esquema, string Tabla, string Columna)>(new CommandDefinition("""
                SELECT s.name, o.name, c.name FROM sys.columns c
                JOIN sys.objects o ON o.object_id = c.object_id AND o.type = 'U'
                JOIN sys.schemas s ON s.schema_id = o.schema_id
                JOIN sys.types t ON t.user_type_id = c.user_type_id
                WHERE t.name IN ('nvarchar', 'varchar', 'nchar', 'char')
                  AND (c.name LIKE 'idarticulo%' OR c.name LIKE 'codigoarticulo%' OR c.name LIKE 'articulocodigo%')
                  AND c.name NOT LIKE '%proveedor%';
                """, cancellationToken: token))).ToList();

            foreach (var grupo in pedidos.Chunk(LoteDeshacer))
            {
                await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
                var reales = (await cn.QueryAsync<string>(new CommandDefinition(
                    "SELECT IDARTICULO FROM dbo.V_MA_ARTICULOS WITH (UPDLOCK) WHERE LTRIM(RTRIM(IDARTICULO)) IN @Codigos;",
                    new { Codigos = grupo }, tx, 120, cancellationToken: token))).ToList();
                if (reales.Count == 0) { await tx.CommitAsync(token); continue; }
                var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                // Los códigos numéricos van alineados a la derecha en el maestro, pero alguna tabla los guarda sin espacios.
                var buscados = reales.Concat(reales.Select(r => r.Trim())).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var c in columnas.Where(c => EsUsoDelArticulo(c.Tabla)))
                    foreach (var u in await cn.QueryAsync<string>(new CommandDefinition(
                                 $"SELECT DISTINCT {Corchetes(c.Columna)} FROM {Corchetes(c.Esquema)}.{Corchetes(c.Tabla)} WHERE {Corchetes(c.Columna)} IN @Reales;",
                                 new { Reales = buscados }, tx, 120, cancellationToken: token)))
                        usados.Add(u.Trim());
                resultado.EnUso.AddRange(reales.Select(r => r.Trim()).Where(usados.Contains));
                var borrar = reales.Where(r => !usados.Contains(r.Trim())).ToList();
                if (borrar.Count > 0)
                {
                    foreach (var c in columnas.Where(c => TablasPropias.Contains(c.Tabla)))
                        await cn.ExecuteAsync(new CommandDefinition(
                            $"DELETE FROM {Corchetes(c.Esquema)}.{Corchetes(c.Tabla)} WHERE {Corchetes(c.Columna)} IN @Borrar;",
                            new { Borrar = borrar }, tx, 120, cancellationToken: token));
                    resultado.Eliminados += await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                        "DELETE FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IN @Borrar; SELECT @N - COUNT(*) FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO IN @Borrar;",
                        new { Borrar = borrar, N = borrar.Count }, tx, 120, cancellationToken: token));
                }
                await tx.CommitAsync(token);
            }

            // Los rubros que se crearon con la carga, solo si quedaron vacíos.
            foreach (var rubro in rubrosCreados.Select(r => (r ?? string.Empty).Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    await cn.ExecuteAsync(new CommandDefinition("""
                        DELETE r FROM dbo.V_TA_RUBROS r WHERE LTRIM(RTRIM(r.Descripcion)) = @Rubro
                          AND NOT EXISTS (SELECT 1 FROM dbo.V_MA_ARTICULOS a WHERE LTRIM(RTRIM(a.IDRUBRO)) = LTRIM(RTRIM(r.IdRubro)));
                        """, new { Rubro = rubro }, cancellationToken: token, commandTimeout: 120));
                }
                catch (SqlException ex) when (ex.Number == 547) { /* otra tabla usa el rubro: se deja */ }
            }
            await appEvents.LogAuditAsync(ModuleName, "DeshacerAlta", "V_MA_ARTICULOS", "lote",
                $"Se deshizo el alta de {resultado.Eliminados} artículo(s).", new { Codigos = pedidos, resultado.EnUso, Rubros = rubrosCreados }, CancellationToken.None);
            return resultado;
        }, "No se pudo deshacer el alta de los artículos.", ct);

    public Task<IReadOnlyList<ArticuloPreciosFoto>> GetPreciosFotoAsync(IReadOnlyCollection<string> codigos, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetPreciosFoto", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var fotos = new List<ArticuloPreciosFoto>();
            foreach (var grupo in codigos.Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(LoteDeshacer))
                fotos.AddRange(await LeerFotosAsync(cn, null, grupo, token));
            return (IReadOnlyList<ArticuloPreciosFoto>)fotos;
        }, "No se pudieron leer los precios de los artículos.", ct);

    private static Task<IEnumerable<ArticuloPreciosFoto>> LeerFotosAsync(SqlConnection cn, SqlTransaction? tx, IEnumerable<string> codigos, CancellationToken ct) =>
        cn.QueryAsync<ArticuloPreciosFoto>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(IDARTICULO)) AS Codigo, CAST(ISNULL(COSTO, 0) AS decimal(18, 4)) AS Costo, CAST(ISNULL(UTILIDAD, 0) AS decimal(18, 4)) AS Utilidad,
                CAST(ISNULL(PRECIO1, 0) AS decimal(18, 4)) AS P1, CAST(ISNULL(PRECIO2, 0) AS decimal(18, 4)) AS P2,
                CAST(ISNULL(PRECIO3, 0) AS decimal(18, 4)) AS P3, CAST(ISNULL(PRECIO4, 0) AS decimal(18, 4)) AS P4,
                CAST(ISNULL(PRECIO5, 0) AS decimal(18, 4)) AS P5, CAST(ISNULL(PRECIO6, 0) AS decimal(18, 4)) AS P6,
                CAST(ISNULL(PRECIO7, 0) AS decimal(18, 4)) AS P7, CAST(ISNULL(PRECIO8, 0) AS decimal(18, 4)) AS P8
            FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) IN @Codigos;
            """, new { Codigos = codigos }, tx, 120, cancellationToken: ct));

    private static string Corchetes(string nombre) => "[" + nombre.Replace("]", "]]") + "]";
}
