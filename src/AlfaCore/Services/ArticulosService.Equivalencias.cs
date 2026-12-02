using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class ArticulosService
{
    public Task<ArticuloEquivalenciasDto> GetEquivalenciasAsync(string codigo, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetEquivalencias", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            if (!await ExisteTablaEquivalenciasAsync(cn, null, token))
                throw new InvalidOperationException("La base activa no dispone de equivalencias de unidades.");

            var filas = await LeerEquivalenciasAsync(cn, null, codigo.Trim(), token);
            return new ArticuloEquivalenciasDto
            {
                Originales = filas,
                Filas = filas.Select(fila => fila with { }).ToList()
            };
        }, "No se pudieron cargar las equivalencias del artículo.", ct);

    private static Task<bool> ExisteTablaEquivalenciasAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CASE WHEN OBJECT_ID(N'dbo.S_TA_EQUIV', N'U') IS NULL THEN 0 ELSE 1 END;
            """, transaction: tx, cancellationToken: ct));

    private static async Task<List<ArticuloEquivalenciaDto>> LeerEquivalenciasAsync(
        SqlConnection cn, SqlTransaction? tx, string codigo, CancellationToken ct)
        => (await cn.QueryAsync<ArticuloEquivalenciaDto>(new CommandDefinition($"""
            SELECT ID AS Id, LTRIM(RTRIM(IDUNIDAD)) AS Unidad,
                LTRIM(RTRIM(IDUNIDAD_EQUIV)) AS UnidadEquivalente, COEFICIENTE AS Coeficiente
            FROM dbo.S_TA_EQUIV {(tx is null ? "" : "WITH (UPDLOCK, HOLDLOCK)")}
            WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo
                AND LTRIM(RTRIM(IDUNIDAD)) <> LTRIM(RTRIM(IDUNIDAD_EQUIV))
            ORDER BY ID;
            """, new { Codigo = codigo }, tx, cancellationToken: ct))).AsList();

    private static async Task GuardarEquivalenciasAsync(
        SqlConnection cn, SqlTransaction tx, string codigo, ArticuloEquivalenciasDto equivalencias, CancellationToken ct)
    {
        if (equivalencias.Filas.SequenceEqual(equivalencias.Originales))
            return;

        if (!await ExisteTablaEquivalenciasAsync(cn, tx, ct))
            throw new InvalidOperationException("La base activa no dispone de equivalencias de unidades.");

        var actuales = await LeerEquivalenciasAsync(cn, tx, codigo.Trim(), ct);
        if (!actuales.SequenceEqual(equivalencias.Originales))
            throw new InvalidOperationException("Las equivalencias cambiaron desde que abriste la ficha. Volvé a abrir el artículo antes de editarlas.");

        var originales = actuales.ToDictionary(fila => fila.Id);
        var editadas = equivalencias.Filas.Where(fila => fila.Id != 0).ToDictionary(fila => fila.Id);
        var nuevas = equivalencias.Filas.Where(fila => fila.Id == 0).ToList();
        foreach (var fila in editadas.Values)
        {
            if (!originales.TryGetValue(fila.Id, out var original)
                || fila.Unidad != original.Unidad || fila.UnidadEquivalente != original.UnidadEquivalente)
                throw new InvalidOperationException("Para cambiar las unidades de una equivalencia, quitá el renglón y agregá uno nuevo.");
            if (fila.Coeficiente != original.Coeficiente)
                ValidarCoeficienteEquivalencia(fila.Coeficiente);
        }

        var pares = new HashSet<(string Unidad, string Equivalente)>();
        foreach (var fila in editadas.Values)
            pares.Add((fila.Unidad.ToUpperInvariant(), fila.UnidadEquivalente.ToUpperInvariant()));
        foreach (var fila in nuevas)
        {
            fila.Unidad = fila.Unidad.Trim();
            fila.UnidadEquivalente = fila.UnidadEquivalente.Trim();
            var par = (fila.Unidad.ToUpperInvariant(), fila.UnidadEquivalente.ToUpperInvariant());
            if (fila.Unidad.Length is 0 or > 4 || fila.UnidadEquivalente.Length is 0 or > 4 || par.Item1 == par.Item2)
                throw new InvalidOperationException("Elegí dos unidades de medida distintas para cada equivalencia.");
            if (!pares.Add(par))
                throw new InvalidOperationException($"Ya hay una equivalencia de {fila.Unidad} a {fila.UnidadEquivalente}.");
            ValidarCoeficienteEquivalencia(fila.Coeficiente);
        }

        if (nuevas.Count > 0)
        {
            var codigos = nuevas.SelectMany(fila => new[] { fila.Unidad, fila.UnidadEquivalente })
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var unidades = await cn.QueryAsync<string>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(IdUnidad)) FROM dbo.v_ta_unidad
                WHERE LTRIM(RTRIM(IdUnidad)) IN @Codigos;
                """, new { Codigos = codigos }, tx, cancellationToken: ct));
            var catalogo = unidades.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (codigos.Any(unidad => !catalogo.Contains(unidad)))
                throw new InvalidOperationException("Elegí unidades de medida del maestro de unidades.");
        }

        foreach (var original in actuales)
        {
            var parametros = new { Codigo = codigo.Trim(), original.Id };
            if (!editadas.TryGetValue(original.Id, out var fila))
            {
                await cn.ExecuteAsync(new CommandDefinition("""
                    DELETE FROM dbo.S_TA_EQUIV WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo AND ID = @Id;
                    """, parametros, tx, cancellationToken: ct));
            }
            else if (fila.Coeficiente != original.Coeficiente)
            {
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.S_TA_EQUIV SET COEFICIENTE = @Coeficiente
                    WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo AND ID = @Id;
                    """, new { parametros.Codigo, fila.Id, fila.Coeficiente }, tx, cancellationToken: ct));
            }
        }

        foreach (var fila in nuevas)
        {
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.S_TA_EQUIV (IDARTICULO, IDUNIDAD, IDUNIDAD_EQUIV, COEFICIENTE)
                VALUES (@Codigo, @Unidad, @UnidadEquivalente, @Coeficiente);
                """, new
            {
                Codigo = codigo,
                Unidad = CodigoPk.Format(fila.Unidad, 4),
                UnidadEquivalente = CodigoPk.Format(fila.UnidadEquivalente, 4),
                fila.Coeficiente
            }, tx, cancellationToken: ct));
        }
    }

    private static void ValidarCoeficienteEquivalencia(double coeficiente)
    {
        if (!double.IsFinite(coeficiente) || coeficiente <= 0)
            throw new InvalidOperationException("El multiplicador de cada equivalencia debe ser un número mayor que cero.");
    }
}
