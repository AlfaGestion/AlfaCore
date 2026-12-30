using System.Globalization;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Aplicación de una lista de proveedor al maestro de artículos, como la hace Interface_Art (Cmdiniciar_Click + CorrigeCosto):
///   - la columna de precio del proveedor es COSTO o PRECIO1..8 según ClasePrecioListaProv;
///   - RETAIL=SI: COSTO y PRECIO3 (seguro) se reconstruyen desde el precio de lista con los descuentos/recargos del artículo;
///   - RespetarMKUP=SI: las listas de venta recalculan su precio de venta sobre el costo nuevo con su utilidad;
///   - foto previa en V_MV_PreciosSnapshot (por transmisión) para anular exacto y novedad en V_MV_PreciosProvHis.
/// Todo dentro de la transacción que recibe. No hay altas ni listas de compra: eso queda fuera de esta etapa.
/// </summary>
internal sealed class CostosListaAplicador
{
    public sealed record Configuracion(bool Retail, bool RespetaMargen, int ClaseProveedor, int ClaseVenta, decimal IvaGeneral)
    {
        /// <summary>Columna del precio del proveedor en V_MA_ARTICULOS / V_MA_PRECIOS.</summary>
        public string ColumnaProveedor => ClaseProveedor == 0 ? "COSTO" : $"PRECIO{ClaseProveedor}";
    }

    public sealed class Articulo
    {
        public string Id { get; set; } = "";
        public decimal Costo { get; set; }
        public decimal Impuestos { get; set; }
        public decimal PorcSeguro { get; set; }
        public decimal Precio1 { get; set; }
        public decimal Precio2 { get; set; }
        public decimal Precio3 { get; set; }
        public decimal Precio4 { get; set; }
        public decimal Precio5 { get; set; }
        public decimal Precio6 { get; set; }
        public decimal Precio7 { get; set; }
        public decimal Precio8 { get; set; }
        public decimal Dto1 { get; set; } public decimal Dto2 { get; set; } public decimal Dto3 { get; set; }
        public decimal Dto4 { get; set; } public decimal Dto5 { get; set; } public decimal Dto6 { get; set; }
        public decimal Dto7 { get; set; } public decimal Dto8 { get; set; } public decimal Dto9 { get; set; }
        public decimal Rec1 { get; set; } public decimal Rec2 { get; set; } public decimal Rec3 { get; set; }
        public DateTime? DtoDesde { get; set; }
        public DateTime? DtoHasta { get; set; }
        public decimal TasaIva { get; set; }
        public bool Exento { get; set; }
        public decimal FactorUnidad { get; set; } = 1m;

        public decimal Precio(int clase) => clase switch
        {
            1 => Precio1, 2 => Precio2, 3 => Precio3, 4 => Precio4, 5 => Precio5, 6 => Precio6, 7 => Precio7, 8 => Precio8, _ => Costo
        };
    }

    public sealed record Resultado(bool Cambio, decimal CostoAnterior, decimal CostoNuevo, decimal PrecioProveedor, int ListasVentaActualizadas);

