using System.Data;
using System.Text.Json;
using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed class ArticuloEtiquetasService(ISessionService sessions, IAppUserSessionService users,
    IPermissionService permissions, IAppEventService events)
{
    public const int TamanoPagina = 30;
    public const int MaximoEtiquetas = 5000;
    private const int Timeout = 180;
    private const string Modulo = "ArticulosEtiquetas";
    private static readonly ArticuloEtiquetaModelo[] Modelos = [ArticuloEtiquetaModelo.Articulo, ArticuloEtiquetaModelo.Gondola];

    public Task<ArticuloEtiquetasContexto> LeerContextoAsync(CancellationToken ct = default)
        => EjecutarAsync("Contexto", async cn =>
        {
            var cfg = await ConfiguracionSql.LeerAsync(cn, null, Modelos.Select(Clave).Append(ClaveUsaListas), ct);
            var fecha = await cn.ExecuteScalarAsync<DateTime>(new CommandDefinition("SELECT GETDATE();", cancellationToken: ct));
            var listas = UsaListas(cfg) ? await LeerListasAsync(cn, ct) : [];
            return new ArticuloEtiquetasContexto(await permissions.HasAccessAsync(PermisosWebCatalogo.ArticulosEtiquetasConfigurar, ct),
                fecha, Modelos.ToDictionary(m => m, m => LeerFormato(cfg, m)), listas);
        }, ct);

    public Task GuardarFormatoAsync(ArticuloEtiquetaModelo modelo, ArticuloEtiquetaFormato formato, CancellationToken ct = default)
        => EjecutarAsync("Guardar formato", async cn =>
        {
            formato.Validar();
            var clave = Clave(modelo);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await ConfiguracionSql.GrabarAsync(cn, tx, clave, JsonSerializer.Serialize(formato),
                "ARTICULOS", "Formato de impresión de etiquetas", ct);
            await tx.CommitAsync(ct);
            await events.LogAuditAsync(Modulo, "Guardar formato", "TA_CONFIGURACION", clave,
                "Se actualizó el modelo de etiquetas.", formato, ct);
            return true;
        }, ct, requiereConfigurar: true);

    public Task<ArticuloEtiquetasPagina> BuscarAsync(ArticuloEtiquetaModelo modelo, ArticuloEtiquetaFiltro filtro, int pagina,
        CancellationToken ct = default)
        => EjecutarAsync("Buscar", async cn =>
        {
            var formato = await LeerFormatoAsync(cn, modelo, ct);
            return await ConsultarAsync(cn, filtro, formato, pagina, paraImpresion: false, ct);
        }, ct);

    public Task<byte[]> GenerarPdfAsync(ArticuloEtiquetaModelo modelo, ArticuloEtiquetaFiltro filtro, int copias,
        CancellationToken ct = default)
        => EjecutarAsync("Generar PDF", async cn =>
        {
            if (copias is < 1 or > 100)
                throw new ReglaException("Ingresá entre 1 y 100 copias por artículo.");

            var formato = await LeerFormatoAsync(cn, modelo, ct);
            var resultado = await ConsultarAsync(cn, filtro, formato, 1, paraImpresion: true, ct);
            if (resultado.Imprimibles == 0)
                throw new ReglaException("La búsqueda no tiene artículos que se puedan imprimir con este modelo.");
            if ((long)resultado.Imprimibles * copias > MaximoEtiquetas)
                throw new ReglaException($"La tanda supera las {MaximoEtiquetas:N0} etiquetas. Reducí el rango, aplicá otro filtro o bajá la cantidad de copias.");

            ct.ThrowIfCancellationRequested();
            return ArticuloEtiquetasPdf.Generar(modelo, formato, resultado.Filas, copias);
        }, ct);

    private static async Task<ArticuloEtiquetaFormato> LeerFormatoAsync(SqlConnection cn, ArticuloEtiquetaModelo modelo, CancellationToken ct)
        => LeerFormato(await ConfiguracionSql.LeerAsync(cn, null, [Clave(modelo)], ct), modelo);

    private static ArticuloEtiquetaFormato LeerFormato(IReadOnlyDictionary<string, string> cfg, ArticuloEtiquetaModelo modelo)
    {
        var raw = ConfiguracionSql.Valor(cfg, Clave(modelo));
        if (raw.Length == 0)
            return ArticuloEtiquetaFormato.Predeterminado(modelo);

        var formato = JsonSerializer.Deserialize<ArticuloEtiquetaFormato>(raw) ?? ArticuloEtiquetaFormato.Predeterminado(modelo);
        formato.Validar();
        return formato;
    }

    private const string ClaveUsaListas = "UsaListasDePrecios";

    /// <summary>Misma regla que el cotizador (ArticuloPrecioResolverService): la base usa listas si UsaListasDePrecios está prendida.</summary>
    internal static bool UsaListas(IReadOnlyDictionary<string, string> cfg)
        => ConfiguracionSql.Valor(cfg, ClaveUsaListas).Trim().ToUpperInvariant() is "1" or "S" or "SI" or "SÍ" or "TRUE" or "T" or "Y";

    private static async Task<IReadOnlyList<ArticuloEtiquetaLista>> LeerListasAsync(SqlConnection cn, CancellationToken ct)
        => (await cn.QueryAsync<ArticuloEtiquetaLista>(new CommandDefinition("""
            SELECT LTRIM(RTRIM(IdLista)) AS Codigo,
                   LTRIM(RTRIM(IdLista)) + CASE WHEN LTRIM(RTRIM(ISNULL(Nombre, N''))) = N'' THEN N'' ELSE N' · ' + LTRIM(RTRIM(Nombre)) END AS Nombre
            FROM dbo.V_MA_PRECIOSCAB WHERE TipoLista = 'V' ORDER BY Nombre, IdLista;
            """, cancellationToken: ct))).AsList();

    private static string Clave(ArticuloEtiquetaModelo modelo) => modelo switch
    {
        ArticuloEtiquetaModelo.Articulo => "ARTICULOS-ETIQUETAS-ARTICULO",
        ArticuloEtiquetaModelo.Gondola => "ARTICULOS-ETIQUETAS-GONDOLA",
        _ => throw new ReglaException("Elegí un modelo de etiqueta válido.")
    };

    internal static void ValidarFiltro(ArticuloEtiquetaFiltro filtro)
    {
        if (filtro.ClasePrecio is < 1 or > 8)
            throw new ReglaException("Elegí una clase de precio válida.");
        if (filtro.SoloCambios && (filtro.Desde is not DateTime desde || filtro.Hasta is not DateTime hasta
            || desde.Year < 1754 || hasta <= desde || desde < hasta.AddMonths(-HistorialPreciosService.MaximoMeses)))
            throw new ReglaException("Ingresá un rango de fecha y hora válido. La hora final tiene que ser posterior a la inicial.");
    }

    private static async Task<ArticuloEtiquetasPagina> ConsultarAsync(SqlConnection cn, ArticuloEtiquetaFiltro filtro,
        ArticuloEtiquetaFormato formato, int pagina, bool paraImpresion, CancellationToken ct)
    {
        ValidarFiltro(filtro);
        var lista = (filtro.Lista ?? "").Trim();
        if (lista.Length > 0 && !await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
            SELECT CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.V_MA_PRECIOSCAB WHERE TipoLista = 'V' AND LTRIM(RTRIM(IdLista)) = @Lista) THEN 1 ELSE 0 END);
            """, new { Lista = lista }, cancellationToken: ct)))
            throw new ReglaException("La lista de precios elegida no existe. Elegí otra o usá el maestro de artículos.");
        var historial = new HistorialPrecioFiltro
        {
            Origen = lista,
            Campo = $"PRECIO{filtro.ClasePrecio}",
            Texto = filtro.Texto,
            RubroCodigo = filtro.Rubro,
            MarcaCodigo = filtro.Marca,
            ProveedorCodigo = filtro.Proveedor
        };
        var parametros = HistorialPreciosService.Parametros(historial);
        parametros.Add("Codigo", filtro.Codigo.Trim());
        parametros.Add("MostrarBarras", formato.Barras);
        parametros.Add("Skip", (Math.Clamp(pagina, 1, int.MaxValue / TamanoPagina) - 1) * TamanoPagina);
        parametros.Add("PageSize", TamanoPagina);
        parametros.Add("Maximo", MaximoEtiquetas);
        var historialSql = "";
        if (filtro.SoloCambios)
        {
            parametros.Add("Desde", filtro.Desde, DbType.DateTime);
            parametros.Add("HastaExcl", filtro.Hasta, DbType.DateTime);
            if (!await cn.ExecuteScalarAsync<bool>(new CommandDefinition("""
                SELECT CONVERT(bit, CASE WHEN OBJECT_ID(N'dbo.V_MV_PreciosHis') IS NULL THEN 0 ELSE 1 END);
                """, cancellationToken: ct)))
                throw new ReglaException("La base activa no tiene historial de precios disponible.");
            historialSql = HistorialPreciosService.SqlBase(historial, historial.Campo, historial.Campo, lecturaSinBloqueo: false);
        }

        // Con lista: precio de la clase en esa lista y solo los artículos que están en ella (V_MA_PRECIOS puede tener un renglón por unidad).
        var precioSql = lista.Length == 0 ? $"ISNULL(a.{historial.Campo}, 0)"
            : $"ISNULL((SELECT MAX(p.{historial.Campo}) FROM dbo.V_MA_PRECIOS p WHERE p.TipoLista = 'V' AND p.IdArticulo = a.IDARTICULO AND LTRIM(RTRIM(p.IdLista)) = @Lista), 0)";
        var enLista = lista.Length == 0 ? ""
            : "AND EXISTS (SELECT 1 FROM dbo.V_MA_PRECIOS p WHERE p.TipoLista = 'V' AND p.IdArticulo = a.IDARTICULO AND LTRIM(RTRIM(p.IdLista)) = @Lista)";
        var origenCambios = filtro.SoloCambios
            ? "INNER JOIN (SELECT IdArticulo, MAX(FechaHora) AS UltimoCambio FROM #c GROUP BY IdArticulo) c ON c.IdArticulo = a.IDARTICULO"
            : "";
        var fechaCambio = filtro.SoloCambios ? "c.UltimoCambio" : "CAST(NULL AS datetime)";
        var filasSql = paraImpresion
            ? "SELECT TOP (@Maximo) * FROM #etiquetas WHERE Imprimible = 1 ORDER BY Descripcion, Codigo;"
            : $"""
                WITH Pagina AS (SELECT *, ROW_NUMBER() OVER (ORDER BY Descripcion, Codigo) AS Fila FROM #etiquetas)
                SELECT * FROM Pagina {SqlServerCompatibilidad.Paginar(cn.ServerVersion, "Fila")};
                """;
        var sql = $"""
            SET NOCOUNT ON;
            {historialSql}
            SELECT LTRIM(RTRIM(a.IDARTICULO)) AS Codigo,
                   LTRIM(RTRIM(ISNULL(a.DESCRIPCION, N''))) AS Descripcion,
                   b.CodigoBarra,
                   {precioSql} AS Precio,
                   {fechaCambio} AS UltimoCambio,
                   CONVERT(bit, CASE WHEN @MostrarBarras = 0 OR
                        (b.CodigoBarra <> N'' AND b.CodigoBarra COLLATE Latin1_General_BIN2 NOT LIKE N'%[^ -~]%')
                        THEN 1 ELSE 0 END) AS Imprimible
            INTO #etiquetas
            FROM dbo.V_MA_ARTICULOS a
            CROSS APPLY (SELECT LTRIM(RTRIM(ISNULL(a.CODIGOBARRA, N''))) AS CodigoBarra) b
            {origenCambios}
            WHERE ISNULL(a.SUSPENDIDO, 0) = 0
              AND (@Codigo = N'' OR LTRIM(RTRIM(a.IDARTICULO)) = @Codigo)
              AND (@TextoLike = N'' OR ISNULL(a.DESCRIPCION, N'') COLLATE Latin1_General_CI_AI LIKE @TextoLike
                   OR a.IDARTICULO LIKE @TextoLike OR b.CodigoBarra LIKE @TextoLike)
              AND (@Rubro = N'' OR LTRIM(RTRIM(a.IDRUBRO)) = @Rubro)
              AND (@Marca = N'' OR LTRIM(RTRIM(a.IDTIPO)) = @Marca)
              AND (@Proveedor = N'' OR LTRIM(RTRIM(a.CUENTAPROVEEDOR)) = @Proveedor)
              {enLista};

            SELECT COUNT(*) AS Total, ISNULL(SUM(CONVERT(int, Imprimible)), 0) AS Imprimibles FROM #etiquetas;
            {filasSql}
            """;
        await using var resultado = await cn.QueryMultipleAsync(new CommandDefinition(sql, parametros, commandTimeout: Timeout, cancellationToken: ct));
        var (total, imprimibles) = await resultado.ReadSingleAsync<(int, int)>();
        var filas = (await resultado.ReadAsync<ArticuloEtiquetaFila>()).AsList();
        return new(filas, total, imprimibles);
    }

    private async Task<T> EjecutarAsync<T>(string accion, Func<SqlConnection, Task<T>> operacion, CancellationToken ct,
        bool requiereConfigurar = false)
    {
        if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var sesion))
            throw new ReglaException("Ingresá en la base activa.");

        try
        {
            if (!await permissions.HasAccessAsync(PermisosWebCatalogo.ArticulosEtiquetas, ct))
                throw new ReglaException("Tu usuario no tiene permiso para imprimir etiquetas.");
            if (requiereConfigurar && !await permissions.HasAccessAsync(PermisosWebCatalogo.ArticulosEtiquetasConfigurar, ct))
                throw new ReglaException("Tu usuario no tiene permiso para configurar modelos de etiquetas.");
            var cadena = sessions.GetConnectionString();
            ValidarSesion();
            await using var cn = new SqlConnection(cadena);
            await cn.OpenAsync(ct);
            ValidarSesion();
            var resultado = await operacion(cn);
            ValidarSesion();
            return resultado;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (ReglaException) { throw; }
        catch (ArticuloEtiquetaFormatoException) { throw; }
        catch (Exception ex)
        {
            const string mensaje = "No se pudo completar la operación de etiquetas.";
            var incidente = await events.LogErrorAsync(Modulo, accion, ex, mensaje, ct: CancellationToken.None);
            throw new AppUserFacingException(mensaje, incidente, ex);
        }

        void ValidarSesion()
        {
            if (!TenantDataAccessGuard.TryGetAuthorizedSession(sessions, users, out var actual) || actual != sesion)
                throw new ReglaException("Cambió la sesión. Volvé a abrir Etiquetas en la base activa.");
        }
    }

    private sealed class ReglaException(string message) : InvalidOperationException(message);
}
