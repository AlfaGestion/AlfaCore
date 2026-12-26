using AlfaCore.Common;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Qué hizo <see cref="IStockComprobanteService.RegistrarAsync"/> con un comprobante.</summary>
/// <param name="Registrado">true si grabó filas en V_MV_STOCK.</param>
/// <param name="Motivo">Por qué no grabó (vacío si grabó).</param>
/// <param name="Filas">Filas del comprobante (una por línea).</param>
/// <param name="FilasInsumos">Filas del PE con los insumos de las fórmulas.</param>
/// <param name="PeComprobante">Número del PE de insumos ("" si no hubo).</param>
public sealed record StockComprobanteResultado(bool Registrado, string Motivo, int Filas, int FilasInsumos, string PeComprobante)
{
    public static StockComprobanteResultado Omitido(string motivo) => new(false, motivo, 0, 0, "");
}

/// <summary>
/// Stock de un comprobante de ventas ya grabado (V_MV_CPTE + V_MV_CPTEINSUMOS), como ClsCmnCptes.ActualizaStock del legacy:
/// una fila en V_MV_STOCK por línea, con el signo de V_TA_CPTE.ES, y un único PE con los insumos de las fórmulas
/// (un solo nivel) enlazado a la venta por TC_Origen / IdComprobante_Origen. Es idempotente: si el comprobante ya tiene stock no
/// graba de nuevo. Un artículo con PROCEDENCIA = PRODUCCION no descarga insumos, y los que no controlan stock no se registran.
/// </summary>
public interface IStockComprobanteService
{
    /// <summary>
    /// Insumos (PE) de las filas de stock que una carga de Ventas o Compras acaba de grabar, dentro de su misma transacción.
    /// Solo si la clave del circuito (STOCK_INSUMOS_CARGA_VENTAS / _COMPRAS) está en SI; sin ella no hace nada.
    /// </summary>
    Task<StockComprobanteResultado> RegistrarInsumosCargaAsync(SqlConnection cn, SqlTransaction tx, string circuito, string tc, string idComprobante, CancellationToken ct = default);

    /// <summary>
    /// Graba el stock del comprobante en su propia transacción (la conexión no debe tener otra abierta) o, si se pasa <paramref name="transaccion"/>,
    /// dentro de esa y sin confirmarla (pruebas con rollback, o un llamador que ya está en transacción).
    /// Los errores se propagan: el que llama decide si frenan o no la operación.
    /// Con <paramref name="fechaReparto"/> lo descarga una guía de carga: sale con esa fecha y sin mirar POS_MUEVE_STOCK ni DescargaStockRemitos.
    /// </summary>
    Task<StockComprobanteResultado> RegistrarAsync(SqlConnection cn, string tc, string idComprobante, string? unidadNegocio, CancellationToken ct = default, SqlTransaction? transaccion = null,
        string? tcOrigen = null, string? comprobanteOrigen = null, DateTime? fechaReparto = null);
}

public sealed class StockComprobanteService : IStockComprobanteService
{
    private const int TimeoutSegundos = 60;

