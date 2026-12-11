namespace AlfaCore.Services;

/// <summary>
/// Reglas puras (sin base de datos) del stock que mueve un comprobante, copiadas de ClsCmnCptes.ActualizaStock y
/// ObtieneSignoComprobante del legacy. Las usa <see cref="StockComprobanteService"/>.
/// </summary>
public static class StockComprobanteReglas
{
    /// <summary>TA_CONFIGURACION: SI (por defecto) o NO. Interruptor de seguridad del stock que graba el POS.</summary>
    public const string ClaveMueveStock = "POS_MUEVE_STOCK";
    /// <summary>TA_CONFIGURACION: SI/NO. Los remitos de venta solo descargan stock con SI (igual que el legacy).</summary>
    public const string ClaveDescargaRemitos = "DESCARGASTOCKREMITOS";
    /// <summary>TA_CONFIGURACION: SI = los insumos se descargan en la orden de producción, no en la venta.</summary>
    public const string ClaveDescargaInsumosProduccion = "DESCARGAINSUMOSPRODUCCION";
    /// <summary>TA_CONFIGURACION: SI = la Carga de ventas / de compras también descarga los insumos de la fórmula (PE). Por defecto NO.</summary>
    public const string ClaveInsumosCargaVentas = "STOCK_INSUMOS_CARGA_VENTAS";
    public const string ClaveInsumosCargaCompras = "STOCK_INSUMOS_CARGA_COMPRAS";
    /// <summary>
    /// TA_CONFIGURACION: códigos de rubro (separados por coma) de los combos/packs que se arman al vender. Un combo descarga sus
    /// componentes en el PE y no deja stock propio (si no, quedaría negativo); la estadística de ventas suma esos componentes.
    /// </summary>
    public const string ClaveCombosRubros = "COMBOS-RUBROS";
    public const string CircuitoVentas = "VENTAS";
    public const string CircuitoCompras = "COMPRAS";
    public const string ClaveDepositoDefault = "DEPOSITODEFAULT";
    public const string ClaveMotivoDefault = "MOTIVOSTOCKDEFAULT";
    /// <summary>Tipo del parte de consumo con el que el legacy descarga los insumos de una fórmula.</summary>
    public const string TcInsumos = "PE";
    /// <summary>V_MA_ARTICULOS.PROCEDENCIA: el artículo entra por orden de producción y la venta no toca sus insumos.</summary>
    public const string ProcedenciaProduccion = "PRODUCCION";

    // Tabla fija del legacy para los comprobantes sin marca E/S en V_TA_CPTE.
    private static readonly HashSet<string> Entradas = new(StringComparer.OrdinalIgnoreCase) { "IR", "AJP", "FCC", "NDC", "LNDC", "FPC", "NC", "RMC" };
    private static readonly HashSet<string> Salidas = new(StringComparer.OrdinalIgnoreCase) { "VS", "AJN", "FC", "ND", "FP", "NCC", "LNCC", "RM", "TR", "TK", "TKFC" };
    private static readonly HashSet<string> SinInsumos = new(StringComparer.OrdinalIgnoreCase) { "AJP", "AJN", "SPL", "PE" };

    /// <summary>+1 si el comprobante ingresa stock (ES = 'E'), -1 si lo descarga ('S'); null si no mueve stock.</summary>
    public static int? Signo(string? tc, string? es)
    {
        switch ((es ?? "").Trim().ToUpperInvariant())
        {
            case "E": return 1;
            case "S": return -1;
        }
        var codigo = (tc ?? "").Trim();
        if (Entradas.Contains(codigo)) return 1;
        if (Salidas.Contains(codigo)) return -1;
        return null;
    }

    /// <summary>Si el comprobante mueve stock: tiene signo y, si es un remito de venta, la configuración lo permite.</summary>
    public static bool MueveStock(string? tc, string? es, bool descargaRemitos)
        => Signo(tc, es) is not null && (!string.Equals((tc ?? "").Trim(), "RM", StringComparison.OrdinalIgnoreCase) || descargaRemitos);

    /// <summary>Si los insumos de la fórmula se descargan con este comprobante (ProcesaInsumos del legacy).</summary>
    public static bool DescargaInsumos(string? tc, string? procedencia, bool descargaInsumosEnProduccion)
        => !descargaInsumosEnProduccion
           && !SinInsumos.Contains((tc ?? "").Trim())
           && !string.Equals((procedencia ?? "").Trim(), ProcedenciaProduccion, StringComparison.OrdinalIgnoreCase);

    /// <summary>Cantidad de un insumo para la cantidad vendida: fórmula x cantidad (o por cada 100 si la fórmula es porcentual).</summary>
    public static decimal CantidadInsumo(decimal formula, decimal cantidadVendida, bool porPorcentaje)
        => porPorcentaje ? formula * cantidadVendida / 100m : formula * cantidadVendida;

    /// <summary>SI/S/1/TRUE (cualquier mayúscula) = verdadero; vacío usa el valor por defecto.</summary>
    public static bool EsSi(string? valor, bool porDefecto)
    {
        var v = (valor ?? "").Trim();
        if (v.Length == 0) return porDefecto;
        return v.Equals("SI", StringComparison.OrdinalIgnoreCase) || v.Equals("S", StringComparison.OrdinalIgnoreCase)
            || v == "1" || v.Equals("TRUE", StringComparison.OrdinalIgnoreCase);
    }
}
