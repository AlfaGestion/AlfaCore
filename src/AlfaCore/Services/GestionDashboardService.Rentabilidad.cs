using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class GestionDashboardService
{
    private const int MaxFilasRentabilidad = 1000;

    // Código, nombre tomado del grupo y nombre buscado por código, para cada agrupación.
    // Solo se usan estas expresiones fijas (nunca texto del usuario).
    private static (string Codigo, string NombreGrupo, string? NombreLookup) DimensionRentabilidad(string agrupacion) => agrupacion switch
    {
        VentasRentabilidadAgrupaciones.Rubro => ("r.IdRubro", "MAX(r.DescRubro)", null),
        VentasRentabilidadAgrupaciones.Cliente => ("r.Cuenta", "MAX(r.NombreCliente)", null),
        // Familia por nivel: el código de familia es jerárquico por prefijo de 2 dígitos (06, 0601, 060101...),
        // como en el Ranking de Ventas legacy. @LargoFamilia = 0 agrupa por la familia completa del artículo.
        VentasRentabilidadAgrupaciones.Familia => ("CASE WHEN @LargoFamilia > 0 THEN LEFT(r.IdFamilia, @LargoFamilia) ELSE r.IdFamilia END", "NULL",
            "(SELECT TOP 1 fj.Descripcion FROM dbo.vw_familias_jerarquia fj WHERE LTRIM(RTRIM(CONVERT(varchar(50), fj.IdFamilia))) = g.Codigo)"),
        VentasRentabilidadAgrupaciones.Marca => ("r.IdMarca", "NULL",
            "(SELECT TOP 1 t.Descripcion FROM dbo.V_TA_TipoArticulo t WHERE LTRIM(RTRIM(CONVERT(varchar(50), t.IdTipo))) = g.Codigo)"),
        VentasRentabilidadAgrupaciones.Proveedor => ("r.IdProveedor", "NULL",
            "(SELECT TOP 1 m.DESCRIPCION FROM dbo.MA_CUENTAS m WHERE LTRIM(RTRIM(m.CODIGO)) = g.Codigo)"),
        VentasRentabilidadAgrupaciones.Vendedor => ("r.IdVendedor", "NULL",
            "(SELECT TOP 1 v.Nombre FROM dbo.V_TA_VENDEDORES v WHERE LTRIM(RTRIM(CONVERT(varchar(50), v.IdVendedor))) = g.Codigo)"),
        // Categoría y zona salen de la ficha actual del cliente (VT_CLIENTES), igual que el Reporte de Ventas.
        VentasRentabilidadAgrupaciones.Categoria => ("r.IdCategoria", "NULL",
            "(SELECT TOP 1 c.Descripcion FROM dbo.V_TA_Categoria c WHERE LTRIM(RTRIM(CONVERT(varchar(50), c.IdCategoria))) = g.Codigo)"),
        VentasRentabilidadAgrupaciones.Zona => ("r.Zona", "NULL", null),
        _ => ("r.Articulo", "MAX(r.Descripcion)", null)
    };

    private static bool UsaFichaCliente(string agrupacion)
        => agrupacion is VentasRentabilidadAgrupaciones.Categoria or VentasRentabilidadAgrupaciones.Zona;

    /// <summary>
    /// Rentabilidad de ventas (venta neta, costo, utilidad y margen) agrupada por artículo, rubro, familia,
    /// marca, proveedor del artículo, cliente o vendedor. La venta es la misma de la pantalla Artículos
    /// (VT_DETALLEIVAPROFORMA, neto por renglón, NC restando) con los filtros y la regla de proformas del tablero.
    /// Costo: el guardado en el renglón (COSTO × cantidad, como el Ranking de Ventas legacy); si es 0 se estima
    /// con el costo actual del artículo cuando está en la moneda de ventas; si tampoco hay, la venta queda
    /// "sin costo" y no entra en la utilidad ni en el margen.
    /// </summary>
    public Task<VentasRentabilidadDto> GetVentasRentabilidadAsync(VentasDashboardFilters filters, string? agrupacion, int nivelFamilia = 0, CancellationToken ct = default)
        => ExecuteLoggedAsync("Ventas", "Rentabilidad", async token =>
        {
            filters ??= new VentasDashboardFilters();
            if (filters.FechaDesde > filters.FechaHasta)
                throw new AppUserFacingException("Revisá el período: la fecha desde es posterior a la fecha hasta.", "");

            var clave = VentasRentabilidadAgrupaciones.Normalizar(agrupacion);

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            var proformas = await IncluirProformasAsync(cn, filters, token);

            var sql = BuildRentabilidadSql(clave);

            static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            using var result = await cn.QueryMultipleAsync(new CommandDefinition(sql, new
            {
                IncluirProforma = proformas,
                FechaDesde = filters.FechaDesde?.Date,
                FechaHastaExclusive = filters.FechaHasta?.Date.AddDays(1),
                ClienteLike = Like(filters.Cliente),
                Usuario = Clean(filters.Usuario),
                Sucursales = JoinCodes(filters.UnidadesNegocio),
                TipoComprobante = Clean(filters.TipoComprobante),
                LargoFamilia = clave == VentasRentabilidadAgrupaciones.Familia ? Math.Clamp(nivelFamilia, 0, 10) * 2 : 0
            }, commandTimeout: 90, cancellationToken: token));

            var tot = await result.ReadSingleAsync<(decimal Venta, decimal VentaConCosto, decimal Costo, decimal VentaCostoEstimado, decimal VentaSinCosto, int Grupos, int LargoFamiliaMax)>();
            var filas = (await result.ReadAsync<VentasRentabilidadFilaDto>()).ToList();
            foreach (var f in filas)
                f.Participacion = tot.Venta == 0 ? 0 : f.Venta / tot.Venta;

            return new VentasRentabilidadDto
            {
                Agrupacion = clave,
                NivelFamilia = clave == VentasRentabilidadAgrupaciones.Familia ? Math.Clamp(nivelFamilia, 0, 10) : 0,
                NivelesFamilia = (tot.LargoFamiliaMax + 1) / 2,
                Filas = filas,
                Recortado = tot.Grupos > filas.Count,
                Venta = tot.Venta,
                VentaConCosto = tot.VentaConCosto,
                Costo = tot.Costo,
                VentaCostoEstimado = tot.VentaCostoEstimado,
                VentaSinCosto = tot.VentaSinCosto
            };
        }, "No se pudo cargar la rentabilidad de ventas. Reintentá la consulta.", ct);

    /// <summary>SQL de la rentabilidad (parámetro @LargoFamilia: 0 o 2 × nivel) para una agrupación ya normalizada (internal: lo usan los tests).</summary>
    internal static string BuildRentabilidadSql(string clave)
    {
        var (codigo, nombreGrupo, nombreLookup) = DimensionRentabilidad(clave);
        // Una sola ficha por cuenta: VT_CLIENTES puede repetir CTACODIGO y un JOIN duplicaría la venta.
        var fichaCliente = UsaFichaCliente(clave) ? """
                    OUTER APPLY (SELECT TOP (1) LTRIM(RTRIM(CONVERT(varchar(50), cl.IDCategoria))) AS IdCategoria, LTRIM(RTRIM(cl.ZONA)) AS Zona
                        FROM dbo.VT_CLIENTES cl WHERE LTRIM(RTRIM(cl.CTACODIGO)) = LTRIM(RTRIM(d.CUENTA)) ORDER BY cl.CODIGO) cli
            """ : "";
        var columnasCliente = UsaFichaCliente(clave)
            ? "ISNULL(cli.IdCategoria, '') AS IdCategoria, ISNULL(cli.Zona, '') AS Zona,"
            : "'' AS IdCategoria, '' AS Zona,";
        return $"""
                DECLARE @MonedaLocal varchar(10) = ISNULL((SELECT TOP (1) NULLIF(LTRIM(RTRIM(VALOR)), '') FROM dbo.TA_CONFIGURACION
                    WHERE UPPER(LTRIM(RTRIM(CLAVE))) = 'MONEDAVENTAS'), '1');

                SELECT d.TC, d.IDCOMPROBANTE,
                    LTRIM(RTRIM(CONVERT(varchar(50), d.Articulo))) AS Articulo, d.DESCRIPCION AS Descripcion,
                    ISNULL(LTRIM(RTRIM(CONVERT(varchar(50), d.IDRUBRO))), '') AS IdRubro, d.DescRubro,
                    ISNULL(LTRIM(RTRIM(CONVERT(varchar(50), a.IdFamilia))), '') AS IdFamilia,
                    ISNULL(LTRIM(RTRIM(CONVERT(varchar(50), a.IDTIPO))), '') AS IdMarca,
                    ISNULL(LTRIM(RTRIM(a.CUENTAPROVEEDOR)), '') AS IdProveedor,
                    ISNULL(LTRIM(RTRIM(d.CUENTA)), '') AS Cuenta, d.Nombre AS NombreCliente,
                    ISNULL(LTRIM(RTRIM(CONVERT(varchar(50), d.IdVendedor))), '') AS IdVendedor,
                    {columnasCliente}
                    ISNULL(d.ValorVenta, 0) AS Venta,
                    CASE WHEN d.TC IN ('NC', 'NCFP') THEN -ISNULL(d.Consumo, 0) ELSE ISNULL(d.Consumo, 0) END AS Cantidad,
                    CASE WHEN ISNULL(d.Costo, 0) <> 0 THEN 0
                         WHEN ISNULL(a.COSTO, 0) <> 0 AND ISNULL(NULLIF(LTRIM(RTRIM(CONVERT(varchar(10), a.Moneda))), ''), @MonedaLocal) = @MonedaLocal THEN 1
                         ELSE 2 END AS OrigenCosto,
                    CASE WHEN ISNULL(d.Costo, 0) <> 0 THEN d.Costo
                         WHEN ISNULL(a.COSTO, 0) <> 0 AND ISNULL(NULLIF(LTRIM(RTRIM(CONVERT(varchar(10), a.Moneda))), ''), @MonedaLocal) = @MonedaLocal
                             THEN CASE WHEN d.TC IN ('NC', 'NCFP') THEN -1 ELSE 1 END * ISNULL(d.Consumo, 0) * a.COSTO
                         ELSE 0 END AS Costo
                INTO #Rentabilidad
                FROM dbo.VT_DETALLEIVAPROFORMA d
                LEFT JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO = d.Articulo
                {fichaCliente}
                WHERE EXISTS (
                    SELECT 1 FROM (SELECT * FROM dbo.Libro_VentasConFP WHERE @IncluirProforma = 1 OR UPPER(LTRIM(RTRIM(ISNULL(TC, '')))) NOT IN ('FP', 'NCFP', 'CBFP')) l
                    WHERE l.TC = d.TC
                      AND l.IdComprobante = d.IDCOMPROBANTE
                      AND (@FechaDesde IS NULL OR l.FECHA >= @FechaDesde)
                      AND (@FechaHastaExclusive IS NULL OR l.FECHA < @FechaHastaExclusive)
                      AND (@ClienteLike IS NULL OR l.CUENTA LIKE @ClienteLike OR l.CABNOMBRE LIKE @ClienteLike)
                      AND (@Usuario IS NULL OR l.USUARIO_LOGEADO = @Usuario)
                      AND (@Sucursales IS NULL OR ',' + @Sucursales + ',' LIKE '%,' + LTRIM(RTRIM(CONVERT(varchar(50), l.UNEGOCIO))) + ',%')
                      AND (@TipoComprobante IS NULL OR l.TC = @TipoComprobante)
                );

                SELECT CONVERT(decimal(19,2), ISNULL(SUM(Venta), 0)) Venta,
                    CONVERT(decimal(19,2), ISNULL(SUM(CASE WHEN OrigenCosto < 2 THEN Venta ELSE 0 END), 0)) VentaConCosto,
                    CONVERT(decimal(19,2), ISNULL(SUM(Costo), 0)) Costo,
                    CONVERT(decimal(19,2), ISNULL(SUM(CASE WHEN OrigenCosto = 1 THEN Venta ELSE 0 END), 0)) VentaCostoEstimado,
                    CONVERT(decimal(19,2), ISNULL(SUM(CASE WHEN OrigenCosto = 2 THEN Venta ELSE 0 END), 0)) VentaSinCosto,
                    (SELECT COUNT(*) FROM (SELECT DISTINCT {codigo} c FROM #Rentabilidad r) g) Grupos,
                    ISNULL((SELECT MAX(LEN(LTRIM(RTRIM(CONVERT(varchar(50), fj.IdFamilia))))) FROM dbo.vw_familias_jerarquia fj), 0) LargoFamiliaMax
                FROM #Rentabilidad;

                SELECT TOP ({MaxFilasRentabilidad})
                    g.Codigo,
                    COALESCE(NULLIF(LTRIM(RTRIM({nombreLookup ?? "g.NombreGrupo"})), ''), NULLIF(g.Codigo, ''), 'Sin asignar') AS Nombre,
                    g.Cantidad, g.Venta, g.VentaConCosto, g.Costo, g.VentaCostoEstimado, g.VentaSinCosto, g.Comprobantes
                FROM (
                    SELECT
                        {codigo} AS Codigo,
                        {nombreGrupo} AS NombreGrupo,
                        CONVERT(decimal(19,4), SUM(r.Cantidad)) AS Cantidad,
                        CONVERT(decimal(19,2), SUM(r.Venta)) AS Venta,
                        CONVERT(decimal(19,2), SUM(CASE WHEN r.OrigenCosto < 2 THEN r.Venta ELSE 0 END)) AS VentaConCosto,
                        CONVERT(decimal(19,2), SUM(r.Costo)) AS Costo,
                        CONVERT(decimal(19,2), SUM(CASE WHEN r.OrigenCosto = 1 THEN r.Venta ELSE 0 END)) AS VentaCostoEstimado,
                        CONVERT(decimal(19,2), SUM(CASE WHEN r.OrigenCosto = 2 THEN r.Venta ELSE 0 END)) AS VentaSinCosto,
                        COUNT(DISTINCT r.TC + r.IDCOMPROBANTE) AS Comprobantes
                    FROM #Rentabilidad r
                    GROUP BY {codigo}
                ) g
                ORDER BY g.Venta DESC, g.Codigo;

                DROP TABLE #Rentabilidad;
            """;
    }
}
