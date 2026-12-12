using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IProduccionSectorService
{
    /// <summary>Sectores definidos (TA_CONFIGURACION, PROD_SECTORES).</summary>
    Task<IReadOnlyList<string>> GetSectoresAsync(CancellationToken ct = default);
    /// <summary>Sectores y rubros con su sector por defecto, para la pantalla de configuración.</summary>
    Task<ProduccionSectoresConfig> GetConfigAsync(CancellationToken ct = default);
    Task GuardarConfigAsync(IReadOnlyList<string> sectores, IReadOnlyList<ProduccionSectorRubro> rubros, CancellationToken ct = default);
}

/// <summary>
/// Sectores de producción. La lista vive en TA_CONFIGURACION, el sector por rubro en PROD_RUBRO_SECTOR y la excepción
/// por artículo en PROD_ARTICULO.Sector. Los métodos estáticos los usan el plan, el tablero de pedidos y la fórmula.
/// </summary>
public sealed class ProduccionSectorService(
    ISessionService sessionService, IAppUserSessionService appUserSession,
    IPermissionService permissions, IAppEventService events) : IProduccionSectorService
{
    public const string ClaveSectores = "PROD_SECTORES";
    private const string Modulo = "ProduccionSectores";

    public Task<IReadOnlyList<string>> GetSectoresAsync(CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<string>>("Sectores", async (cn, token) => await LeerSectoresAsync(cn, null, token), ct);

    public Task<ProduccionSectoresConfig> GetConfigAsync(CancellationToken ct = default)
        => EjecutarAsync("Config", async (cn, token) =>
        {
            var conTabla = await ExisteAsync(cn, null, "dbo.PROD_RUBRO_SECTOR", token);
            var rubros = (await cn.QueryAsync<ProduccionSectorRubro>(new CommandDefinition($"""
                SELECT LTRIM(RTRIM(r.IdRubro)) AS Rubro, LTRIM(RTRIM(ISNULL(r.Descripcion, ''))) AS Descripcion,
                       ISNULL(a.Articulos, 0) AS Articulos, ISNULL(a.DeProduccion, 0) AS DeProduccion,
                       {(conTabla ? "LTRIM(RTRIM(ISNULL(s.Sector, N'')))" : "N''")} AS Sector
                FROM dbo.v_ta_rubros r
                LEFT JOIN (SELECT LTRIM(RTRIM(ISNULL(IDRUBRO, ''))) AS Rubro, COUNT(*) AS Articulos,
                                  SUM(CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(PROCEDENCIA, '')))) = 'PRODUCCION' THEN 1 ELSE 0 END) AS DeProduccion
                           FROM dbo.V_MA_ARTICULOS WHERE ISNULL(SUSPENDIDO, 0) = 0
                           GROUP BY LTRIM(RTRIM(ISNULL(IDRUBRO, '')))) a ON a.Rubro = LTRIM(RTRIM(r.IdRubro))
                {(conTabla ? "LEFT JOIN dbo.PROD_RUBRO_SECTOR s ON LTRIM(RTRIM(s.Rubro)) = LTRIM(RTRIM(r.IdRubro))" : "")}
                ORDER BY ISNULL(a.DeProduccion, 0) DESC, r.Descripcion;
                """, commandTimeout: 60, cancellationToken: token))).AsList();
            return new ProduccionSectoresConfig { Sectores = await LeerSectoresAsync(cn, null, token), Rubros = rubros };
        }, ct);

    public Task GuardarConfigAsync(IReadOnlyList<string> sectores, IReadOnlyList<ProduccionSectorRubro> rubros, CancellationToken ct = default)
        => EjecutarAsync("Guardar", async (cn, token) =>
        {
            if (!await permissions.HasAccessAsync(ProduccionPlanService.MenuKey, token))
                throw new CargaComprobantesReglaException("Tu usuario no puede cambiar los sectores de producción.");
            if (!await ExisteAsync(cn, null, "dbo.PROD_RUBRO_SECTOR", token))
                throw new CargaComprobantesReglaException("La base activa no tiene los sectores de producción. Aplicá el update 2026-12-12-001.");
            var lista = ProduccionSectorCalculo.Parse(string.Join(';', sectores));
            var texto = string.Join(';', lista);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.TA_CONFIGURACION SET VALOR = @Valor, ValorAux = @Aux, FechaHora_Modificacion = GETDATE()
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
                IF @@ROWCOUNT = 0 INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, ValorAux, FechaHora_Grabacion)
                                  VALUES (N'PRODUCCION', @Clave, @Valor, @Aux, GETDATE());
                """, new { Clave = ClaveSectores, Valor = texto.Length > 150 ? "" : texto, Aux = texto.Length > 150 ? texto : "" }, tx, cancellationToken: token));
            foreach (var r in rubros)
            {
                var sector = lista.FirstOrDefault(x => string.Equals(x, r.Sector?.Trim(), StringComparison.CurrentCultureIgnoreCase)) ?? "";
                await cn.ExecuteAsync(new CommandDefinition("""
                    DELETE FROM dbo.PROD_RUBRO_SECTOR WHERE LTRIM(RTRIM(Rubro)) = @Rubro;
                    IF @Sector <> N'' INSERT INTO dbo.PROD_RUBRO_SECTOR (Rubro, Sector, FechaHora) VALUES (@Rubro, @Sector, GETDATE());
                    """, new { Rubro = r.Rubro.Trim(), Sector = sector }, tx, cancellationToken: token));
            }
            await tx.CommitAsync(token);
            await events.LogAuditAsync(Modulo, "Guardar", "PROD_RUBRO_SECTOR", "", $"Se guardaron {lista.Count} sectores de producción.",
                new { Usuario = appUserSession.GetCurrentUserName().Trim(), Sectores = texto }, token);
            return true;
        }, ct);

    internal static async Task<List<string>> LeerSectoresAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => ProduccionSectorCalculo.Parse(await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(nvarchar(max), ValorAux), N''), VALOR))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = ClaveSectores }, tx, cancellationToken: ct)));

    /// <summary>Sector propio y sector por rubro de un artículo (vacíos si no tiene).</summary>
    internal static async Task<(string Propio, string DelRubro)> LeerDeArticuloAsync(SqlConnection cn, string articulo, CancellationToken ct)
    {
        var propio = !await ExisteAsync(cn, null, "dbo.PROD_ARTICULO", ct) ? "" : await cn.ExecuteScalarAsync<string>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM(Sector)) FROM dbo.PROD_ARTICULO WHERE LTRIM(RTRIM(Articulo)) = @Articulo;",
            new { Articulo = articulo }, cancellationToken: ct));
        var delRubro = !await ExisteAsync(cn, null, "dbo.PROD_RUBRO_SECTOR", ct) ? "" : await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(s.Sector)) FROM dbo.V_MA_ARTICULOS a
            JOIN dbo.PROD_RUBRO_SECTOR s ON LTRIM(RTRIM(s.Rubro)) = LTRIM(RTRIM(a.IDRUBRO))
            WHERE LTRIM(RTRIM(a.IDARTICULO)) = @Articulo;
            """, new { Articulo = articulo }, cancellationToken: ct));
        return (propio ?? "", delRubro ?? "");
    }

    /// <summary>Graba la excepción de un artículo sin tocar su tanda. Vacío = vuelve a valer el sector del rubro.</summary>
    internal static async Task GuardarDeArticuloAsync(SqlConnection cn, SqlTransaction tx, string articulo, string sector, CancellationToken ct)
    {
        if (!await ExisteAsync(cn, tx, "dbo.PROD_ARTICULO", ct)) return;
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.PROD_ARTICULO SET Sector = @Sector, FechaHora = GETDATE() WHERE LTRIM(RTRIM(Articulo)) = @Articulo;
            IF @@ROWCOUNT = 0 AND @Sector <> N'' INSERT INTO dbo.PROD_ARTICULO (Articulo, Tanda, Sector, FechaHora) VALUES (@Articulo, 0, @Sector, GETDATE());
            """, new { Articulo = articulo.Trim(), Sector = sector.Trim() }, tx, cancellationToken: ct));
    }

    /// <summary>
    /// Sectores de cada artículo. Un combo (rubro en <c>COMBOS-RUBROS</c>) suma los de sus componentes, porque se
    /// arma al vender y lo que se produce son ellos.
    /// </summary>
    internal static async Task<Dictionary<string, List<string>>> PorArticuloAsync(SqlConnection cn, IReadOnlyCollection<string> articulos, CancellationToken ct)
    {
        var resultado = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (articulos.Count == 0) return resultado;
        var conArticulo = await ExisteAsync(cn, null, "dbo.PROD_ARTICULO", ct);
        var conRubro = await ExisteAsync(cn, null, "dbo.PROD_RUBRO_SECTOR", ct);
        if (!conArticulo && !conRubro) return resultado;

        var combos = ProduccionSectorCalculo.Parse(await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(nvarchar(max), ValorAux), N''), VALOR))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = StockComprobanteReglas.ClaveCombosRubros.ToUpperInvariant() }, cancellationToken: ct)));
        var filas = await cn.QueryAsync<(string Articulo, string Propio, string DelRubro)>(new CommandDefinition($"""
            WITH x AS (
                SELECT LTRIM(RTRIM(a.IDARTICULO)) AS Origen, LTRIM(RTRIM(a.IDARTICULO)) AS Producido
                FROM dbo.V_MA_ARTICULOS a WHERE LTRIM(RTRIM(a.IDARTICULO)) IN @Ids
                UNION
                SELECT LTRIM(RTRIM(a.IDARTICULO)), LTRIM(RTRIM(i.IdArticuloInsumo))
                FROM dbo.V_MA_ARTICULOS a JOIN dbo.V_MA_INSUMOS i ON LTRIM(RTRIM(i.IdArticulo)) = LTRIM(RTRIM(a.IDARTICULO))
                WHERE LTRIM(RTRIM(a.IDARTICULO)) IN @Ids AND LTRIM(RTRIM(ISNULL(a.IDRUBRO, ''))) IN @Combos
            )
            SELECT x.Origen,
                   {(conArticulo ? "LTRIM(RTRIM(ISNULL(p.Sector, N'')))" : "N''")},
                   {(conRubro ? "LTRIM(RTRIM(ISNULL(s.Sector, N'')))" : "N''")}
            FROM x
            JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = x.Producido
            {(conArticulo ? "LEFT JOIN dbo.PROD_ARTICULO p ON LTRIM(RTRIM(p.Articulo)) = x.Producido" : "")}
            {(conRubro ? "LEFT JOIN dbo.PROD_RUBRO_SECTOR s ON LTRIM(RTRIM(s.Rubro)) = LTRIM(RTRIM(a.IDRUBRO))" : "")};
            """, new { Ids = articulos, Combos = combos.Count == 0 ? ["\u0001"] : combos.ToArray() }, commandTimeout: 60, cancellationToken: ct));

        foreach (var g in filas.GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase))
            resultado[g.Key] = g.Select(x => ProduccionSectorCalculo.Efectivo(x.Propio, x.DelRubro)).Where(x => x.Length > 0)
                .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        return resultado;
    }

    private static async Task<bool> ExisteAsync(SqlConnection cn, SqlTransaction? tx, string tabla, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT CASE WHEN OBJECT_ID(@O, N'U') IS NULL THEN 0 ELSE 1 END;", new { O = tabla }, tx, cancellationToken: ct)) == 1;

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, CancellationToken, Task<T>> operacion, CancellationToken ct)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessionService, appUserSession, out _))
            throw new CargaComprobantesReglaException("Ingresá con un usuario autorizado en la base activa.");
        try
        {
            await using var cn = new SqlConnection(sessionService.GetConnectionString());
            await cn.OpenAsync(ct);
            return await operacion(cn, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (CargaComprobantesReglaException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudieron leer o guardar los sectores de producción. Volvé a intentar.";
            var code = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: ct);
            throw new AppUserFacingException(mensaje, code, ex);
        }
    }
}
