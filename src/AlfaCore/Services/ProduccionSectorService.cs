using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IProduccionSectorService
{
    /// <summary>Descripción de los sectores activos, en su orden (maestro PROD_SECTOR).</summary>
    Task<IReadOnlyList<string>> GetSectoresAsync(CancellationToken ct = default);
    /// <summary>Sectores y rubros con su sector por defecto, para la pantalla de configuración.</summary>
    Task<ProduccionSectoresConfig> GetConfigAsync(CancellationToken ct = default);
    /// <summary>Graba el sector por defecto de cada rubro. Los sectores se dan de alta en el maestro (<see cref="GuardarSectorAsync"/>).</summary>
    Task GuardarConfigAsync(IReadOnlyList<string> sectores, IReadOnlyList<ProduccionSectorRubro> rubros, CancellationToken ct = default);
    /// <summary>Todos los sectores del maestro, activos o no, con cuántos artículos y rubros los usan.</summary>
    Task<IReadOnlyList<ProduccionSectorMaestro>> ListarMaestroAsync(CancellationToken ct = default);
    /// <summary>Alta (esNuevo) o modificación de un sector. Si cambia la descripción, se cambia en todo lo que la usa. Devuelve el sector grabado.</summary>
    Task<ProduccionSectorMaestro> GuardarSectorAsync(ProduccionSectorMaestro sector, bool esNuevo, CancellationToken ct = default);
    /// <summary>Borra un sector que nadie usa; si está en uso hay que desactivarlo.</summary>
    Task EliminarSectorAsync(string codigo, CancellationToken ct = default);
}