    public async Task<StockComprobanteResultado> RegistrarAsync(SqlConnection cn, string tc, string idComprobante, string? unidadNegocio, CancellationToken ct = default, SqlTransaction? transaccion = null,
        string? tcOrigen = null, string? comprobanteOrigen = null, DateTime? fechaReparto = null)
    {
        tc = (tc ?? "").Trim();
        var id = (idComprobante ?? "").Trim();
        if (tc.Length == 0 || id.Length == 0) return StockComprobanteResultado.Omitido("Falta el comprobante.");

        // fechaReparto: lo descarga una guía de carga (v_mv_Reparto.frm). Sale con la fecha del reparto y no depende de los
        // interruptores del POS ni de DescargaStockRemitos: es justamente el momento en que la mercadería se va del depósito.
        var porReparto = fechaReparto is not null;
        if (!porReparto && !StockComprobanteReglas.EsSi(await LeerConfigAsync(cn, StockComprobanteReglas.ClaveMueveStock, ct, transaccion), true))
            return StockComprobanteResultado.Omitido($"{StockComprobanteReglas.ClaveMueveStock} está en NO.");

        var cpte = await cn.QueryFirstOrDefaultAsync<FilaComprobante>(Cmd("""
            SELECT TOP (1) FECHA AS Fecha, LTRIM(RTRIM(ISNULL(IdDeposito, ''))) AS Deposito, LTRIM(RTRIM(ISNULL(IdVendedor, ''))) AS Vendedor,
                   LTRIM(RTRIM(ISNULL(Moneda, ''))) AS Moneda, ISNULL(Cotizacion, 1) AS Cotizacion, LTRIM(RTRIM(ISNULL(UNEGOCIO, ''))) AS Unidad,
                   LTRIM(RTRIM(ISNULL(CUENTA, ''))) AS Cuenta, CONVERT(bit, ISNULL(ANULADA, 0)) AS Anulada
            FROM dbo.V_MV_CPTE WHERE TC = @Tc AND IDCOMPROBANTE = @Id;
            """, new { Tc = tc, Id = id }, transaccion, ct));
        if (cpte is null) return StockComprobanteResultado.Omitido("El comprobante no existe.");
        if (cpte.Anulada) return StockComprobanteResultado.Omitido("El comprobante está anulado.");

        var es = await cn.QueryFirstOrDefaultAsync<string>(Cmd("""
            SELECT TOP (1) ES FROM dbo.V_TA_CPTE WHERE LTRIM(RTRIM(CODIGO)) = @Tc
            ORDER BY CASE WHEN UPPER(LTRIM(RTRIM(SISTEMA))) = 'VENTAS' THEN 0 ELSE 1 END;
            """, new { Tc = tc }, transaccion, ct));
        var descargaRemitos = StockComprobanteReglas.EsSi(await LeerConfigAsync(cn, StockComprobanteReglas.ClaveDescargaRemitos, ct, transaccion), false);
        if (!porReparto && !StockComprobanteReglas.MueveStock(tc, es, descargaRemitos))
            return StockComprobanteResultado.Omitido($"El comprobante {tc} no mueve stock.");
        var signo = StockComprobanteReglas.Signo(tc, es) ?? -1;

        if (await cn.ExecuteScalarAsync<bool>(Cmd("SELECT CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.V_MV_STOCK WHERE TC = @Tc AND IDCOMPROBANTE = @Id) THEN 1 ELSE 0 END);",
                new { Tc = tc, Id = id }, transaccion, ct)))
            return StockComprobanteResultado.Omitido("El comprobante ya tiene stock registrado.");

        var deposito = cpte.Deposito.Length > 0 ? cpte.Deposito : (await LeerConfigAsync(cn, StockComprobanteReglas.ClaveDepositoDefault, ct, transaccion) ?? "").Trim();
        if (deposito.Length == 0) return StockComprobanteResultado.Omitido("No hay depósito en el comprobante ni DepositoDefault.");
        var motivo = (await LeerConfigAsync(cn, StockComprobanteReglas.ClaveMotivoDefault, ct, transaccion) ?? "").Trim();
        var unidad = !string.IsNullOrWhiteSpace(unidadNegocio) ? unidadNegocio.Trim() : cpte.Unidad.Length > 0 ? cpte.Unidad : "1";
        var moneda = cpte.Moneda.Length > 0 ? cpte.Moneda : "1";
        var parametros = new
        {
            Tc = tc, Id = id, Fecha = fechaReparto?.Date ?? cpte.Fecha, Signo = signo,
            Deposito = CodigoPk.Format(deposito, 4),
            Motivo = motivo.Length == 0 ? null : CodigoPk.Format(motivo, 4),
            Unidad = CodigoPk.Format(unidad, 4),
            Vendedor = cpte.Vendedor.Length == 0 ? null : CodigoPk.Format(cpte.Vendedor, 4),
            Cuenta = cpte.Cuenta.Length == 0 ? null : cpte.Cuenta,
            Moneda = CodigoPk.Format(moneda, 4), cpte.Cotizacion,
            TcOrigen = string.IsNullOrWhiteSpace(tcOrigen) ? null : tcOrigen.Trim(),
            CpteOrigen = string.IsNullOrWhiteSpace(comprobanteOrigen) ? null : comprobanteOrigen.Trim()
        };

        var tx = transaccion ?? (SqlTransaction)await cn.BeginTransactionAsync(ct);
        try
        {
            var filas = await cn.ExecuteAsync(Cmd("""
                INSERT INTO dbo.V_MV_STOCK
                    (TC, IDCOMPROBANTE, IDCOMPLEMENTO, SECUENCIA, FECHA, IDArticulo, Descripcion, IDUnidad, IdUnidadBase, Cantidad, CantidadUD, EQUIV_UDBASE,
                     Costo, PrecioVenta, IMPORTE_S_IVA, IVARI, IVARNI, IMPUESTOS, IdLista, ClasePrecio, CuentaProveedor, IdDeposito, IdMotivoStock,
                     UNEGOCIO, IDVENDEDOR, ArtMoneda, ArtCotizacion, IDCAJA, DtoItem, CANT_BL, CANT_KG, CANT_M3, TC_Origen, IdComprobante_Origen)
                SELECT @Tc, @Id, 0, i.SECUENCIA, @Fecha, i.IDARTICULO, i.DESCRIPCION, i.IDUNIDAD, COALESCE(i.IDUNIDADBASE, i.IDUNIDAD),
                       @Signo * i.CANTIDAD, @Signo * COALESCE(i.CANTIDADUD, i.CANTIDAD), COALESCE(i.EQUIV_UDBASE, 1),
                       CASE WHEN ISNULL(i.COSTO, 0) = 0 THEN ISNULL(a.COSTO, 0) ELSE i.COSTO END,
                       i.IMPORTE, i.IMPORTE_S_IVA, ISNULL(i.AlicIVA, 0), 0, ISNULL(i.IMPUESTOS, 0), i.IdLista, i.CLASEPRECIO,
                       COALESCE(@Cuenta, NULLIF(LTRIM(RTRIM(a.CUENTAPROVEEDOR)), ''), ''),
                       CASE WHEN LTRIM(RTRIM(ISNULL(i.IdDeposito, ''))) = '' THEN @Deposito ELSE RIGHT('    ' + LTRIM(RTRIM(i.IdDeposito)), 4) END,
                       @Motivo, @Unidad, @Vendedor, @Moneda, @Cotizacion, i.IDCAJA, ISNULL(i.PorcDto, 0),
                       @Signo * ISNULL(i.CANT_BL, 0), @Signo * ISNULL(i.CANT_KG, 0), @Signo * ISNULL(i.CANT_M3, 0), @TcOrigen, @CpteOrigen
                FROM dbo.V_MV_CPTEINSUMOS i
                JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO = i.IDARTICULO
                WHERE i.TC = @Tc AND i.IDCOMPROBANTE = @Id AND ISNULL(i.CANTIDAD, 0) <> 0 AND ISNULL(a.NO_CONTROLA_STOCK, 0) = 0;
                """, parametros, tx, ct));

            var (insumos, pe) = filas > 0
                ? await InsertarInsumosAsync(cn, tx, tc, id, ct)
                : (0, "");
            if (filas > 0) await QuitarStockPropioDeCombosAsync(cn, tx, tc, id, ct);

            if (transaccion is null) await tx.CommitAsync(ct);
            return new StockComprobanteResultado(filas > 0, filas > 0 ? "" : "El comprobante no tiene artículos que muevan stock.", filas, insumos, pe);
        }
        catch
        {
            if (transaccion is null) await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            if (transaccion is null) await tx.DisposeAsync();
        }
    }