    /// <summary>Fórmula SQL del factor precio-por-unidad (CantidadEquivalente#(art, UD_CPRA, 1, IDUNIDAD) del legacy):
    /// el precio de la lista viene por la unidad de compra y el artículo se vende por su unidad base.
    /// Un coeficiente de un millón o más es un dato roto y se ignora.</summary>
    internal const string SqlFactorUnidad = """
        CONVERT(float, CASE
            WHEN LTRIM(RTRIM(ISNULL(a.UD_CPRA,''))) = '' OR LTRIM(RTRIM(a.UD_CPRA)) = LTRIM(RTRIM(ISNULL(a.IDUNIDAD,''))) THEN 1
            ELSE COALESCE(
                (SELECT TOP (1) 1.0 / e.COEFICIENTE FROM dbo.S_TA_EQUIV e
                  WHERE e.IDARTICULO = a.IDARTICULO AND e.COEFICIENTE > 0 AND e.COEFICIENTE < 1000000
                    AND LTRIM(RTRIM(e.IDUNIDAD)) = LTRIM(RTRIM(a.UD_CPRA)) AND LTRIM(RTRIM(e.IDUNIDAD_EQUIV)) = LTRIM(RTRIM(a.IDUNIDAD))),
                (SELECT TOP (1) e.COEFICIENTE FROM dbo.S_TA_EQUIV e
                  WHERE e.IDARTICULO = a.IDARTICULO AND e.COEFICIENTE > 0 AND e.COEFICIENTE < 1000000
                    AND LTRIM(RTRIM(e.IDUNIDAD)) = LTRIM(RTRIM(a.IDUNIDAD)) AND LTRIM(RTRIM(e.IDUNIDAD_EQUIV)) = LTRIM(RTRIM(a.UD_CPRA))),
                1) END)
        """;

    public static async Task<Configuracion> LeerConfiguracionAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
    {
        var cfg = await ConfiguracionSql.LeerAsync(cn, tx, ["RETAIL", "RespetarMKUP", "ClasePrecioListaProv", "ClasePrecioVenta", "PIVA"], ct);
        var retail = ConfiguracionSql.EsSi(cfg, "RETAIL");
        var clase = int.TryParse(ConfiguracionSql.Valor(cfg, "ClasePrecioListaProv"), out var c) && c is >= 0 and <= 8 ? c : 0;
        // Retail reconstruye el costo desde un precio de lista: sin clase configurada usa PRECIO1 (como CompraCargaService).
        if (retail && clase == 0) clase = 1;
        var venta = int.TryParse(ConfiguracionSql.Valor(cfg, "ClasePrecioVenta"), out var v) && v is >= 1 and <= 8 ? v : 4;
        var iva = decimal.TryParse(ConfiguracionSql.Valor(cfg, "PIVA").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) ? p : 21m;
        return new Configuracion(retail, retail && ConfiguracionSql.EsSi(cfg, "RespetarMKUP"), clase, venta, iva);
    }

