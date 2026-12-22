using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Text.Json;

namespace AlfaCore.Services;

// MVP del maestro de Artículos -- ver plan en
// C:\Users\albert\.claude\plans\fluttering-drifting-moonbeam.md ("Módulo Archivos > Maestros >
// Artículos"). Columnas de V_MA_ARTICULOS/v_ta_rubros/v_ta_tipoArticulo/v_ta_unidad verificadas contra
// una base real (ALFANET2007) antes de escribir este servicio -- no se asumió ninguna estructura.
// Alcance: datos básicos + las ocho clases de precio de V_MA_ARTICULOS (con la clase configurada como
// precio de venta), calcado del formulario legacy FrmArtAlta.frm pero sin la sección "Precios de referencia" (web
// service externo) ni la replicación multi-empresa (ActualizaGEmpresas), que el usuario confirmó que
// ya no se usa.
public sealed partial class ArticulosService(
    IConfiguration configuration,
    ISessionService sessionService,
    IAppEventService appEvents,
    IArticuloImagenFtpService imagenFtpService,
    ICentralBasesService centralBasesService,
    IAppUserSessionService? appUserSession = null) : IArticulosService
{
    public Task<List<ArticuloListaPrecioDto>> GetListasPrecioAsync(string? codigo, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetListasPrecio", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            return await ListasPreciosService.LeerListasArticuloAsync(cn, (codigo ?? string.Empty).Trim(), token);
        }, "No se pudieron cargar las listas de precios del artículo.", ct);

    private const string ModuleName = "Articulos";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private string ConnectionString => sessionService.GetConnectionString().Length > 0
        ? sessionService.GetConnectionString()
        : configuration.GetConnectionString("AlfaGestion")
          ?? throw new InvalidOperationException("No se configuró la cadena de conexión 'ConnectionStrings:AlfaGestion'.");

    public Task<PagedResult<ArticuloGridItemDto>> SearchAsync(ArticuloFilters filters, CancellationToken ct = default)
        => ExecuteLoggedAsync("Search", async token =>
        {
            filters ??= new ArticuloFilters();
            var pageSize = Math.Max(1, Math.Min(filters.PageSize, 200));
            var pageNumber = Math.Max(1, filters.PageNumber);
            var skip = (pageNumber - 1) * pageSize;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var claseVenta = await LeerClasePrecioVentaAsync(cn, token);
            var orderByClause = BuildOrderByClause(filters.SortBy, filters.SortDescending, claseVenta);
            var paginacion = SqlServerCompatibilidad.Paginar(cn.ServerVersion, "Fila");
            var destino = await LeerColumnasDestinoAsync(cn, token);
            var visibilidadCarritoSql = await ArticulosCarritoWeb.DisponibleEnBaseAsync(cn, token)
                ? $"CONVERT(bit, CASE WHEN {ArticulosCarritoWeb.DisponibleSql} THEN 1 ELSE 0 END)"
                : "CONVERT(bit, NULL)";

            var sql = $"""
                WITH Datos AS (
                SELECT
                    LTRIM(RTRIM(a.IDARTICULO)) AS Codigo,
                    ISNULL(LTRIM(RTRIM(a.CODIGOBARRA)), '') AS CodigoBarra,
                    ISNULL(a.DESCRIPCION, '') AS Descripcion,
                    ISNULL(LTRIM(RTRIM(a.IDRUBRO)), '') AS RubroCodigo,
                    ISNULL(r.Descripcion, '') AS RubroDescripcion,
                    ISNULL(LTRIM(RTRIM(a.IDTIPO)), '') AS MarcaCodigo,
                    ISNULL(t.Descripcion, '') AS MarcaDescripcion,
                    ISNULL(LTRIM(RTRIM(a.IDUNIDAD)), '') AS UnidadCodigo,
                    ISNULL(u.Descripcion, '') AS UnidadDescripcion,
                    ISNULL(a.COSTO, 0) AS Costo,
                    ISNULL(a.PRECIO1, 0) AS Precio1,
                    ISNULL(a.PRECIO2, 0) AS Precio2,
                    ISNULL(a.PRECIO3, 0) AS Precio3,
                    ISNULL(a.PRECIO4, 0) AS Precio4,
                    ISNULL(a.PRECIO5, 0) AS Precio5,
                    ISNULL(a.PRECIO6, 0) AS Precio6,
                    ISNULL(a.PRECIO7, 0) AS Precio7,
                    ISNULL(a.PRECIO8, 0) AS Precio8,
                    ISNULL(a.PRECIO{claseVenta}, 0) AS Precio,
                    {claseVenta} AS ClasePrecioVenta,
                    ISNULL(a.UTILIDAD, 0) AS Utilidad,
                    ISNULL(LTRIM(RTRIM(a.POLITICAPRECIOS)), '') AS PoliticaPrecios,
                    ISNULL(LTRIM(RTRIM(a.CUENTAPROVEEDOR)), '') AS CuentaProveedor,
                    ISNULL(LTRIM(RTRIM(p.RAZON_SOCIAL)), '') AS CuentaProveedorNombre,
                    ISNULL(LTRIM(RTRIM(a.CodigoArtProveedor)), '') AS CodigoArtProveedor,
                    {DestinoPreparacionSql(destino)} AS DestinoPreparacion,
                    {visibilidadCarritoSql} AS IncluirEnCarritoWeb,
                    CASE WHEN ISNULL(a.PideMedidas, 0) = 0 THEN CONVERT(bit, ISNULL(a.Perecedero, 0)) END AS Perecedero,
                    CASE WHEN ISNULL(a.PideMedidas, 0) = 0 AND ISNULL(a.Perecedero, 0) = 1
                         THEN CONVERT(int, ROUND(ISNULL(a.Largo, 0), 0)) END AS DiasVencimiento,
                    ISNULL(a.TasaIVA, 0) AS TasaIva,
                    ISNULL(a.EXENTO, 0) AS Exento,
                    ISNULL(a.Pesable, 0) AS Pesable,
                    CASE WHEN ISNULL(a.SUSPENDIDO, 0) = 0 THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS Activo,
                    CASE WHEN ISNULL(a.ModificoImagen, '') = 'S' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS ImagenModificada
                FROM dbo.V_MA_ARTICULOS a
                LEFT JOIN dbo.v_ta_rubros r ON LTRIM(RTRIM(ISNULL(a.IDRUBRO, ''))) = LTRIM(RTRIM(r.IdRubro))
                LEFT JOIN dbo.v_ta_tipoArticulo t ON LTRIM(RTRIM(ISNULL(a.IDTIPO, ''))) = LTRIM(RTRIM(t.IdTipo))
                LEFT JOIN dbo.v_ta_unidad u ON LTRIM(RTRIM(ISNULL(a.IDUNIDAD, ''))) = LTRIM(RTRIM(u.IdUnidad))
                LEFT JOIN dbo.vt_proveedores p ON LTRIM(RTRIM(ISNULL(a.CUENTAPROVEEDOR, ''))) = LTRIM(RTRIM(p.CODIGO))
                WHERE (
                        @TextoLike = ''
                        OR ISNULL(a.DESCRIPCION, '') COLLATE Latin1_General_CI_AI LIKE @TextoLike
                        OR ISNULL(a.IDARTICULO, '') LIKE @TextoLike
                        OR ISNULL(a.CODIGOBARRA, '') LIKE @TextoLike
                      )
                  AND (@RubroCodigo = '' OR LTRIM(RTRIM(ISNULL(a.IDRUBRO, ''))) = @RubroCodigo)
                  AND (@MarcaCodigo = '' OR LTRIM(RTRIM(ISNULL(a.IDTIPO, ''))) = @MarcaCodigo)
                  AND (@ProveedorCodigo = '' OR LTRIM(RTRIM(ISNULL(a.CUENTAPROVEEDOR, ''))) = @ProveedorCodigo)
                  AND (@FamiliaCodigo = '' OR LEFT(LTRIM(RTRIM(ISNULL(a.IdFamilia, ''))), LEN(@FamiliaCodigo)) = @FamiliaCodigo)
                  AND (@Activo IS NULL OR CASE WHEN ISNULL(a.SUSPENDIDO, 0) = 0 THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END = @Activo)
                ), Pagina AS (
                    SELECT *, ROW_NUMBER() OVER(ORDER BY {orderByClause}) AS Fila FROM Datos
                )
                SELECT * FROM Pagina {paginacion};

                SELECT COUNT(*)
                FROM dbo.V_MA_ARTICULOS a
                WHERE (
                        @TextoLike = ''
                        OR ISNULL(a.DESCRIPCION, '') COLLATE Latin1_General_CI_AI LIKE @TextoLike
                        OR ISNULL(a.IDARTICULO, '') LIKE @TextoLike
                        OR ISNULL(a.CODIGOBARRA, '') LIKE @TextoLike
                      )
                  AND (@RubroCodigo = '' OR LTRIM(RTRIM(ISNULL(a.IDRUBRO, ''))) = @RubroCodigo)
                  AND (@MarcaCodigo = '' OR LTRIM(RTRIM(ISNULL(a.IDTIPO, ''))) = @MarcaCodigo)
                  AND (@ProveedorCodigo = '' OR LTRIM(RTRIM(ISNULL(a.CUENTAPROVEEDOR, ''))) = @ProveedorCodigo)
                  AND (@FamiliaCodigo = '' OR LEFT(LTRIM(RTRIM(ISNULL(a.IdFamilia, ''))), LEN(@FamiliaCodigo)) = @FamiliaCodigo)
                  AND (@Activo IS NULL OR CASE WHEN ISNULL(a.SUSPENDIDO, 0) = 0 THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END = @Activo);
                """;

            var parameters = new
            {
                TextoLike = SearchTextHelper.LikeContains(filters.Texto),
                RubroCodigo = (filters.RubroCodigo ?? string.Empty).Trim().ToUpperInvariant(),
                MarcaCodigo = (filters.MarcaCodigo ?? string.Empty).Trim().ToUpperInvariant(),
                ProveedorCodigo = (filters.ProveedorCodigo ?? string.Empty).Trim(),
                FamiliaCodigo = (filters.FamiliaCodigo ?? string.Empty).Trim(),
                filters.Activo,
                Skip = skip,
                PageSize = pageSize
            };

            await using var multi = await cn.QueryMultipleAsync(new CommandDefinition(sql, parameters, cancellationToken: token));
            var items = (await multi.ReadAsync<ArticuloGridItemDto>()).ToList();
            var total = await multi.ReadSingleAsync<int>();

            return new PagedResult<ArticuloGridItemDto>
            {
                Items = items,
                Total = total,
                PageNumber = pageNumber,
                PageSize = pageSize
            };
        }, "No se pudieron cargar los artículos.", ct);

    public Task<ArticuloDetailDto?> GetByIdAsync(string codigo, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetById", async token =>
        {
            var normalizado = (codigo ?? string.Empty).Trim();
            if (normalizado.Length == 0)
                return null;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var claseVenta = await LeerClasePrecioVentaAsync(cn, token);
            var precioOfertaSql = await ResolvePrecioOfertaSqlAsync(cn, token);
            var destino = await LeerColumnasDestinoAsync(cn, token);
            var visibilidadCarritoSql = await ArticulosCarritoWeb.DisponibleEnBaseAsync(cn, token)
                ? $"CONVERT(bit, CASE WHEN {ArticulosCarritoWeb.DisponibleSql} THEN 1 ELSE 0 END)"
                : "CONVERT(bit, NULL)";
            var usaTalleExpr = destino.UsaTalle ? "ISNULL(a.UsaTalle, 0)" : "0";
            // Mismo criterio que el salón (PuntoVentaSalonService.AsignarDestinosAsync): gana C, después B, después R.
            // Con talles (UsaTalle = 1) TalleDefault es el talle real: el destino queda null y no se toca al grabar.
            var usaTalleSql = $"CONVERT(bit, CASE WHEN {usaTalleExpr} <> 0 THEN 1 ELSE 0 END) AS UsaTalle,";
            var esquemaFormula = await LeerEsquemaFormulaAsync(cn, null, token);
            // Costo por fórmula solo si además tiene fórmula cargada (hay artículos con ActualizaCosto = 1 sin insumos).
            var costoPorFormulaSql = esquemaFormula.ActualizaCosto && esquemaFormula.TablaInsumos
                ? "CONVERT(bit, CASE WHEN ISNULL(a.ActualizaCosto, 0) = 1 AND EXISTS (SELECT 1 FROM dbo.V_MA_INSUMOS fi WHERE fi.IdArticulo = a.IDARTICULO) THEN 1 ELSE 0 END) AS CostoPorFormula,"
                : "CAST(0 AS bit) AS CostoPorFormula,";

            var sql = $"""
                SELECT TOP (1)
                    {DestinoPreparacionSql(destino)} AS DestinoPreparacion,
                    {usaTalleSql}
                    {costoPorFormulaSql}
                    {visibilidadCarritoSql} AS IncluirEnCarritoWeb,
                    LTRIM(RTRIM(a.IDARTICULO)) AS Codigo,
                    LTRIM(RTRIM(a.IDARTICULO)) AS CodigoOriginal,
                    ISNULL(LTRIM(RTRIM(a.CODIGOBARRA)), '') AS CodigoBarra,
                    ISNULL(a.DESCRIPCION, '') AS Descripcion,
                    ISNULL(LTRIM(RTRIM(a.IDRUBRO)), '') AS RubroCodigo,
                    ISNULL(r.Descripcion, '') AS RubroDescripcion,
                    ISNULL(LTRIM(RTRIM(a.IDTIPO)), '') AS MarcaCodigo,
                    ISNULL(t.Descripcion, '') AS MarcaDescripcion,
                    ISNULL(LTRIM(RTRIM(a.IDUNIDAD)), '') AS UnidadCodigo,
                    ISNULL(u.Descripcion, '') AS UnidadDescripcion,
                    ISNULL(LTRIM(RTRIM(a.CUENTAPROVEEDOR)), '') AS CuentaProveedor,
                    ISNULL(LTRIM(RTRIM(p.RAZON_SOCIAL)), '') AS CuentaProveedorNombre,
                    ISNULL(LTRIM(RTRIM(a.CodigoArtProveedor)), '') AS CodigoArtProveedor,
                    ISNULL(LTRIM(RTRIM(a.IdFamilia)), '') AS FamiliaCodigo,
                    ISNULL(a.Pesable, 0) AS Pesable,
                    ISNULL(a.Perecedero, 0) AS Perecedero,
                    CASE WHEN ISNULL(a.PideMedidas, 0) = 1 THEN 0 ELSE CONVERT(int, ROUND(ISNULL(a.Largo, 0), 0)) END AS DiasVencimiento,
                    ISNULL(a.PideMedidas, 0) AS PideMedidas,
                    ISNULL(a.USALOTE, 0) AS UsaLote,
                    ISNULL(a.COSTO, 0) AS Costo,
                    ISNULL(a.PRECIO{claseVenta}, 0) AS Precio,
                    -- Todas las clases: el UPDATE graba PRECIO1..8; sin leerlas, editar dejaba en 0 las no tocadas.
                    ISNULL(a.PRECIO1, 0) AS Precio1, ISNULL(a.PRECIO2, 0) AS Precio2, ISNULL(a.PRECIO3, 0) AS Precio3,
                    ISNULL(a.PRECIO4, 0) AS Precio4, ISNULL(a.PRECIO5, 0) AS Precio5, ISNULL(a.PRECIO6, 0) AS Precio6,
                    ISNULL(a.PRECIO7, 0) AS Precio7, ISNULL(a.PRECIO8, 0) AS Precio8,
                    {precioOfertaSql.Select},
                    ISNULL(a.UTILIDAD, 0) AS Utilidad,
                    ISNULL(LTRIM(RTRIM(a.POLITICAPRECIOS)), '') AS PoliticaPrecios,
                    ISNULL(a.TasaIVA, 0) AS TasaIva,
                    ISNULL(a.EXENTO, 0) AS Exento,
                    CASE WHEN ISNULL(a.SUSPENDIDO, 0) = 0 THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END AS Activo,
                    a.FHALTA AS FechaAlta
                FROM dbo.V_MA_ARTICULOS a
                LEFT JOIN dbo.v_ta_rubros r ON LTRIM(RTRIM(ISNULL(a.IDRUBRO, ''))) = LTRIM(RTRIM(r.IdRubro))
                LEFT JOIN dbo.v_ta_tipoArticulo t ON LTRIM(RTRIM(ISNULL(a.IDTIPO, ''))) = LTRIM(RTRIM(t.IdTipo))
                LEFT JOIN dbo.v_ta_unidad u ON LTRIM(RTRIM(ISNULL(a.IDUNIDAD, ''))) = LTRIM(RTRIM(u.IdUnidad))
                LEFT JOIN dbo.vt_proveedores p ON LTRIM(RTRIM(ISNULL(a.CUENTAPROVEEDOR, ''))) = LTRIM(RTRIM(p.CODIGO))
                {precioOfertaSql.Join}
                WHERE LTRIM(RTRIM(a.IDARTICULO)) = @Codigo;
                """;

            var rows = await cn.QueryAsync<ArticuloDetailDto>(new CommandDefinition(sql, new { Codigo = normalizado }, cancellationToken: token));
            var detalle = rows.FirstOrDefault();
            if (detalle is not null && await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT CASE WHEN OBJECT_ID(N'dbo.PROD_ARTICULO', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: token)) == 1)
                detalle.SectorProduccion = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
                    "SELECT TOP (1) LTRIM(RTRIM(Sector)) FROM dbo.PROD_ARTICULO WHERE LTRIM(RTRIM(Articulo)) = @Codigo;",
                    new { Codigo = normalizado }, cancellationToken: token)) ?? string.Empty;
            return detalle;
        }, "No se pudo cargar el artículo.", ct);

    public Task<string> GetNextCodigoAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("GetNextCodigo", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);

            var siguiente = await cn.ExecuteScalarAsync<long>(new CommandDefinition($"""
                SELECT ISNULL(MAX(v), 0) + 1
                FROM (
                    SELECT {SqlServerCompatibilidad.EnteroONull("IDARTICULO", bigint: true)} AS v
                    FROM dbo.V_MA_ARTICULOS
                ) x
                WHERE v IS NOT NULL;
                """, cancellationToken: token));

            return siguiente.ToString();
        }, "No se pudo calcular el próximo código de artículo.", ct);

    public Task<ArticuloLookupDataDto> GetLookupDataAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("GetLookupData", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);

            var rubros = await cn.QueryAsync<ArticuloLookupOptionDto>(new CommandDefinition(
                "SELECT LTRIM(RTRIM(IdRubro)) AS Codigo, ISNULL(Descripcion, '') AS Descripcion FROM dbo.v_ta_rubros ORDER BY Descripcion;",
                cancellationToken: token));
            var marcas = await cn.QueryAsync<ArticuloLookupOptionDto>(new CommandDefinition(
                "SELECT LTRIM(RTRIM(IdTipo)) AS Codigo, ISNULL(Descripcion, '') AS Descripcion FROM dbo.v_ta_tipoArticulo ORDER BY Descripcion;",
                cancellationToken: token));
            var unidades = await cn.QueryAsync<ArticuloLookupOptionDto>(new CommandDefinition(
                "SELECT LTRIM(RTRIM(IdUnidad)) AS Codigo, ISNULL(Descripcion, '') AS Descripcion FROM dbo.v_ta_unidad ORDER BY Descripcion;",
                cancellationToken: token));

            var claves = new List<string> { "PIVA", "MAESTROARTICULOCONIVA", "RETAIL", "ClasePrecioVenta", "CLASEPRECIOOFERTA", "OFERTAPORDESCUENTO", "UsaPerecederos" };
            claves.Add("UsaTareasEnArticulos");
            claves.Add("ARTICULOS_LOOKUP_MAX_RESULTADOS");
            claves.AddRange(Enumerable.Range(1, 8).Select(i => $"NOM_PCLASE{i}"));
            var cfg = await ReadConfigMapAsync(cn, claves, token);
            var esquemaFormula = await LeerEsquemaFormulaAsync(cn, null, token);
            var usaTareas = esquemaFormula.TablaInsumos && esquemaFormula.TablaTareas && esquemaFormula.TablaTareasCatalogo
                && ParseBool(Get(cfg, "UsaTareasEnArticulos"));
            var clasePrecioVenta = ArticuloPrecioVista.LeerClaseVenta(Get(cfg, "ClasePrecioVenta"));
            var politicas = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.V_TA_POLITICAPRECIOS', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: token)) == 1
                ? await PoliticasPreciosService.LeerAsync(cn, null, null, token) : [];
            var nombresPrecios = Enumerable.Range(1, 8)
                .Select(i => Get(cfg, $"NOM_PCLASE{i}").Trim())
                .ToList();

            var usaSector = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT CASE WHEN OBJECT_ID(N'dbo.PROD_ARTICULO', N'U') IS NULL THEN 0 ELSE 1 END;", cancellationToken: token)) == 1;

            return new ArticuloLookupDataDto
            {
                UsaEquivalencias = await ExisteTablaEquivalenciasAsync(cn, null, token),
                Rubros = rubros.ToList(),
                Marcas = marcas.ToList(),
                Unidades = unidades.ToList(),
                LookupMaxResultados = int.TryParse(Get(cfg, "ARTICULOS_LOOKUP_MAX_RESULTADOS"), out var maxLookup) && maxLookup > 0
                    ? maxLookup
                    : ArticuloLookupDataDto.DefaultLookupMaxResultados,
                TasaIvaDefault = ParseDecimal(Get(cfg, "PIVA")),
                PrecioIncluyeIva = ParseBool(Get(cfg, "MAESTROARTICULOCONIVA")),
                ModoRetail = ParseBool(Get(cfg, "RETAIL")),
                ClasePrecioVenta = clasePrecioVenta,
                NombresPrecios = nombresPrecios,
                Politicas = politicas,
                ClasePrecioOferta = int.TryParse(Get(cfg, "CLASEPRECIOOFERTA"), out var claseOferta) && claseOferta is >= 1 and <= 8 ? claseOferta : 0,
                OfertaPorDescuento = ParseBool(Get(cfg, "OFERTAPORDESCUENTO")),
                UsaPerecederos = ParseBool(Get(cfg, "UsaPerecederos")),
                UsaDestinoPreparacion = (await LeerColumnasDestinoAsync(cn, token)).TalleDefault,
                UsaVisibilidadCarritoWeb = await ArticulosCarritoWeb.DisponibleEnBaseAsync(cn, token),
                UsaFormula = esquemaFormula.TablaInsumos,
                UsaTareas = usaTareas,
                Tareas = usaTareas ? await LeerTareasAsync(cn, null, token) : [],
                Familias = (await GetFamiliasAsync(token)).ToList(),
                UsaSectorProduccion = usaSector,
                Sectores = usaSector ? await ProduccionSectorService.LeerSectoresAsync(cn, null, token) : [],
                SectorPorRubro = usaSector ? await ProduccionSectorService.LeerSectorPorRubroAsync(cn, token) : new(StringComparer.OrdinalIgnoreCase)
            };
        }, "No se pudieron cargar las referencias de artículos.", ct);

    public Task<IReadOnlyList<ArticuloLookupOptionDto>> SearchProveedoresAsync(string texto, CancellationToken ct = default)
        => ExecuteLoggedAsync("SearchProveedores", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);

            var like = SearchTextHelper.LikeContains(texto);
            var rows = await cn.QueryAsync<ArticuloLookupOptionDto>(new CommandDefinition("""
                SELECT TOP (20) LTRIM(RTRIM(CODIGO)) AS Codigo, ISNULL(RAZON_SOCIAL, '') AS Descripcion
                FROM dbo.vt_proveedores
                WHERE ISNULL(Dada_De_Baja, 0) = 0
                  AND (
                        @Like = ''
                        OR ISNULL(RAZON_SOCIAL, '') COLLATE Latin1_General_CI_AI LIKE @Like
                        OR ISNULL(CODIGO, '') LIKE @Like
                      )
                ORDER BY RAZON_SOCIAL;
                """, new { Like = like }, cancellationToken: token));
            return (IReadOnlyList<ArticuloLookupOptionDto>)rows.ToList();
        }, "No se pudieron buscar proveedores.", ct);

    public Task<string> GetImagenUrlAsync(string codigo, bool forzarRecarga = false, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetImagenUrl", async token =>
        {
            var normalizado = (codigo ?? string.Empty).Trim();
            if (normalizado.Length == 0)
                return string.Empty;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var ftpCodigoCta = await ResolveFtpCodigoCtaAsync(cn, token);
            if (string.IsNullOrWhiteSpace(ftpCodigoCta))
                return string.Empty;

            var idBase = sessionService.GetActiveSession()?.BaseId;
            return ArticuloImagenUrlHelper.BuildPublicImageUrl(ftpCodigoCta, normalizado, idBase, thumbnail: false, forzarRecarga: forzarRecarga);
        }, "No se pudo resolver la imagen del artículo.", ct);

    public Task<string> GetFtpCodigoCtaAsync(CancellationToken ct = default)
        => ExecuteLoggedAsync("GetFtpCodigoCta", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            return await ResolveFtpCodigoCtaAsync(cn, token);
        }, "No se pudo resolver el código de cliente FTP.", ct);

    public Task UploadImagenAsync(string codigo, byte[] contenido, string extension, CancellationToken ct = default)
        => ExecuteLoggedAsync("UploadImagen", async token =>
        {
            var normalizado = (codigo ?? string.Empty).Trim();
            if (normalizado.Length == 0)
                throw new InvalidOperationException("Falta el código del artículo.");
            if (contenido is null || contenido.Length == 0)
                throw new InvalidOperationException("La imagen está vacía.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var ftpCodigoCta = await ResolveFtpCodigoCtaAsync(cn, token);
            if (string.IsNullOrWhiteSpace(ftpCodigoCta))
                throw new InvalidOperationException("No se pudo determinar el código de cliente para subir la imagen (clave FTP_CODIGOCTA vacía y no se pudo resolver desde la base central).");

            var idBase = sessionService.GetActiveSession()?.BaseId;
            var ext = (extension ?? string.Empty).TrimStart('.').Trim().ToLowerInvariant();
            if (ext.Length == 0)
                ext = "jpg";

            // Mismos bytes para tamaño completo y thumbnail -- sin resize server-side, igual que hace
            // BaseMaestraImagenService.AsignarImagenesAsync para una asignación manual.
            await using (var full = new MemoryStream(contenido, writable: false))
                await imagenFtpService.SubirImagenAsync(ftpCodigoCta, idBase, normalizado, ext, full, thumbnail: false, token);
            await using (var thumb = new MemoryStream(contenido, writable: false))
                await imagenFtpService.SubirImagenAsync(ftpCodigoCta, idBase, normalizado, ext, thumb, thumbnail: true, token);

            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.V_MA_ARTICULOS SET ModificoImagen = 'S' WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;",
                new { Codigo = normalizado }, cancellationToken: token));
        }, "No se pudo subir la imagen del artículo.", ct);

    public async Task<string> SaveAsync(ArticuloSaveRequest request, CancellationToken ct = default)
        => (await GuardarConCascadaAsync(request, ct)).Codigo;

    public Task<ArticuloGuardadoResultado> GuardarConCascadaAsync(ArticuloSaveRequest request, CancellationToken ct = default)
        => ExecuteLoggedAsync("Save", async token =>
        {
            var resultado = await GuardarCoreAsync(request, simular: false, token);
            // Las búsquedas de artículos de Compras guardadas ya no reflejan el maestro.
            CompraCargaService.InvalidarCacheCandidatos();
            return resultado;
        }, "No se pudo guardar el artículo.", ct);

    /// <summary>Corre el grabado completo (con la cascada de costos) y lo deshace: muestra qué productos cambiarían.</summary>
    public Task<ArticuloCascadaResultado> PrevisualizarCascadaAsync(ArticuloSaveRequest request, CancellationToken ct = default)
        => ExecuteLoggedAsync("PrevisualizarCascada",
            async token => (await GuardarCoreAsync(request, simular: true, token)).Cascada,
            "No se pudo calcular cómo cambian los productos que usan este artículo.", ct);

    /// <param name="inspeccionSimulada">Solo pruebas: se llama con la transacción abierta antes de deshacer una simulación.</param>
    internal async Task<ArticuloGuardadoResultado> GuardarCoreAsync(ArticuloSaveRequest request, bool simular, CancellationToken token,
        Func<SqlConnection, SqlTransaction, Task>? inspeccionSimulada = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            var descripcion = (request.Descripcion ?? string.Empty).Trim();
            var codigoCrudo = (request.Codigo ?? string.Empty).Trim();
            if (codigoCrudo.Length == 0)
                throw new InvalidOperationException("Ingresá el código de artículo.");
            if (descripcion.Length == 0)
                throw new InvalidOperationException("Ingresá la descripción del artículo.");

            // Código-PK de texto (IDARTICULO nvarchar(25)): numérico a la derecha, alfanumérico a la
            // izquierda -- misma regla que el resto de los maestros del sistema (ver AGENTS.md).
            var codigo = CodigoPk.Format(codigoCrudo, 25);
            var codigoBarra = CodigoPk.Format(request.CodigoBarra, 25);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var esAlta = string.IsNullOrWhiteSpace(request.CodigoOriginal);
            if (esAlta)
            {
                var existe = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(1) FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;",
                    new { Codigo = codigoCrudo }, cancellationToken: token));
                if (existe > 0)
                    throw new InvalidOperationException($"Ya existe un artículo con el código {codigoCrudo}.");
            }

            var rubroCodigo = CodigoPk.Format(
                await ResolveOrCreateLookupCodeAsync(cn, "v_ta_rubros", "IdRubro", request.RubroCodigo, request.RubroDescripcion, token), 4);
            var marcaCodigo = CodigoPk.Format(
                await ResolveOrCreateLookupCodeAsync(cn, "v_ta_tipoArticulo", "IdTipo", request.MarcaCodigo, request.MarcaDescripcion, token), 4);
            var unidadCodigo = await ResolveOrCreateLookupCodeAsync(cn, "v_ta_unidad", "IdUnidad", request.UnidadCodigo, request.UnidadDescripcion, token);
            if (unidadCodigo.Length == 0)
                unidadCodigo = await ResolveOrCreateLookupCodeAsync(cn, "v_ta_unidad", "IdUnidad", "UD", "UNIDAD", token);
            unidadCodigo = CodigoPk.Format(unidadCodigo, 4);

            // Proveedor: puede quedar vacío, pero si tiene valor debe existir en vt_proveedores (es el
            // proveedor del artículo). "Artículo proveedor" en cambio es el código que ESE proveedor
            // usa para el producto -- texto libre, no se valida contra ninguna tabla.
            var cuentaProveedorCruda = (request.CuentaProveedor ?? string.Empty).Trim();
            var cuentaProveedor = string.Empty;
            if (cuentaProveedorCruda.Length > 0)
            {
                cuentaProveedor = CodigoPk.Format(cuentaProveedorCruda, 15);
                var existeProveedor = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(1) FROM dbo.vt_proveedores WHERE LTRIM(RTRIM(CODIGO)) = @Codigo;",
                    new { Codigo = cuentaProveedorCruda }, cancellationToken: token));
                if (existeProveedor == 0)
                    throw new InvalidOperationException($"El proveedor '{cuentaProveedorCruda}' no existe.");
            }

            // Familia: se valida y cambia solo si es otra que la que tiene (hay datos viejos con familias que ya no existen).
            var familiaPedida = request.FamiliaCodigo?.Trim();
            var familia = familiaPedida;
            if (!string.IsNullOrEmpty(familiaPedida))
            {
                var actual = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
                    "SELECT TOP (1) LTRIM(RTRIM(ISNULL(IdFamilia, ''))) FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;",
                    new { Codigo = codigoCrudo }, cancellationToken: token));
                if (!string.Equals(actual, familiaPedida, StringComparison.OrdinalIgnoreCase))
                    familia = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
                        "SELECT TOP (1) IdFamilia FROM dbo.V_TA_FAMILIAS WHERE LTRIM(RTRIM(IdFamilia)) = @Codigo;",
                        new { Codigo = familiaPedida }, cancellationToken: token))
                        ?? throw new InvalidOperationException("Elegí una familia existente.");
            }

            // Si no es exento y no tiene alícuota propia, toma la alícuota general (Cfg PIVA) -- misma
            // regla que CalcularUtlPrecio en FrmArtAlta.frm.
            var tasaIva = request.TasaIva;
            if (tasaIva <= 0 && !request.Exento)
                tasaIva = ParseDecimal(await ReadSingleConfigValueAsync(cn, "PIVA", token));

            // Política de precios: debe existir (Ma_art.frm: "La Politica informada no existe"). La aplica el trigger al grabar.
            var politica = (request.PoliticaPrecios ?? string.Empty).Trim();
            if (politica.Length > 0)
            {
                politica = CodigoPk.Format(politica, 4);
                var existePolitica = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(1) FROM dbo.V_TA_POLITICAPRECIOS WHERE LTRIM(RTRIM(CODIGO)) = LTRIM(RTRIM(@Codigo));",
                    new { Codigo = politica }, cancellationToken: token));
                if (existePolitica == 0)
                    throw new InvalidOperationException($"La política de precios '{politica.Trim()}' no existe.");
            }

            // Perecedero y días (Largo) solo con UsaPerecederos=SI; si no, no se tocan (VB6 los sigue manejando).
            var usaPerecederos = ParseBool(await ReadSingleConfigValueAsync(cn, "UsaPerecederos", token));
            if (usaPerecederos && request.Perecedero && request.DiasVencimiento is < 1 or > 3650)
                throw new InvalidOperationException("Ingresá los días de vencimiento del producto perecedero (entre 1 y 3650).");

            // Fórmula con "Calcular costo automáticamente": el costo del artículo es el de la fórmula. Se fija antes
            // del UPDATE principal para que el trigger aplique la política de precios sobre ese costo.
            if (request.Formula is { CostoAutomaticoVigente: true } formulaAuto)
                request.Costo = await CalcularCostoFormulaAsync(cn, codigoCrudo, formulaAuto, token);

            object Parametros(int desdeTrigger) => new
            {
                DesdeTrigger = desdeTrigger,
                UsaPerecederos = usaPerecederos,
                Perecedero = usaPerecederos && request.Perecedero,
                DiasVencimiento = (double)request.DiasVencimiento,
                Codigo = codigo,
                CodigoWhere = codigoCrudo,
                CodigoBarra = codigoBarra,
                Descripcion = descripcion,
                RubroCodigo = rubroCodigo,
                MarcaCodigo = marcaCodigo,
                UnidadCodigo = unidadCodigo,
                CuentaProveedor = cuentaProveedor,
                Familia = familia,
                FamiliaPedida = familiaPedida,
                CodigoArtProveedor = (request.CodigoArtProveedor ?? string.Empty).Trim(),
                request.Pesable,
                request.Costo,
                Precio = request.Precio,
                request.Precio1,
                request.Precio2,
                request.Precio3,
                request.Precio4,
                request.Precio5,
                request.Precio6,
                request.Precio7,
                request.Precio8,
                request.Utilidad,
                TasaIva = tasaIva,
                request.Exento,
                Politica = politica.Length == 0 ? null : politica,
                // Quién grabó: lo copian los triggers al historial de precios y al registro de cambios del maestro.
                Usuario = UsuarioQueGraba()
            };

            // Artículo y solapa "Listas" en una sola transacción: si falla una lista no queda el artículo a medias.
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            var valorAntes = esAlta ? null : await LeerValorArticuloAsync(cn, tx, codigoCrudo, token);
            async Task EscribirAsync(object prm)
            {
                if (esAlta)
                {
                    var insertSql = $"""
                        INSERT INTO dbo.V_MA_ARTICULOS
                            (IDARTICULO, CODIGOBARRA, DESCRIPCION, IDRUBRO, IDTIPO, IDUNIDAD, CUENTAPROVEEDOR,
                            CodigoArtProveedor, Pesable, COSTO, PRECIO1, PRECIO2, PRECIO3, PRECIO4, PRECIO5, PRECIO6, PRECIO7, PRECIO8, UTILIDAD, TasaIVA, EXENTO, SUSPENDIDO, FHALTA,
                            POLITICAPRECIOS, DesdeTrigger, Perecedero, Largo, Usuario, IdFamilia)
                        VALUES
                            (@Codigo, @CodigoBarra, @Descripcion, @RubroCodigo, @MarcaCodigo, @UnidadCodigo, @CuentaProveedor,
                             @CodigoArtProveedor, @Pesable, @Costo, @Precio1, @Precio2, @Precio3, @Precio4, @Precio5, @Precio6, @Precio7, @Precio8, @Utilidad, @TasaIva, @Exento, 0, GETDATE(),
                             @Politica, 0, @Perecedero, CASE WHEN @Perecedero = 1 THEN @DiasVencimiento ELSE NULL END, @Usuario, NULLIF(@Familia, N''));
                        """;
                    await cn.ExecuteAsync(new CommandDefinition(insertSql, prm, tx, cancellationToken: token));
                }
                else
                {
                    var original = request.CodigoOriginal!.Trim();
                    if (!string.Equals(original, codigoCrudo, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("El código de un artículo existente no se puede modificar.");

                    var updateSql = $"""
                        UPDATE dbo.V_MA_ARTICULOS
                        SET
                            CODIGOBARRA = @CodigoBarra,
                            DESCRIPCION = @Descripcion,
                            IDRUBRO = @RubroCodigo,
                            IDTIPO = @MarcaCodigo,
                            IDUNIDAD = @UnidadCodigo,
                            CUENTAPROVEEDOR = @CuentaProveedor,
                            CodigoArtProveedor = @CodigoArtProveedor,
                            IdFamilia = CASE WHEN @FamiliaPedida IS NULL OR LTRIM(RTRIM(ISNULL(IdFamilia, ''))) = @FamiliaPedida
                                             THEN IdFamilia ELSE NULLIF(@Familia, N'') END,
                            Pesable = @Pesable,
                            COSTO = @Costo,
                            PRECIO1 = @Precio1,
                            PRECIO2 = @Precio2,
                            PRECIO3 = @Precio3,
                            PRECIO4 = @Precio4,
                            PRECIO5 = @Precio5,
                            PRECIO6 = @Precio6,
                            PRECIO7 = @Precio7,
                            PRECIO8 = @Precio8,
                            UTILIDAD = @Utilidad,
                            TasaIVA = @TasaIva,
                            EXENTO = @Exento,
                            POLITICAPRECIOS = @Politica,
                            Usuario = @Usuario,
                            -- Perecedero comparte Largo con las medidas: con PideMedidas no se toca (Ma_art.frm oculta el check).
                            Perecedero = CASE WHEN @UsaPerecederos = 1 AND ISNULL(PideMedidas, 0) = 0 THEN @Perecedero ELSE Perecedero END,
                            Largo = CASE WHEN @UsaPerecederos = 1 AND @Perecedero = 1 AND ISNULL(PideMedidas, 0) = 0 THEN @DiasVencimiento ELSE Largo END,
                            -- Como Ma_art.frm al grabar: el trigger FMT_V_MA_ARTICULOS aplica la política y pasa los precios a las listas
                            -- (DesdeTrigger = 0). Con borrador de precios, la pasada real va con 1: los precios no cambian.
                            DesdeTrigger = @DesdeTrigger
                        WHERE LTRIM(RTRIM(IDARTICULO)) = @CodigoWhere;
                        """;
                    var affected = await cn.ExecuteAsync(new CommandDefinition(updateSql, prm, tx, cancellationToken: token));
                    if (affected == 0)
                        throw new InvalidOperationException("El artículo ya no existe en la base activa.");
                }

                if (request.Equivalencias is { } equivalencias)
                    await GuardarEquivalenciasAsync(cn, tx, codigo, equivalencias, token);

                if (request.Formula is not null)
                    await GuardarFormulaAsync(cn, tx, codigoCrudo, request.Formula, token);

                if (request.SectorProduccion is { } sector)
                    await ProduccionSectorService.GuardarDeArticuloAsync(cn, tx, codigoCrudo, sector, token);

                if (request.DestinoPreparacion is not null)
                {
                    var destinoNuevo = ArticuloDestinoPreparacion.Normalizar(request.DestinoPreparacion)
                        ?? throw new InvalidOperationException("Elegí un destino de preparación válido (cocina, barra, barra 2 o ninguno).");
                    await GrabarDestinoPreparacionAsync(cn, tx, codigoCrudo, destinoNuevo, token);
                }

                if (request.Listas is not null || (esAlta && request.IncluirEnTodasLasListas))
                {
                    var usuario = UsuarioQueGraba();
                    var idArticulo = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
                        "SELECT TOP (1) IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;",
                        new { Codigo = codigoCrudo }, tx, cancellationToken: token));
                    await ListasPreciosService.GuardarListasArticuloAsync(cn, tx, idArticulo, request, request.Listas,
                        esAlta && request.IncluirEnTodasLasListas, usuario, token);
                }
            }

            // "Todos los cambios van al borrador" (PreciosArticulosPorBorrador=SI), en edición: pasada A en un savepoint para ver
            // cómo quedarían los precios (trigger, política, listas); se deshace y la pasada real graba todo menos los precios
            // (que quedan como estaban, con DesdeTrigger = 1). Los precios nuevos van a V_MA_PRECIOS_BORRADOR. El alta va directo.
            var borrador = esAlta ? null : await ConfigBorradorAsync(cn, tx, token);
            var preciosAlBorrador = false;
            if (borrador is null)
            {
                await EscribirAsync(Parametros(0));
            }
            else
            {
                var idReal = await cn.ExecuteScalarAsync<string>(new CommandDefinition(
                    "SELECT TOP (1) IDARTICULO FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;",
                    new { Codigo = codigoCrudo }, tx, cancellationToken: token))
                    ?? throw new InvalidOperationException("El artículo ya no existe en la base activa.");
                var fotoAntes = await LeerValoresAsync(cn, tx, idReal, token);
                const string punto = "editor_borrador";
                tx.Save(punto);
                await EscribirAsync(Parametros(0));
                var fotoNueva = await LeerValoresAsync(cn, tx, idReal, token);
                tx.Rollback(punto);

                // Pasada real con los precios actuales; el formulario no se modifica (la vista previa usa el mismo objeto).
                var preciosForm = Enumerable.Range(1, 8).Select(PrecioClase).ToArray();
                var listasForm = (request.Listas ?? []).Select(l => (Lista: l, Precios: Enumerable.Range(1, 8).Select(l.Precio).ToArray(), l.Precio9, l.Precio10)).ToList();
                try
                {
                    for (var c = 1; c <= 8; c++)
                        PonerPrecioClase(c, fotoAntes.Maestro.GetValueOrDefault($"PRECIO{c}"));
                    foreach (var (lista, _, _, _) in listasForm)
                    {
                        var actual = fotoAntes.Listas.FirstOrDefault(x => string.Equals(x.Key.Trim(), lista.IdLista.Trim(), StringComparison.OrdinalIgnoreCase)).Value;
                        if (actual is null) continue; // lista nueva para el artículo: entra con sus precios
                        for (var c = 1; c <= 8; c++)
                            lista.SetPrecio(c, actual.GetValueOrDefault($"PRECIO{c}"));
                        lista.Precio9 = actual.GetValueOrDefault("PRECIO9") is var p9 && p9 != 0 ? p9 : lista.Precio9 is null ? null : 0;
                        lista.Precio10 = actual.GetValueOrDefault("PRECIO10") is var p10 && p10 != 0 ? p10 : lista.Precio10 is null ? null : 0;
                    }
                    await EscribirAsync(Parametros(1));
                }
                finally
                {
                    for (var c = 1; c <= 8; c++)
                        PonerPrecioClase(c, preciosForm[c - 1]);
                    foreach (var (lista, precios, p9, p10) in listasForm)
                    {
                        for (var c = 1; c <= 8; c++)
                            lista.SetPrecio(c, precios[c - 1]);
                        lista.Precio9 = p9;
                        lista.Precio10 = p10;
                    }
                }
                if (Math.Round(request.Costo, 2) != Math.Round(fotoAntes.Maestro.GetValueOrDefault("COSTO"), 2))
                    await cn.ExecuteAsync(new CommandDefinition(
                        "UPDATE dbo.V_MA_PRECIOS SET COSTO = @Costo, Usuario = @Usuario, DesdeTrigger = 1 WHERE IDARTICULO = @Id AND TIPOLISTA = 'V';",
                        new { Id = idReal, request.Costo, Usuario = UsuarioQueGraba() }, tx, cancellationToken: token));
                var (enMaestro, enListas) = await EscribirBorradorAsync(cn, tx, borrador, idReal, fotoAntes, fotoNueva, UsuarioQueGraba(), token);
                preciosAlBorrador = enMaestro || enListas > 0;
            }

            decimal PrecioClase(int c) => c switch
            {
                1 => request.Precio1, 2 => request.Precio2, 3 => request.Precio3, 4 => request.Precio4,
                5 => request.Precio5, 6 => request.Precio6, 7 => request.Precio7, _ => request.Precio8
            };
            void PonerPrecioClase(int c, decimal v)
            {
                switch (c)
                {
                    case 1: request.Precio1 = v; break;
                    case 2: request.Precio2 = v; break;
                    case 3: request.Precio3 = v; break;
                    case 4: request.Precio4 = v; break;
                    case 5: request.Precio5 = v; break;
                    case 6: request.Precio6 = v; break;
                    case 7: request.Precio7 = v; break;
                    default: request.Precio8 = v; break;
                }
            }

            // Si cambió el valor del artículo (costo o algún precio, por la ClasePr), se recalculan los productos que
            // lo usan como insumo, en la misma transacción.
            var cascada = new ArticuloCascadaResultado();
            if (valorAntes is not null && !string.Equals(valorAntes, await LeerValorArticuloAsync(cn, tx, codigoCrudo, token), StringComparison.Ordinal))
                cascada = await PropagarCostosAsync(cn, tx, [codigoCrudo], UsuarioQueGraba(), token);

            if (request.IncluirEnCarritoWeb is { } incluirEnCarrito)
                await ArticulosCarritoWeb.GuardarAsync(cn, tx, codigo, incluirEnCarrito, token);

            if (simular)
            {
                if (inspeccionSimulada is not null)
                    await inspeccionSimulada(cn, tx);
                await tx.RollbackAsync(token);
                return new ArticuloGuardadoResultado { Codigo = codigoCrudo, Cascada = cascada, PreciosAlBorrador = preciosAlBorrador };
            }
            await tx.CommitAsync(token);

            if (cascada.Cambios.Count > 0)
                await appEvents.LogAuditAsync(ModuleName, "CascadaCostos", "V_MA_ARTICULOS", codigoCrudo,
                    $"Cambio de valor de {codigoCrudo}: se recalcularon {cascada.Cambios.Count} producto(s) que lo usan como insumo{(cascada.AlBorrador ? " (precios al borrador)" : "")}.",
                    new { Origen = codigoCrudo, cascada.AlBorrador, Productos = cascada.Cambios.Select(c => new { c.Codigo, c.CostoAnterior, c.CostoNuevo }) },
                    CancellationToken.None);
            if (preciosAlBorrador)
                await appEvents.LogAuditAsync(ModuleName, "PreciosAlBorrador", "V_MA_PRECIOS_BORRADOR", codigoCrudo,
                    $"Los precios nuevos de {codigoCrudo} quedaron en el borrador de precios.", null, CancellationToken.None);
            return new ArticuloGuardadoResultado { Codigo = codigoCrudo, Cascada = cascada, PreciosAlBorrador = preciosAlBorrador };
        }

    /// <summary>Huella del valor del artículo (costo y PRECIO1..8) para saber si cambió y hay que propagar.</summary>
    internal static async Task<string?> LeerValorArticuloAsync(SqlConnection cn, SqlTransaction tx, string codigo, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
            SELECT TOP (1) CONCAT(CONVERT(decimal(18, 2), ISNULL(COSTO, 0)), '|',
                CONVERT(decimal(18, 2), ISNULL(PRECIO1, 0)), '|', CONVERT(decimal(18, 2), ISNULL(PRECIO2, 0)), '|',
                CONVERT(decimal(18, 2), ISNULL(PRECIO3, 0)), '|', CONVERT(decimal(18, 2), ISNULL(PRECIO4, 0)), '|',
                CONVERT(decimal(18, 2), ISNULL(PRECIO5, 0)), '|', CONVERT(decimal(18, 2), ISNULL(PRECIO6, 0)), '|',
                CONVERT(decimal(18, 2), ISNULL(PRECIO7, 0)), '|', CONVERT(decimal(18, 2), ISNULL(PRECIO8, 0)))
            FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;
            """, new { Codigo = codigo.Trim() }, tx, cancellationToken: ct));

    /// <summary>Qué columnas del destino de preparación tiene la base (no todas las bases tienen talles).</summary>
    private static async Task<(bool TalleDefault, bool UsaTalle)> LeerColumnasDestinoAsync(SqlConnection cn, CancellationToken ct, SqlTransaction? tx = null)
    {
        var fila = await cn.QuerySingleAsync<(int TalleDefault, int UsaTalle)>(new CommandDefinition("""
            SELECT
                CASE WHEN COL_LENGTH(N'dbo.V_MA_ARTICULOS', N'TalleDefault') IS NULL THEN 0 ELSE 1 END,
                CASE WHEN COL_LENGTH(N'dbo.V_MA_ARTICULOS', N'UsaTalle') IS NULL THEN 0 ELSE 1 END;
            """, transaction: tx, cancellationToken: ct));
        return (fila.TalleDefault == 1, fila.UsaTalle == 1);
    }

    private static string DestinoPreparacionSql((bool TalleDefault, bool UsaTalle) columnas)
        => columnas.TalleDefault
            ? $"""
                CASE WHEN {(columnas.UsaTalle ? "ISNULL(a.UsaTalle, 0)" : "0")} <> 0 THEN NULL
                     WHEN UPPER(ISNULL(a.TalleDefault, '')) LIKE '%C%' THEN 'C'
                     WHEN UPPER(ISNULL(a.TalleDefault, '')) LIKE '%B%' THEN 'B'
                     WHEN UPPER(ISNULL(a.TalleDefault, '')) LIKE '%R%' THEN 'R'
                     ELSE '' END
                """
            : "CAST(NULL AS varchar(1))";

    /// <summary>
    /// Graba el destino de preparación del salón en TalleDefault (C/B/R o vacío). No toca los artículos con
    /// talles (UsaTalle = 1): ahí TalleDefault es el talle por defecto. Devuelve false si no se grabó.
    /// </summary>
    private static async Task<bool> GrabarDestinoPreparacionAsync(SqlConnection cn, SqlTransaction tx, string codigo, string destino, CancellationToken ct)
    {
        var columnas = await LeerColumnasDestinoAsync(cn, ct, tx);
        if (!columnas.TalleDefault)
            return false;
        var filtroTalle = columnas.UsaTalle ? " AND ISNULL(UsaTalle, 0) = 0" : string.Empty;
        var afectadas = await cn.ExecuteAsync(new CommandDefinition(
            $"UPDATE dbo.V_MA_ARTICULOS SET TalleDefault = @Destino WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo{filtroTalle};",
            new { Destino = destino, Codigo = codigo.Trim() }, tx, cancellationToken: ct));
        return afectadas > 0;
    }

    private string UsuarioQueGraba()
        => appUserSession?.GetCurrentUserName().Trim() is { Length: > 0 } u ? (u.Length > 50 ? u[..50] : u) : "AlfaCore";

    public Task DeactivateAsync(string codigo, CancellationToken ct = default)
        => ExecuteLoggedAsync("Deactivate", async token =>
        {
            var normalizado = (codigo ?? string.Empty).Trim();
            if (normalizado.Length == 0)
                throw new InvalidOperationException("Falta el código del artículo a dar de baja.");

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.V_MA_ARTICULOS SET SUSPENDIDO = 1, Usuario = @Usuario WHERE LTRIM(RTRIM(IDARTICULO)) = @Codigo;",
                new { Codigo = normalizado, Usuario = UsuarioQueGraba() }, cancellationToken: token));
        }, "No se pudo dar de baja el artículo.", ct);

    public Task<ArticuloViewSettingsDto> GetViewSettingsAsync(string userName, CancellationToken ct = default)
        => ExecuteLoggedAsync("GetViewSettings", async token =>
        {
            if (string.IsNullOrWhiteSpace(userName))
                return CreateDefaultViewSettings();

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveConfigDetailColumnAsync(cn, token);
            var configKey = BuildViewConfigKey(userName);

            var sql = $"""
                SELECT TOP (1) ISNULL(VALOR, ''), ISNULL({detailColumn}, '')
                FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
                """;
            var row = await cn.QueryFirstOrDefaultAsync<(string Valor, string Aux)>(new CommandDefinition(
                sql, new { Clave = configKey }, cancellationToken: token));

            var raw = !string.IsNullOrWhiteSpace(row.Valor) ? row.Valor.Trim() : (row.Aux ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(raw))
                return CreateDefaultViewSettings();

            var parsed = JsonSerializer.Deserialize<ArticuloViewSettingsDto>(raw, JsonOptions);
            return NormalizeViewSettings(parsed);
        }, "No se pudo cargar la configuración de vista.", ct);

    public Task SaveViewSettingsAsync(string userName, ArticuloViewSettingsDto settings, CancellationToken ct = default)
        => ExecuteLoggedAsync("SaveViewSettings", async token =>
        {
            if (string.IsNullOrWhiteSpace(userName))
                throw new InvalidOperationException("No hay un usuario logueado para guardar la vista.");

            var normalized = NormalizeViewSettings(settings);
            var serialized = JsonSerializer.Serialize(normalized, JsonOptions);
            var (valor, valorAux) = serialized.Length > 150 ? (string.Empty, serialized) : (serialized, string.Empty);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var detailColumn = await ResolveConfigDetailColumnAsync(cn, token);
            var configKey = BuildViewConfigKey(userName);

            var sql = $"""
                UPDATE dbo.TA_CONFIGURACION
                SET VALOR = @Valor, {detailColumn} = @ValorAux, GRUPO = N'ARTICULOS', FechaHora_Modificacion = GETDATE()
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;

                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, {detailColumn}, GRUPO, FechaHora_Grabacion)
                    VALUES (@Clave, @Valor, @ValorAux, N'ARTICULOS', GETDATE());
                """;
            await cn.ExecuteAsync(new CommandDefinition(sql, new { Clave = configKey, Valor = valor, ValorAux = valorAux }, cancellationToken: token));
        }, "No se pudo guardar la configuración de vista.", ct);

    // ---- Helpers privados ----

    /// <summary>Arma el ORDER BY del listado a partir de la columna en la que el usuario hizo clic
    /// (ver ArticuloViewColumnKeys) -- lista blanca fija, nunca concatena SortBy directo al SQL. Sin
    /// columna reconocida, mantiene el orden por defecto (activos primero, por descripción).</summary>
    private static string BuildOrderByClause(string? sortBy, bool descending, int claseVenta)
    {
        var direction = descending ? "DESC" : "ASC";
        var key = (sortBy ?? string.Empty).Trim().ToLowerInvariant();
        var clase = ArticuloViewColumnKeys.LeerClase(key);
        var expression = key switch
        {
            ArticuloViewColumnKeys.Codigo =>
                $"CASE WHEN ({SqlServerCompatibilidad.EnteroONull("Codigo", bigint: true)}) IS NULL THEN 1 ELSE 0 END {direction}, {SqlServerCompatibilidad.EnteroONull("Codigo", bigint: true)}",
            ArticuloViewColumnKeys.CodigoBarra => "CodigoBarra",
            ArticuloViewColumnKeys.Descripcion => "Descripcion",
            ArticuloViewColumnKeys.Rubro => "RubroDescripcion",
            ArticuloViewColumnKeys.Marca => "MarcaDescripcion",
            ArticuloViewColumnKeys.Unidad => "UnidadDescripcion",
            ArticuloViewColumnKeys.Costo => "Costo",
            ArticuloViewColumnKeys.Precio => PrecioReferenciaSql(claseVenta),
            ArticuloViewColumnKeys.TasaIva => "TasaIva",
            ArticuloViewColumnKeys.Proveedor => "COALESCE(NULLIF(CuentaProveedorNombre, ''), CuentaProveedor)",
            ArticuloViewColumnKeys.CodigoArtProveedor => "CodigoArtProveedor",
            ArticuloViewColumnKeys.Pesable => "Pesable",
            ArticuloViewColumnKeys.CarritoWeb => "IncluirEnCarritoWeb",
            ArticuloViewColumnKeys.DestinoPreparacion => "DestinoPreparacion",
            ArticuloViewColumnKeys.Perecedero => "Perecedero",
            ArticuloViewColumnKeys.DiasVencimiento => "DiasVencimiento",
            ArticuloViewColumnKeys.Utilidad => "Utilidad",
            ArticuloViewColumnKeys.Politica => "PoliticaPrecios",
            ArticuloViewColumnKeys.Exento => "Exento",
            ArticuloViewColumnKeys.Estado => "Activo",
            _ when clase != 0 => $"Precio{clase}",
            _ => string.Empty
        };

        return expression.Length == 0
            ? "Activo DESC, Descripcion, Codigo"
            : $"{expression} {direction}, Codigo";
    }

    private static string PrecioReferenciaSql(int claseVenta)
        => $"COALESCE(NULLIF(Precio, 0), {string.Join(", ", ArticuloPrecioVista.Clases
            .Where(c => c != claseVenta).Select(c => $"CASE WHEN Precio{c} > 0 THEN Precio{c} END"))}, 0)";

    private static async Task<int> LeerClasePrecioVentaAsync(SqlConnection cn, CancellationToken ct)
        => ArticuloPrecioVista.LeerClaseVenta(await ReadSingleConfigValueAsync(cn, "ClasePrecioVenta", ct));

    private static async Task<(string Select, string Join)> ResolvePrecioOfertaSqlAsync(SqlConnection cn, CancellationToken ct)
    {
        if (!await SqlObjectExistsAsync(cn, "V_MA_PRECIOS", ct))
        {
            return ("CAST(NULL AS decimal(18,4)) AS PrecioOferta, CAST(NULL AS datetime) AS OfertaHasta", string.Empty);
        }

        var raw = await ReadSingleConfigValueAsync(cn, "CLASEPRECIOOFERTA", ct);
        if (!int.TryParse(raw, out var clase) || clase is < 1 or > 8)
        {
            return ("CAST(NULL AS decimal(18,4)) AS PrecioOferta, CAST(NULL AS datetime) AS OfertaHasta", string.Empty);
        }

        return ($"ISNULL(oferta.PrecioOferta, CAST(NULL AS decimal(18,4))) AS PrecioOferta, oferta.OfertaHasta",
            $"""
                OUTER APPLY
                (
                    SELECT TOP (1)
                        CASE
                            WHEN p.FhOfertaDesde IS NOT NULL
                             AND GETDATE() >= p.FhOfertaDesde
                             AND (p.FhOfertaHasta IS NULL OR GETDATE() <= p.FhOfertaHasta)
                            THEN NULLIF(p.Precio{clase}, 0)
                            ELSE NULL
                        END AS PrecioOferta,
                        CASE
                            WHEN p.FhOfertaDesde IS NOT NULL
                             AND GETDATE() >= p.FhOfertaDesde
                             AND (p.FhOfertaHasta IS NULL OR GETDATE() <= p.FhOfertaHasta)
                            THEN p.FhOfertaHasta
                            ELSE NULL
                        END AS OfertaHasta
                    FROM dbo.V_MA_PRECIOS p
                    WHERE LTRIM(RTRIM(ISNULL(p.IdArticulo, ''))) = LTRIM(RTRIM(a.IDARTICULO))
                      AND UPPER(LTRIM(RTRIM(ISNULL(p.TipoLista, 'V')))) = 'V'
                    ORDER BY
                        CASE WHEN LTRIM(RTRIM(ISNULL(p.IdLista, ''))) = '4' THEN 0 ELSE 1 END,
                        LTRIM(RTRIM(ISNULL(p.IdLista, '')))
                ) oferta
                """);
    }

    private static async Task<bool> SqlObjectExistsAsync(SqlConnection cn, string objectName, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(@ObjectName) IS NULL THEN 0 ELSE 1 END;",
            new { ObjectName = $"dbo.{objectName}" },
            cancellationToken: ct)) == 1;

    private static async Task<string> ReadSingleConfigValueAsync(SqlConnection cn, string clave, CancellationToken ct)
        => await cn.ExecuteScalarAsync<string>(new CommandDefinition(
            "SELECT TOP (1) ISNULL(LTRIM(RTRIM(VALOR)), '') FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;",
            new { Clave = clave.ToUpperInvariant() }, cancellationToken: ct)) ?? string.Empty;

    /// <summary>El "código de cuenta FTP" (clave TA_CONFIGURACION FTP_CODIGOCTA) es, en la práctica,
    /// el mismo `idcliente` de la base en la tabla central `bases` (confirmado contra una base real:
    /// FTP_CODIGOCTA='112010001' == bases.idcliente para esa misma base). Si la base activa nunca
    /// cargó esa clave a mano, la resolvemos desde ahí en vez de fallar -- así una base nueva no se
    /// queda sin imágenes solo por no tener ese dato duplicado en TA_CONFIGURACION.</summary>
    private async Task<string> ResolveFtpCodigoCtaAsync(SqlConnection cn, CancellationToken ct)
    {
        var configurado = await ReadSingleConfigValueAsync(cn, "FTP_CODIGOCTA", ct);
        if (!string.IsNullOrWhiteSpace(configurado))
            return configurado;

        var idBase = sessionService.GetActiveSession()?.BaseId;
        if (idBase is not > 0)
            return string.Empty;

        var baseCentral = await centralBasesService.GetByIdAsync(idBase.Value, ct);
        return baseCentral?.IdCliente ?? string.Empty;
    }

    private static async Task<Dictionary<string, string>> ReadConfigMapAsync(SqlConnection cn, IReadOnlyList<string> claves, CancellationToken ct, SqlTransaction? tx = null)
    {
        var rows = await cn.QueryAsync<(string Clave, string Valor)>(new CommandDefinition("""
            SELECT UPPER(LTRIM(RTRIM(CLAVE))) AS Clave, ISNULL(LTRIM(RTRIM(VALOR)), '') AS Valor
            FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN @Claves;
            """, new { Claves = claves }, tx, cancellationToken: ct));
        return rows.ToDictionary(r => r.Clave, r => r.Valor, StringComparer.OrdinalIgnoreCase);
    }

    private static string Get(IReadOnlyDictionary<string, string> valores, string clave)
        => valores.TryGetValue(clave, out var v) ? v : string.Empty;

    private static bool ParseBool(string? value)
    {
        var v = (value ?? string.Empty).Trim().ToUpperInvariant();
        return v is "1" or "S" or "SI" or "SÍ" or "TRUE" or "T" or "Y";
    }

    private static decimal ParseDecimal(string? value)
        => decimal.TryParse((value ?? string.Empty).Trim().Replace(",", "."),
            System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0m;

    /// <summary>Resuelve el código de Rubro/Marca/Unidad -- si viene un código que ya existe, se usa
    /// tal cual; si viene un código nuevo (tipeado a mano) se crea con ese código y la descripción
    /// dada; si no viene código, busca por descripción y si tampoco existe crea una fila nueva con el
    /// próximo código numérico (mismo criterio que ElCodigo() en FrmArtAlta.frm).</summary>
    private static async Task<string> ResolveOrCreateLookupCodeAsync(
        SqlConnection cn, string tableName, string idColumn, string? codigo, string? descripcion, CancellationToken ct)
    {
        var codigoLimpio = (codigo ?? string.Empty).Trim();
        var descripcionLimpia = (descripcion ?? string.Empty).Trim();

        if (codigoLimpio.Length > 0)
        {
            var existeCodigo = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT COUNT(1) FROM dbo.{tableName} WHERE LTRIM(RTRIM({idColumn})) = @Codigo;",
                new { Codigo = codigoLimpio }, cancellationToken: ct));
            if (existeCodigo > 0)
                return codigoLimpio;

            await cn.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO dbo.{tableName} ({idColumn}, Descripcion) VALUES (@Codigo, @Descripcion);",
                new { Codigo = codigoLimpio, Descripcion = descripcionLimpia.Length > 0 ? descripcionLimpia : codigoLimpio }, cancellationToken: ct));
            return codigoLimpio;
        }

        if (descripcionLimpia.Length == 0)
            return string.Empty;

        var existente = await cn.QueryFirstOrDefaultAsync<string>(new CommandDefinition(
            $"SELECT TOP (1) LTRIM(RTRIM({idColumn})) FROM dbo.{tableName} WHERE UPPER(LTRIM(RTRIM(Descripcion))) = @Descripcion;",
            new { Descripcion = descripcionLimpia.ToUpperInvariant() }, cancellationToken: ct));
        if (!string.IsNullOrWhiteSpace(existente))
            return existente;

        var maximo = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT ISNULL(MAX({SqlServerCompatibilidad.EnteroONull(idColumn)}), 0) FROM dbo.{tableName};",
            cancellationToken: ct));
        var nuevoCodigo = (maximo + 1).ToString().PadLeft(4, '0');

        await cn.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO dbo.{tableName} ({idColumn}, Descripcion) VALUES (@Codigo, @Descripcion);",
            new { Codigo = nuevoCodigo, Descripcion = descripcionLimpia }, cancellationToken: ct));
        return nuevoCodigo;
    }

    private static string BuildViewConfigKey(string userName)
    {
        var normalized = userName.Trim().ToUpperInvariant();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalized)));
        return $"USUVIEW-ARTICULOS-{hash[..24]}";
    }

    private static async Task<string> ResolveConfigDetailColumnAsync(SqlConnection cn, CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (1) name
            FROM sys.columns
            WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
              AND LOWER(name) IN (N'valoraux', N'valor_aux', N'descripcion')
            ORDER BY CASE WHEN LOWER(name) IN (N'valoraux', N'valor_aux') THEN 0 ELSE 1 END, name;
            """;
        var column = await cn.ExecuteScalarAsync<string>(new CommandDefinition(sql, cancellationToken: ct));
        return string.IsNullOrWhiteSpace(column) ? "DESCRIPCION" : column;
    }

    private static ArticuloViewSettingsDto CreateDefaultViewSettings() => ArticuloViewColumnKeys.CrearConfiguracionInicial();

    private static ArticuloViewSettingsDto NormalizeViewSettings(ArticuloViewSettingsDto? settings)
    {
        var defaults = CreateDefaultViewSettings();
        if (settings is null)
            return defaults;

        var incoming = settings.Columnas
            .Where(c => !string.IsNullOrWhiteSpace(c.Key))
            .GroupBy(c => c.Key.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        return new ArticuloViewSettingsDto
        {
            AgruparPor = settings.AgruparPor == ArticuloViewGroupKeys.Rubro ? ArticuloViewGroupKeys.Rubro : ArticuloViewGroupKeys.None,
            Vista = settings.Vista == ArticuloViewModeKeys.Kanban ? ArticuloViewModeKeys.Kanban : ArticuloViewModeKeys.Listado,
            Columnas = defaults.Columnas
                .Select(defaultCol => incoming.TryGetValue(defaultCol.Key, out var source)
                    ? new ArticuloViewColumnDto { Key = defaultCol.Key, Label = defaultCol.Label, Visible = source.Visible, Order = source.Order }
                    : defaultCol)
                .OrderBy(c => !incoming.ContainsKey(c.Key))
                .ThenBy(c => c.Order)
                .Select((c, i) => { c.Order = i; return c; })
                .ToList()
        };
    }

    private async Task<T> ExecuteLoggedAsync<T>(string action, Func<CancellationToken, Task<T>> operation, string userMessage, CancellationToken ct)
    {
        try
        {
            return await operation(ct);
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var incidentId = await appEvents.LogErrorAsync(ModuleName, action, ex, userMessage, null, AppEventSeverity.Error, ct);
            throw new AppUserFacingException(userMessage, incidentId, ex);
        }
    }

    private async Task ExecuteLoggedAsync(string action, Func<CancellationToken, Task> operation, string userMessage, CancellationToken ct)
        => await ExecuteLoggedAsync(action, async token =>
        {
            await operation(token);
            return true;
        }, userMessage, ct);
}