    public async Task<StockComprobanteResultado> RegistrarInsumosCargaAsync(SqlConnection cn, SqlTransaction tx, string circuito, string tc, string idComprobante, CancellationToken ct = default)
    {
        var clave = circuito == StockComprobanteReglas.CircuitoCompras
            ? StockComprobanteReglas.ClaveInsumosCargaCompras : StockComprobanteReglas.ClaveInsumosCargaVentas;
        if (!StockComprobanteReglas.EsSi(await LeerConfigAsync(cn, clave, ct, tx), false))
            return StockComprobanteResultado.Omitido($"{clave} no está en SI.");
        var (insumos, pe) = await InsertarInsumosAsync(cn, tx, (tc ?? "").Trim(), (idComprobante ?? "").Trim(), ct);
        await QuitarStockPropioDeCombosAsync(cn, tx, (tc ?? "").Trim(), (idComprobante ?? "").Trim(), ct);
        return insumos > 0
            ? new StockComprobanteResultado(true, "", 0, insumos, pe)
            : StockComprobanteResultado.Omitido("Ningún artículo del comprobante descarga insumos.");
    }

    /// <summary>
    /// Un único PE con los insumos de las fórmulas (un nivel) de las filas de stock ya grabadas del comprobante, con el mismo signo
    /// de cada fila (una venta descarga, un ingreso suma, una devolución invierte). Parte de las filas de V_MV_STOCK para servir igual
    /// a ventas, compras y POS, y para no descargar insumos de lo que no movió stock. Idempotente por TC_Origen/IdComprobante_Origen.
    /// </summary>
    private static async Task<(int Filas, string Pe)> InsertarInsumosAsync(SqlConnection cn, SqlTransaction tx, string tc, string id, CancellationToken ct)
    {
        if (StockComprobanteReglas.EsSi(await LeerConfigAsync(cn, StockComprobanteReglas.ClaveDescargaInsumosProduccion, ct, tx), false))
            return (0, "");
        if (await cn.ExecuteScalarAsync<bool>(Cmd("""
                SELECT CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.V_MV_STOCK WHERE TC = @TcPe AND TC_Origen = @Tc AND IdComprobante_Origen = @Id) THEN 1 ELSE 0 END);
                """, new { TcPe = StockComprobanteReglas.TcInsumos, Tc = tc, Id = id }, tx, ct)))
            return (0, "");

        var formulas = (await cn.QueryAsync<FilaInsumo>(Cmd("""
            SELECT s.SECUENCIA AS Linea, LTRIM(RTRIM(s.IDArticulo)) AS Origen, ISNULL(s.Cantidad, 0) AS Vendida, s.FECHA AS Fecha,
                   ar.IDARTICULO AS Insumo, LTRIM(RTRIM(ISNULL(ins.IdUnidadInsumo, ''))) AS Unidad, ISNULL(ins.Cantidad, 0) AS Formula,
                   ar.DESCRIPCION AS Descripcion, ISNULL(ar.COSTO, 0) AS Costo,
                   COALESCE(NULLIF(LTRIM(RTRIM(s.CuentaProveedor)), ''), LTRIM(RTRIM(ISNULL(ar.CUENTAPROVEEDOR, '')))) AS Cuenta,
                   s.IdDeposito AS Deposito, s.IdMotivoStock AS Motivo, s.UNEGOCIO AS UnidadNegocio,
                   ISNULL(s.ArtMoneda, '   1') AS Moneda, ISNULL(s.ArtCotizacion, 1) AS Cotizacion, ISNULL(a.PROCEDENCIA, '') AS Procedencia
            FROM dbo.V_MV_STOCK s
            JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO = s.IDArticulo
            JOIN dbo.V_MA_INSUMOS ins ON ins.IdArticulo = s.IDArticulo
            JOIN dbo.V_MA_ARTICULOS ar ON LTRIM(RTRIM(ar.IDARTICULO)) = LTRIM(RTRIM(ins.IdArticuloInsumo))
            WHERE s.TC = @Tc AND s.IDCOMPROBANTE = @Id AND ISNULL(s.Anulado, 0) = 0 AND ISNULL(s.Cantidad, 0) <> 0
            ORDER BY s.SECUENCIA, ins.ID;
            """, new { Tc = tc, Id = id }, tx, ct)))
            .Where(f => StockComprobanteReglas.DescargaInsumos(tc, f.Procedencia, false) && f.Formula != 0)
            .ToList();
        if (formulas.Count == 0) return (0, "");

        var hayControl = await cn.ExecuteScalarAsync<bool>(Cmd("SELECT CONVERT(bit, CASE WHEN OBJECT_ID('dbo.V_MV_CTROL_CPTE') IS NULL THEN 0 ELSE 1 END);", null, tx, ct));
        var unidad = formulas[0].UnidadNegocio;
        var pe = await StockNumeracion.NumerarAsync(cn, hayControl, StockComprobanteReglas.TcInsumos, unidad, tx, ct);
        var secuencia = 0;
        var filasPe = formulas.Select(f => new
        {
            Tc = StockComprobanteReglas.TcInsumos, Pe = pe, Secuencia = ++secuencia, f.Fecha, f.Insumo,
            Descripcion = f.Descripcion.Length > 100 ? f.Descripcion[..100] : f.Descripcion,
            Unidad = f.Unidad.Length == 0 ? null : CodigoPk.Format(f.Unidad, 4),
            // La cantidad de la fila ya trae el signo del comprobante: el insumo lo hereda.
            Cantidad = StockComprobanteReglas.CantidadInsumo((decimal)f.Formula, (decimal)f.Vendida, false),
            f.Costo, f.Deposito, f.Motivo, Cuenta = f.Cuenta ?? "",
            TcOrigen = tc, ComprobanteOrigen = id, f.Origen, UnidadNegocio = f.UnidadNegocio, f.Moneda, f.Cotizacion
        }).ToList();
        await cn.ExecuteAsync(Cmd("""
            INSERT INTO dbo.V_MV_STOCK
                (TC, IDCOMPROBANTE, IDCOMPLEMENTO, SECUENCIA, FECHA, IDArticulo, Descripcion, IDUnidad, IdUnidadBase, Cantidad, CantidadUD, EQUIV_UDBASE,
                 Costo, PrecioVenta, IMPORTE_S_IVA, IVARI, IVARNI, IMPUESTOS, IdDeposito, IdMotivoStock, CuentaProveedor,
                 TC_Origen, IdComprobante_Origen, ControladoPor, UNEGOCIO, ArtMoneda, ArtCotizacion)
            VALUES (@Tc, @Pe, 0, @Secuencia, @Fecha, @Insumo, @Descripcion, @Unidad, @Unidad, @Cantidad, @Cantidad, 1,
                    @Costo, 0, 0, 0, 0, 0, @Deposito, @Motivo, @Cuenta,
                    @TcOrigen, @ComprobanteOrigen, @Origen, @UnidadNegocio, @Moneda, @Cotizacion);
            """, filasPe, tx, ct));
        return (filasPe.Count, pe);
    }