/// <summary>
/// Sectores de producción. La lista es el maestro PROD_SECTOR (código, descripción, orden, activo); el sector propio del artículo
/// está en PROD_ARTICULO.Sector y, si no tiene, vale el que se llama como su familia y si no el de su rubro (PROD_RUBRO_SECTOR). Los métodos
/// estáticos los usan el plan, el tablero de pedidos y la fórmula. Sin maestro (base sin el update 2026-12-17-105) se
/// sigue leyendo la lista vieja de TA_CONFIGURACION.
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
            var conMaestro = await ExisteAsync(cn, null, "dbo.PROD_SECTOR", token);
            var lista = conMaestro
                ? (await cn.QueryAsync<string>(new CommandDefinition("SELECT LTRIM(RTRIM(Descripcion)) FROM dbo.PROD_SECTOR;", cancellationToken: token))).ToList()
                : ProduccionSectorCalculo.Parse(string.Join(';', sectores));
            var texto = string.Join(';', lista);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            if (!conMaestro)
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

    /// <summary>
    /// Descripción de los sectores activos, en su orden. Sale del maestro PROD_SECTOR; si la base todavía no lo tiene,
    /// de la lista vieja de TA_CONFIGURACION.
    /// </summary>
    internal static async Task<List<string>> LeerSectoresAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        if (await ExisteAsync(cn, tx, "dbo.PROD_SECTOR", ct))
            return (await cn.QueryAsync<string>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(Descripcion)) FROM dbo.PROD_SECTOR WHERE Activo = 1 ORDER BY Orden, Descripcion;
                """, transaction: tx, cancellationToken: ct))).ToList();
        return ProduccionSectorCalculo.Parse(await cn.ExecuteScalarAsync<string>(new CommandDefinition("""
            SELECT TOP (1) LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(nvarchar(max), ValorAux), N''), VALOR))) FROM dbo.TA_CONFIGURACION
            WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = ClaveSectores }, tx, cancellationToken: ct)));
    }

    // Tablas que guardan el sector por su descripción: (tabla, columna).
    private static readonly (string Tabla, string Columna)[] UsosDelSector =
    [
        ("dbo.PROD_ARTICULO", "Sector"), ("dbo.PROD_RUBRO_SECTOR", "Sector"), ("dbo.PROD_OP", "Sector"),
        ("dbo.PROD_PEDIDO_SECTOR", "Sector"), ("dbo.PROD_PEDIDO_INTERNO", "Origen"), ("dbo.PROD_PEDIDO_INTERNO", "Destino")
    ];

    private async Task<bool> TieneAccesoAsync(CancellationToken ct)
        => await permissions.HasAccessAsync(MenuKeySectores, ct) || await permissions.HasAccessAsync(ProduccionPlanService.MenuKey, ct);

    public const string MenuKeySectores = "D80-PRODSECTOR";

    public Task<IReadOnlyList<ProduccionSectorMaestro>> ListarMaestroAsync(CancellationToken ct = default)
        => EjecutarAsync<IReadOnlyList<ProduccionSectorMaestro>>("ListarMaestro", async (cn, token) =>
        {
            if (!await ExisteAsync(cn, null, "dbo.PROD_SECTOR", token)) return [];
            var sectores = (await cn.QueryAsync<ProduccionSectorMaestro>(new CommandDefinition("""
                SELECT LTRIM(RTRIM(Codigo)) AS Codigo, LTRIM(RTRIM(Descripcion)) AS Descripcion, Orden, Activo
                FROM dbo.PROD_SECTOR ORDER BY Orden, Descripcion;
                """, cancellationToken: token))).ToList();
            foreach (var s in sectores) s.EnUso = await ContarUsosAsync(cn, null, s.Descripcion, soloArticulosYRubros: true, token);
            return sectores;
        }, ct);

    public Task<ProduccionSectorMaestro> GuardarSectorAsync(ProduccionSectorMaestro sector, bool esNuevo, CancellationToken ct = default)
        => EjecutarAsync("GuardarSector", async (cn, token) =>
        {
            if (!await TieneAccesoAsync(token))
                throw new CargaComprobantesReglaException("Tu usuario no puede cambiar los sectores de producción.");
            if (!await ExisteAsync(cn, null, "dbo.PROD_SECTOR", token))
                throw new CargaComprobantesReglaException("La base activa no tiene el maestro de sectores. Aplicá el update 2026-12-17-105.");
            var errores = ProduccionSectorCalculo.Validar(sector.Codigo, sector.Descripcion);
            if (errores.Count > 0) throw new CargaComprobantesReglaException(string.Join(" ", errores));

            var descripcion = sector.Descripcion.Trim();
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            var existentes = (await cn.QueryAsync<(string Codigo, string Descripcion)>(new CommandDefinition(
                "SELECT LTRIM(RTRIM(Codigo)), LTRIM(RTRIM(Descripcion)) FROM dbo.PROD_SECTOR;", transaction: tx, cancellationToken: token))).ToList();

            var codigo = ProduccionSectorCalculo.NormalizarCodigo(sector.Codigo);
            if (esNuevo && codigo.Length == 0)
                codigo = ProduccionSectorCalculo.SiguienteCodigo(existentes.Select(x => x.Codigo))
                    ?? throw new CargaComprobantesReglaException("No hay más códigos numéricos libres: escribí uno.");
            if (codigo.Length == 0) throw new CargaComprobantesReglaException("Falta el código del sector.");

            var actual = existentes.FirstOrDefault(x => string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase));
            if (esNuevo && actual.Codigo is not null)
                throw new CargaComprobantesReglaException($"Ya existe el sector con código {codigo}.");
            if (!esNuevo && actual.Codigo is null)
                throw new CargaComprobantesReglaException("El sector ya no existe. Actualizá la lista.");
            if (existentes.Any(x => string.Equals(x.Descripcion, descripcion, StringComparison.CurrentCultureIgnoreCase)
                                    && !string.Equals(x.Codigo, codigo, StringComparison.OrdinalIgnoreCase)))
                throw new CargaComprobantesReglaException($"Ya hay otro sector llamado «{descripcion}».");

            var codigoPk = AlfaCore.Common.CodigoPk.Format(codigo, ProduccionSectorCalculo.LargoCodigo);
            if (esNuevo)
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.PROD_SECTOR (Codigo, Descripcion, Orden, Activo, FechaHora) VALUES (@Codigo, @Descripcion, @Orden, @Activo, GETDATE());
                    """, new { Codigo = codigoPk, Descripcion = descripcion, sector.Orden, sector.Activo }, tx, cancellationToken: token));
            else
            {
                await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.PROD_SECTOR SET Descripcion = @Descripcion, Orden = @Orden, Activo = @Activo, FechaHora = GETDATE()
                    WHERE LTRIM(RTRIM(Codigo)) = @Codigo;
                    """, new { Codigo = codigo, Descripcion = descripcion, sector.Orden, sector.Activo }, tx, cancellationToken: token));
                // El resto de producción guarda el sector por su descripción: si cambió, se cambia en todos lados.
                if (!string.Equals(actual.Descripcion, descripcion, StringComparison.Ordinal))
                    foreach (var (tabla, columna) in UsosDelSector)
                        if (await ExisteAsync(cn, tx, tabla, token))
                            await cn.ExecuteAsync(new CommandDefinition(
                                $"UPDATE {tabla} SET {columna} = @Nuevo WHERE LTRIM(RTRIM({columna})) = @Viejo;",
                                new { Nuevo = descripcion, Viejo = actual.Descripcion }, tx, cancellationToken: token));
            }
            await tx.CommitAsync(token);
            await events.LogAuditAsync(Modulo, esNuevo ? "AltaSector" : "ModificarSector", "PROD_SECTOR", codigo,
                $"{(esNuevo ? "Alta" : "Cambio")} del sector de producción {codigo} · {descripcion}.",
                new { Usuario = appUserSession.GetCurrentUserName().Trim(), Codigo = codigo, Descripcion = descripcion, sector.Orden, sector.Activo }, token);
            return new ProduccionSectorMaestro { Codigo = codigo, Descripcion = descripcion, Orden = sector.Orden, Activo = sector.Activo };
        }, ct);

    public Task EliminarSectorAsync(string codigo, CancellationToken ct = default)
        => EjecutarAsync("EliminarSector", async (cn, token) =>
        {
            if (!await TieneAccesoAsync(token))
                throw new CargaComprobantesReglaException("Tu usuario no puede cambiar los sectores de producción.");
            var cod = ProduccionSectorCalculo.NormalizarCodigo(codigo);
            var descripcion = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
                "SELECT TOP (1) LTRIM(RTRIM(Descripcion)) FROM dbo.PROD_SECTOR WHERE LTRIM(RTRIM(Codigo)) = @Codigo;", new { Codigo = cod }, cancellationToken: token));
            if (descripcion is null) return true;
            var usos = await ContarUsosAsync(cn, null, descripcion, soloArticulosYRubros: false, token);
            if (usos > 0)
                throw new CargaComprobantesReglaException($"El sector «{descripcion}» está en uso ({usos}). Desactivalo en lugar de borrarlo.");
            await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.PROD_SECTOR WHERE LTRIM(RTRIM(Codigo)) = @Codigo;", new { Codigo = cod }, cancellationToken: token));
            await events.LogAuditAsync(Modulo, "BajaSector", "PROD_SECTOR", cod, $"Baja del sector de producción {cod} · {descripcion}.",
                new { Usuario = appUserSession.GetCurrentUserName().Trim(), Codigo = cod }, token);
            return true;
        }, ct);

    /// <summary>Cuántos artículos y rubros usan el sector (y, si no es solo informativo, también órdenes, comandas y pedidos internos).</summary>
    private static async Task<int> ContarUsosAsync(SqlConnection cn, SqlTransaction? tx, string descripcion, bool soloArticulosYRubros, CancellationToken ct)
    {
        var total = 0;
        foreach (var (tabla, columna) in UsosDelSector)
        {
            if (soloArticulosYRubros && tabla is not ("dbo.PROD_ARTICULO" or "dbo.PROD_RUBRO_SECTOR")) continue;
            if (!await ExisteAsync(cn, tx, tabla, ct)) continue;
            total += await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(*) FROM {tabla} WHERE LTRIM(RTRIM({columna})) = @Descripcion;", new { Descripcion = descripcion }, tx, cancellationToken: ct));
        }
        return total;
    }

    /// <summary>Artículos marcados como combo (PROD_ARTICULO.EsCombo). Vacío si la base todavía no tiene la marca.</summary>
    internal static async Task<HashSet<string>> LeerCombosAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        var combos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!await ExisteAsync(cn, tx, "dbo.PROD_ARTICULO", ct) || !await TieneColumnaEsComboAsync(cn, tx, ct)) return combos;
        foreach (var a in await cn.QueryAsync<string>(new CommandDefinition(
                     "SELECT LTRIM(RTRIM(Articulo)) FROM dbo.PROD_ARTICULO WHERE EsCombo = 1;", transaction: tx, cancellationToken: ct)))
            combos.Add(a);
        return combos;
    }

    /// <summary>Null si la base no tiene la marca (no se muestra ni se graba).</summary>
    internal static async Task<bool?> LeerEsComboAsync(SqlConnection cn, string articulo, CancellationToken ct)
    {
        if (!await ExisteAsync(cn, null, "dbo.PROD_ARTICULO", ct) || !await TieneColumnaEsComboAsync(cn, null, ct)) return null;
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.PROD_ARTICULO WHERE LTRIM(RTRIM(Articulo)) = @Articulo AND EsCombo = 1) THEN 1 ELSE 0 END;",
            new { Articulo = articulo.Trim() }, cancellationToken: ct)) == 1;
    }

    internal static async Task GuardarEsComboAsync(SqlConnection cn, SqlTransaction tx, string articulo, bool esCombo, CancellationToken ct)
    {
        if (!await ExisteAsync(cn, tx, "dbo.PROD_ARTICULO", ct) || !await TieneColumnaEsComboAsync(cn, tx, ct)) return;
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.PROD_ARTICULO SET EsCombo = @EsCombo, FechaHora = GETDATE() WHERE LTRIM(RTRIM(Articulo)) = @Articulo;
            IF @@ROWCOUNT = 0 AND @EsCombo = 1 INSERT INTO dbo.PROD_ARTICULO (Articulo, Tanda, Sector, FechaHora, EsCombo) VALUES (@Articulo, 0, N'', GETDATE(), 1);
            """, new { Articulo = articulo.Trim(), EsCombo = esCombo }, tx, cancellationToken: ct));
    }

    private static async Task<bool> TieneColumnaEsComboAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.PROD_ARTICULO', N'EsCombo') IS NULL THEN 0 ELSE 1 END;", transaction: tx, cancellationToken: ct)) == 1;

    /// <summary>
    /// Columna SQL con el sector que le toca a un artículo sin sector propio: el que se llama como su familia (o una
    /// familia superior) y, si no hay, el de su rubro. Sin OUTER APPLY, por las bases con compatibilidad 80.
    /// </summary>
    internal static string SqlSectorPorDefecto(bool conFamilias, bool conRubros, string articulo, string rubroSector)
    {
        var porRubro = conRubros ? $"LTRIM(RTRIM(ISNULL({rubroSector}.Sector, N'')))" : "N''";
        if (!conFamilias) return porRubro;
        return $"""
            ISNULL((SELECT TOP (1) LTRIM(RTRIM(ps.Descripcion))
                    FROM dbo.V_TA_FAMILIAS f
                    JOIN dbo.PROD_SECTOR ps ON ps.Activo = 1
                         AND LTRIM(RTRIM(ps.Descripcion)) COLLATE Latin1_General_CI_AI = LTRIM(RTRIM(f.Descripcion)) COLLATE Latin1_General_CI_AI
                    WHERE LTRIM(RTRIM(ISNULL(f.IdFamilia, ''))) <> ''
                      AND LEFT(LTRIM(RTRIM({articulo}.IdFamilia)), LEN(LTRIM(RTRIM(f.IdFamilia)))) = LTRIM(RTRIM(f.IdFamilia))
                    ORDER BY LEN(LTRIM(RTRIM(f.IdFamilia))) DESC), {porRubro})
            """;
    }

    internal static async Task<bool> HaySectorPorFamiliaAsync(SqlConnection cn, CancellationToken ct)
        => await ExisteAsync(cn, null, "dbo.PROD_SECTOR", ct) && await ExisteAsync(cn, null, "dbo.V_TA_FAMILIAS", ct);

    internal static async Task<Dictionary<string, string>> LeerSectorPorRubroAsync(SqlConnection cn, CancellationToken ct)
    {
        var resultado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!await ExisteAsync(cn, null, "dbo.PROD_RUBRO_SECTOR", ct)) return resultado;
        foreach (var (rubro, sector) in await cn.QueryAsync<(string, string)>(new CommandDefinition(
                     "SELECT LTRIM(RTRIM(Rubro)), LTRIM(RTRIM(Sector)) FROM dbo.PROD_RUBRO_SECTOR;", cancellationToken: ct)))
            resultado[rubro] = sector;
        return resultado;
    }

    /// <summary>Graba la excepción de un artículo sin tocar su tanda. Vacío = vuelve a valer el de la familia o el rubro.</summary>
    internal static async Task GuardarDeArticuloAsync(SqlConnection cn, SqlTransaction tx, string articulo, string sector, CancellationToken ct)
    {
        if (!await ExisteAsync(cn, tx, "dbo.PROD_ARTICULO", ct)) return;
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.PROD_ARTICULO SET Sector = @Sector, FechaHora = GETDATE() WHERE LTRIM(RTRIM(Articulo)) = @Articulo;
            IF @@ROWCOUNT = 0 AND @Sector <> N'' INSERT INTO dbo.PROD_ARTICULO (Articulo, Tanda, Sector, FechaHora) VALUES (@Articulo, 0, @Sector, GETDATE());
            """, new { Articulo = articulo.Trim(), Sector = sector.Trim() }, tx, cancellationToken: ct));
    }

    /// <summary>
    /// Sectores de cada artículo. Un pack (artículo marcado «Es combo») suma los de sus
    /// componentes, porque se arma al vender y lo que se produce son ellos.
    /// </summary>
    internal static async Task<Dictionary<string, List<string>>> PorArticuloAsync(SqlConnection cn, IReadOnlyCollection<string> articulos, CancellationToken ct)
    {
        var resultado = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (articulos.Count == 0) return resultado;
        var conArticulo = await ExisteAsync(cn, null, "dbo.PROD_ARTICULO", ct);
        var conRubro = await ExisteAsync(cn, null, "dbo.PROD_RUBRO_SECTOR", ct);
        var conFamilia = await HaySectorPorFamiliaAsync(cn, ct);
        if (!conArticulo && !conRubro && !conFamilia) return resultado;

        var filas = await cn.QueryAsync<(string Articulo, string Propio, string PorDefecto)>(new CommandDefinition($"""
            WITH x AS (
                SELECT LTRIM(RTRIM(a.IDARTICULO)) AS Origen, LTRIM(RTRIM(a.IDARTICULO)) AS Producido
                FROM dbo.V_MA_ARTICULOS a WHERE LTRIM(RTRIM(a.IDARTICULO)) IN @Ids
                UNION
                SELECT LTRIM(RTRIM(a.IDARTICULO)), LTRIM(RTRIM(i.IdArticuloInsumo))
                FROM dbo.V_MA_ARTICULOS a JOIN dbo.V_MA_INSUMOS i ON LTRIM(RTRIM(i.IdArticulo)) = LTRIM(RTRIM(a.IDARTICULO))
                WHERE LTRIM(RTRIM(a.IDARTICULO)) IN @Ids AND {(conArticulo ? "EXISTS (SELECT 1 FROM dbo.PROD_ARTICULO pc WHERE LTRIM(RTRIM(pc.Articulo)) = LTRIM(RTRIM(a.IDARTICULO)) AND pc.EsCombo = 1)" : "1 = 0")}
            )
            SELECT x.Origen,
                   {(conArticulo ? "LTRIM(RTRIM(ISNULL(p.Sector, N'')))" : "N''")},
                   {SqlSectorPorDefecto(conFamilia, conRubro, "a", "s")}
            FROM x
            JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = x.Producido
            {(conArticulo ? "LEFT JOIN dbo.PROD_ARTICULO p ON LTRIM(RTRIM(p.Articulo)) = x.Producido" : "")}
            {(conRubro ? "LEFT JOIN dbo.PROD_RUBRO_SECTOR s ON LTRIM(RTRIM(s.Rubro)) = LTRIM(RTRIM(a.IDRUBRO))" : "")};
            """, new { Ids = articulos }, commandTimeout: 60, cancellationToken: ct));

        foreach (var g in filas.GroupBy(x => x.Articulo, StringComparer.OrdinalIgnoreCase))
            resultado[g.Key] = g.Select(x => ProduccionSectorCalculo.Efectivo(x.Propio, x.PorDefecto)).Where(x => x.Length > 0)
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