    /// <summary>Descuento de la lista (TxtDescuento_&lt;lista&gt;): se resta del precio leído, como el cuadro de la solapa del legacy.</summary>
    public static async Task<decimal> LeerDescuentoListaAsync(SqlConnection cn, SqlTransaction? tx, string nombreLista, CancellationToken ct)
    {
        var cfg = await ConfiguracionSql.LeerAsync(cn, tx, ["TxtDescuento_" + nombreLista.Trim()], ct);
        return decimal.TryParse(ConfiguracionSql.Valor(cfg, "TxtDescuento_" + nombreLista.Trim()).Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : 0;
    }

    public static async Task<Articulo?> LeerArticuloAsync(SqlConnection cn, SqlTransaction? tx, string id, bool bloquear, CancellationToken ct)
    {
        var cols = (await cn.QueryAsync<string>(new CommandDefinition(
            "SELECT UPPER(name) FROM sys.columns WHERE object_id = OBJECT_ID('dbo.V_MA_ARTICULOS');", transaction: tx, cancellationToken: ct))).ToHashSet();
        string N(string col, string alias) => cols.Contains(col) ? $"CONVERT(decimal(18,4), ISNULL(a.{col}, 0)) {alias}" : $"CONVERT(decimal(18,4), 0) {alias}";
        string F(string col, string alias) => cols.Contains(col)
            ? $"CASE WHEN ISDATE(CONVERT(varchar(30), a.{col}, 121)) = 1 THEN CONVERT(datetime, a.{col}) END {alias}"
            : $"CONVERT(datetime, NULL) {alias}";
        var campos = new List<string> { "a.IDARTICULO Id", N("COSTO", "Costo"), N("IMPUESTOS", "Impuestos"), N("PORCSEGURO", "PorcSeguro"), N("TASAIVA", "TasaIva"),
            cols.Contains("EXENTO") ? "CONVERT(bit, ISNULL(a.EXENTO, 0)) Exento" : "CONVERT(bit, 0) Exento",
            F("FHDTODESDE", "DtoDesde"), F("FHDTOHASTA", "DtoHasta") };
        for (var i = 1; i <= 8; i++) campos.Add(N("PRECIO" + i, "Precio" + i));
        for (var i = 1; i <= 9; i++) campos.Add(N("DTO" + i, "Dto" + i));
        for (var i = 1; i <= 3; i++) campos.Add(N("REC" + i, "Rec" + i));
        campos.Add(cols.Contains("UD_CPRA") && cols.Contains("IDUNIDAD") ? SqlFactorUnidad + " FactorUnidad" : "CONVERT(float, 1) FactorUnidad");
        var hint = bloquear ? " WITH (UPDLOCK)" : "";
        return await cn.QuerySingleOrDefaultAsync<Articulo>(new CommandDefinition(
            $"SELECT {string.Join(", ", campos)} FROM dbo.V_MA_ARTICULOS a{hint} WHERE a.IDARTICULO = @id;", new { id }, tx, cancellationToken: ct));
    }

    /// <summary>Próximo número de transmisión tipo 'P' (el mismo contador que usa Interface_Art) y su fila de registro.</summary>
    public static async Task<int> CrearTransmisionAsync(SqlConnection cn, SqlTransaction tx, string usuario, string archivo, string lista, CancellationToken ct)
    {
        var nro = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT ISNULL(MAX(Transmision), 0) + 1 FROM dbo.MV_Transmisiones WITH (UPDLOCK, HOLDLOCK) WHERE Tipo = 'P';", transaction: tx, cancellationToken: ct));
        await cn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO dbo.MV_Transmisiones (Tipo, Transmision, Fecha, Hora, Responsable_Recepcion, Ubicacion_Archivo, Anulado, Observaciones)
            VALUES ('P', @nro, CONVERT(date, GETDATE()), CONVERT(varchar(5), GETDATE(), 108), @usuario, @archivo, 0, @lista);
            """, new { nro, usuario = Recortar(usuario, 100), archivo = Recortar(archivo, 100), lista = Recortar(lista, 50) }, tx, cancellationToken: ct));
        return nro;
    }

    public static Task CerrarTransmisionAsync(SqlConnection cn, SqlTransaction tx, int nro, int actualizados, int leidos, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition(
            "UPDATE dbo.MV_Transmisiones SET Registros_Recibidos = @actualizados, Registros_enviados = @leidos WHERE Tipo = 'P' AND Transmision = @nro;",
            new { nro, actualizados, leidos }, tx, cancellationToken: ct));

    /// <summary>Foto de precios del artículo y de todas sus listas ANTES de tocarlo (una sola vez por transmisión).</summary>
    public static Task FotoAntesAsync(SqlConnection cn, SqlTransaction tx, int nro, string id, string usuario, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            IF NOT EXISTS (SELECT 1 FROM dbo.V_MV_PreciosSnapshot WHERE Transmision = @nro AND IdArticulo = @id)
            BEGIN
                INSERT INTO dbo.V_MV_PreciosSnapshot (Transmision, IdArticulo, IdLista, TipoLista, Costo, Impuestos, Precio1, Precio2, Precio3, Precio4, Precio5, Precio6, Precio7, Precio8, Utilidad, TasaIVA, FhUltimoCosto, Usuario)
                SELECT @nro, IDARTICULO, '', '', COSTO, IMPUESTOS, PRECIO1, PRECIO2, PRECIO3, PRECIO4, PRECIO5, PRECIO6, PRECIO7, PRECIO8, UTILIDAD, TASAIVA, FHULTIMOCOSTO, @usuario
                FROM dbo.V_MA_ARTICULOS WHERE IDARTICULO = @id;
                INSERT INTO dbo.V_MV_PreciosSnapshot (Transmision, IdArticulo, IdLista, TipoLista, Costo, Impuestos, Precio1, Precio2, Precio3, Precio4, Precio5, Precio6, Precio7, Precio8, Utilidad, TasaIVA, FhUltimoCosto, Usuario)
                SELECT @nro, IDARTICULO, ISNULL(IDLISTA, ''), ISNULL(TIPOLISTA, ''), COSTO, NULL, PRECIO1, PRECIO2, PRECIO3, PRECIO4, PRECIO5, PRECIO6, PRECIO7, PRECIO8, UTILIDAD, NULL, NULL, @usuario
                FROM dbo.V_MA_PRECIOS WHERE IDARTICULO = @id;
            END
            """, new { nro, id, usuario = Recortar(usuario, 50) }, tx, cancellationToken: ct));