    /// <summary>
    /// Un combo (rubro de COMBOS-RUBROS) cuyos componentes ya bajaron en el PE no lleva stock propio: se quita su fila del comprobante
    /// para que no quede con saldo negativo. Solo si el PE de esa venta lo tiene como origen (ControladoPor); sin PE conserva su fila.
    /// </summary>
    private static async Task<int> QuitarStockPropioDeCombosAsync(SqlConnection cn, SqlTransaction tx, string tc, string id, CancellationToken ct)
    {
        var rubros = string.Join(",", ((await LeerConfigAsync(cn, StockComprobanteReglas.ClaveCombosRubros, ct, tx)) ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (rubros.Length == 0) return 0;
        return await cn.ExecuteAsync(Cmd("""
            DELETE s
            FROM dbo.V_MV_STOCK s
            INNER JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO = s.IDArticulo
            WHERE s.TC = @Tc AND s.IDCOMPROBANTE = @Id
              AND ',' + @Rubros + ',' LIKE '%,' + LTRIM(RTRIM(CONVERT(varchar(50), a.IDRUBRO))) + ',%'
              AND EXISTS (SELECT 1 FROM dbo.V_MV_STOCK pe
                          WHERE pe.TC = @TcPe AND pe.TC_Origen = @Tc AND pe.IdComprobante_Origen = @Id
                            AND LTRIM(RTRIM(pe.ControladoPor)) = LTRIM(RTRIM(s.IDArticulo)));
            """, new { Tc = tc, Id = id, Rubros = rubros, TcPe = StockComprobanteReglas.TcInsumos }, tx, ct));
    }

    private static async Task<string?> LeerConfigAsync(SqlConnection cn, string clave, CancellationToken ct, SqlTransaction? tx = null)
        => await cn.QueryFirstOrDefaultAsync<string>(Cmd("""
            SELECT TOP (1) ISNULL(VALOR, '') FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
            """, new { Clave = clave.ToUpperInvariant() }, tx, ct));

    private static CommandDefinition Cmd(string sql, object? p, SqlTransaction? tx, CancellationToken ct)
        => new(sql, p, tx, commandTimeout: TimeoutSegundos, cancellationToken: ct);

    private sealed class FilaComprobante
    {
        public DateTime Fecha { get; set; }
        public string Deposito { get; set; } = "";
        public string Vendedor { get; set; } = "";
        public string Moneda { get; set; } = "";
        public decimal Cotizacion { get; set; } = 1;
        public string Unidad { get; set; } = "";
        public string Cuenta { get; set; } = "";
        public bool Anulada { get; set; }
    }

    private sealed class FilaInsumo
    {
        public int Linea { get; set; }
        public string Origen { get; set; } = "";
        public double Vendida { get; set; }
        public DateTime Fecha { get; set; }
        public string Insumo { get; set; } = "";
        public string Unidad { get; set; } = "";
        public double Formula { get; set; }
        public string Descripcion { get; set; } = "";
        public decimal Costo { get; set; }
        public string? Cuenta { get; set; }
        public string? Deposito { get; set; }
        public string? Motivo { get; set; }
        public string UnidadNegocio { get; set; } = "";
        public string Moneda { get; set; } = "";
        public decimal Cotizacion { get; set; } = 1;
        public string Procedencia { get; set; } = "";
    }
}
