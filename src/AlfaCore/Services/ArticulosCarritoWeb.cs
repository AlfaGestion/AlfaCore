using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

internal static class ArticulosCarritoWeb
{
    internal const string DisponibleSql = """
        NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_ARTICULOS_EXCLUIDOS_WEB w
            WHERE LTRIM(RTRIM(w.IdArticulo))=LTRIM(RTRIM(a.IDARTICULO)) COLLATE DATABASE_DEFAULT)
        """;

    internal static Task<bool> DisponibleEnBaseAsync(SqlConnection cn, CancellationToken ct, SqlTransaction? tx = null)
        => cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CONVERT(bit, CASE WHEN OBJECT_ID(N'dbo.ALFACORE_ARTICULOS_EXCLUIDOS_WEB', N'U') IS NULL THEN 0 ELSE 1 END);
            """, transaction: tx, cancellationToken: ct));

    internal static async Task<HashSet<string>> LeerExcluidosAsync(SqlConnection cn, CancellationToken ct, SqlTransaction? tx = null)
    {
        if (!await DisponibleEnBaseAsync(cn, ct, tx))
            return new(StringComparer.OrdinalIgnoreCase);

        var codigos = await cn.QueryAsync<string>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(IdArticulo)) FROM dbo.ALFACORE_ARTICULOS_EXCLUIDOS_WEB;
            """, transaction: tx, cancellationToken: ct));
        return codigos.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static async Task ValidarDisponiblesAsync(SqlConnection cn, SqlTransaction? tx, IEnumerable<string> codigos, CancellationToken ct)
    {
        var excluidos = await LeerExcluidosAsync(cn, ct, tx);
        if (codigos.Any(codigo => excluidos.Contains(codigo.Trim())))
            throw new InvalidOperationException("Hay artículos que ya no están disponibles en el carrito web. Quitalos del pedido para continuar.");
    }

    internal static async Task GuardarAsync(SqlConnection cn, SqlTransaction tx, string codigo, bool incluir, CancellationToken ct)
    {
        if (!await DisponibleEnBaseAsync(cn, ct, tx))
            throw new InvalidOperationException("Aplicá primero la actualización de artículos del carrito web en la base activa.");

        await cn.ExecuteAsync(new CommandDefinition("""
            IF @Incluir=1
                DELETE dbo.ALFACORE_ARTICULOS_EXCLUIDOS_WEB WHERE LTRIM(RTRIM(IdArticulo))=LTRIM(RTRIM(@Codigo));
            ELSE IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_ARTICULOS_EXCLUIDOS_WEB WITH (UPDLOCK,HOLDLOCK)
                WHERE LTRIM(RTRIM(IdArticulo))=LTRIM(RTRIM(@Codigo)))
                INSERT dbo.ALFACORE_ARTICULOS_EXCLUIDOS_WEB (IdArticulo) VALUES (@Codigo);
            """, new { Codigo = codigo, Incluir = incluir }, tx, cancellationToken: ct));
    }
}