    /// <summary>
    /// Aplica el precio de lista (ya multiplicado por el factor de unidad y con el descuento de la lista) a un artículo.
    /// Devuelve Cambio=false si nada se modificaría (no se toma foto ni se escribe).
    /// </summary>
    public static async Task<Resultado> AplicarAsync(SqlConnection cn, SqlTransaction tx, Configuracion cfg, Articulo a, decimal precioLista, int transmision,
        string usuario, DateTime hoy, CancellationToken ct)
    {
        if (cfg.Retail && cfg.ClaseProveedor == 3)
            throw new InvalidOperationException("Con RETAIL la clase de precio del proveedor no puede ser 3: PRECIO3 guarda el seguro.");
        var columna = cfg.ColumnaProveedor;
        var precio = Math.Round(precioLista, 4, MidpointRounding.AwayFromZero);
        var actual = a.Precio(cfg.ClaseProveedor);
        // Como el legacy: cambia si difiere más de un centavo a dos decimales.
        var precioCambia = Math.Abs(R2(actual) - R2(precio)) > 0.01m;

        decimal costoNuevo = a.Costo, p3Nuevo = a.Precio3;
        var costoCambia = false;
        if (cfg.Retail)
        {
            var datos = new CostoListaProveedor.Datos
            {
                Impuestos = a.Impuestos, PorcSeguro = a.PorcSeguro, Precio2 = a.Precio2, Precio3 = a.Precio3,
                Dto = [a.Dto1, a.Dto2, a.Dto3, a.Dto4, a.Dto5, a.Dto6, a.Dto7, a.Dto8, a.Dto9],
                Rec = [a.Rec1, a.Rec2, a.Rec3], DtoDesde = a.DtoDesde, DtoHasta = a.DtoHasta
            };
            (costoNuevo, p3Nuevo) = CostoListaProveedor.Calcular(precio, datos, hoy);
            // Mismo umbral que el precio: una diferencia de un centavo es redondeo del maestro, no un cambio de costo.
            costoCambia = Math.Abs(costoNuevo - a.Costo) > 0.01m || Math.Abs(p3Nuevo - a.Precio3) > 0.01m;
        }
        else
        {
            costoCambia = cfg.ClaseProveedor == 0 && precioCambia;
            if (cfg.ClaseProveedor == 0) costoNuevo = precio;
        }

        if (!precioCambia && !costoCambia)
            return new Resultado(false, a.Costo, a.Costo, precio, 0);

        await FotoAntesAsync(cn, tx, transmision, a.Id, usuario, ct);
        var listas = 0;

        if (cfg.Retail)
        {
            // DESDETRIGGER=1: el cálculo ya está hecho acá, el trigger del maestro no debe repetirlo ni pisarlo.
            await cn.ExecuteAsync(new CommandDefinition($"""
                UPDATE dbo.V_MA_ARTICULOS
                SET {columna} = @precio, PRECIO3 = @p3, COSTO = @costo, Usuario = @usuario, DESDETRIGGER = 1
                    {(precioCambia ? ", FHULTIMOCOSTO = GETDATE()" : "")}
                WHERE IDARTICULO = @id;
                """, new { precio, p3 = p3Nuevo, costo = costoNuevo, usuario = Recortar(usuario, 50), id = a.Id }, tx, cancellationToken: ct));

            var ventas = (await cn.QueryAsync<ListaVenta>(new CommandDefinition($"""
                SELECT ISNULL(IDLISTA, '') IdLista, CONVERT(decimal(18,4), ISNULL(UTILIDAD, 0)) Utilidad, CONVERT(bit, ISNULL(CONIVA, 0)) ConIva,
                       CONVERT(decimal(18,4), ISNULL(PRECIO{cfg.ClaseVenta}, 0)) Precio
                FROM dbo.V_MA_PRECIOS WHERE IDARTICULO = @id AND TIPOLISTA = 'V';
                """, new { id = a.Id }, tx, cancellationToken: ct))).ToList();
            foreach (var l in ventas)
            {
                var sets = $"{columna} = @precio, COSTO = @costo, PRECIO3 = @p3";
                var prm = new DynamicParameters(new { precio, costo = costoNuevo, p3 = p3Nuevo, usuario = Recortar(usuario, 50), id = a.Id, lista = l.IdLista });
                if (cfg.RespetaMargen)
                {
                    var venta = PrecioVenta(costoNuevo, l.Utilidad, l.ConIva, a, cfg.IvaGeneral);
                    sets += $", PRECIO{cfg.ClaseVenta} = @venta";
                    prm.Add("venta", venta);
                }
                await cn.ExecuteAsync(new CommandDefinition(
                    $"UPDATE dbo.V_MA_PRECIOS SET {sets}, Usuario = @usuario, DESDETRIGGER = 1 WHERE IDARTICULO = @id AND TIPOLISTA = 'V' AND ISNULL(IDLISTA, '') = @lista;",
                    prm, tx, cancellationToken: ct));
                listas++;
            }
        }
        else
        {
            // Sin retail el maestro recalcula sus precios al grabar (DESDETRIGGER=0), como el legacy.
            await cn.ExecuteAsync(new CommandDefinition($"""
                UPDATE dbo.V_MA_ARTICULOS
                SET {columna} = @precio, FHULTIMOCOSTO = GETDATE(), Usuario = @usuario, DESDETRIGGER = 0
                WHERE IDARTICULO = @id;
                """, new { precio, usuario = Recortar(usuario, 50), id = a.Id }, tx, cancellationToken: ct));
            if (precioCambia)
                listas += await cn.ExecuteAsync(new CommandDefinition(
                    $"UPDATE dbo.V_MA_PRECIOS SET {columna} = @precio, Usuario = @usuario, DESDETRIGGER = 0 WHERE IDARTICULO = @id AND TIPOLISTA = 'V';",
                    new { precio, usuario = Recortar(usuario, 50), id = a.Id }, tx, cancellationToken: ct));
        }

        if (precioCambia)
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.V_MV_PreciosProvHis (Tipo, FechaHora, IdArticulo, PrecioProv, PrecioProvAnt, Transmision)
                VALUES ('M', GETDATE(), @id, @precio, @anterior, @nro);
                """, new { id = a.Id, precio, anterior = actual, nro = transmision }, tx, cancellationToken: ct));

        return new Resultado(true, a.Costo, costoNuevo, precio, listas);
    }

    /// <summary>Restaura maestro y listas desde la foto de la transmisión (AnularDesdeFoto del legacy). Devuelve los artículos restaurados.</summary>
    public static async Task<List<string>> RestaurarDesdeFotoAsync(SqlConnection cn, SqlTransaction tx, int nro, CancellationToken ct)
    {
        var ids = (await cn.QueryAsync<string>(new CommandDefinition(
            "SELECT IdArticulo FROM dbo.V_MV_PreciosSnapshot WHERE Transmision = @nro AND IdLista = '';", new { nro }, tx, cancellationToken: ct))).ToList();
        foreach (var id in ids)
        {
            // Artículo por artículo: la base bloquea los UPDATE masivos de precios (TR_BlockMassUpdate_Precios).
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE A SET COSTO = S.Costo, IMPUESTOS = S.Impuestos, PRECIO1 = S.Precio1, PRECIO2 = S.Precio2, PRECIO3 = S.Precio3, PRECIO4 = S.Precio4,
                    PRECIO5 = S.Precio5, PRECIO6 = S.Precio6, PRECIO7 = S.Precio7, PRECIO8 = S.Precio8, UTILIDAD = S.Utilidad, TASAIVA = S.TasaIVA, DESDETRIGGER = 1
                FROM dbo.V_MA_ARTICULOS A JOIN dbo.V_MV_PreciosSnapshot S ON S.IdArticulo = A.IDARTICULO AND S.Transmision = @nro AND S.IdLista = ''
                WHERE A.IDARTICULO = @id;
                -- el trigger pone FhUltimoCosto = hoy al cambiar el costo: se devuelve la fecha original
                UPDATE A SET FHULTIMOCOSTO = S.FhUltimoCosto, DESDETRIGGER = 1
                FROM dbo.V_MA_ARTICULOS A JOIN dbo.V_MV_PreciosSnapshot S ON S.IdArticulo = A.IDARTICULO AND S.Transmision = @nro AND S.IdLista = ''
                WHERE A.IDARTICULO = @id;
                UPDATE P SET COSTO = S.Costo, PRECIO1 = S.Precio1, PRECIO2 = S.Precio2, PRECIO3 = S.Precio3, PRECIO4 = S.Precio4, PRECIO5 = S.Precio5,
                    PRECIO6 = S.Precio6, PRECIO7 = S.Precio7, PRECIO8 = S.Precio8, UTILIDAD = S.Utilidad, DESDETRIGGER = 1
                FROM dbo.V_MA_PRECIOS P JOIN dbo.V_MV_PreciosSnapshot S ON S.IdArticulo = P.IDARTICULO AND S.IdLista = ISNULL(P.IDLISTA, '')
                    AND S.TipoLista = ISNULL(P.TIPOLISTA, '') AND S.Transmision = @nro
                WHERE P.IDARTICULO = @id AND S.IdLista <> '';
                """, new { nro, id }, tx, cancellationToken: ct));
        }
        return ids;
    }

    public static Task MarcarTransmisionAnuladaAsync(SqlConnection cn, SqlTransaction tx, int nro, string usuario, CancellationToken ct)
        => cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.MV_Transmisiones SET Anulado = 1,
                Observaciones = LEFT('ANULA ' + @usuario + ' ' + CONVERT(varchar(10), GETDATE(), 103), 500)
            WHERE Tipo = 'P' AND Transmision = @nro;
            """, new { nro, usuario = Recortar(usuario, 30) }, tx, cancellationToken: ct));

    private sealed class ListaVenta
    {
        public string IdLista { get; set; } = "";
        public decimal Utilidad { get; set; }
        public bool ConIva { get; set; }
        public decimal Precio { get; set; }
    }

    /// <summary>CalPorcUtilidad(..., pCalUtilidad:=False) del legacy: costo + utilidad, más IVA si la lista lo incluye. Sin utilidad queda el costo.</summary>
    internal static decimal PrecioVenta(decimal costo, decimal utilidad, bool listaConIva, Articulo a, decimal ivaGeneral)
    {
        if (utilidad == 0) return Math.Round(costo, 4, MidpointRounding.AwayFromZero);
        var neto = costo * (utilidad / 100m + 1m);
        if (listaConIva && !a.Exento)
        {
            var iva = a.TasaIva > 0 ? a.TasaIva : ivaGeneral;
            neto *= 1m + iva / 100m;
        }
        return Math.Round(neto, 4, MidpointRounding.AwayFromZero);
    }

    private static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    private static string Recortar(string s, int max) => (s ?? string.Empty).Length > max ? s![..max] : s ?? string.Empty;
}
