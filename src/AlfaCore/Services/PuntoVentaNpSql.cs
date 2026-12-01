namespace AlfaCore.Services;

/// <summary>
/// Fragmentos SQL compartidos para leer los renglones de una nota de pedido (V_MV_CPTEINSUMOS).
/// </summary>
public static class PuntoVentaNpSql
{
    /// <summary>
    /// Precio unitario con IVA incluido de un renglón. Las NP grabadas por el POS dejan
    /// IMPORTE_UD en NULL y COSTO guarda el costo del artículo, no el precio de venta.
    /// El precio sale de TOTAL / CANTIDAD (el TOTAL es el que se cobra); si la cantidad es 0 se usa IMPORTE.
    /// </summary>
    /// <param name="alias">Alias de la tabla V_MV_CPTEINSUMOS (vacío si la consulta no usa alias).</param>
    public static string PrecioUnitario(string alias = "")
    {
        var p = string.IsNullOrWhiteSpace(alias) ? string.Empty : alias.Trim() + ".";
        return $"CASE WHEN ISNULL({p}CANTIDAD, 0) = 0 THEN ISNULL({p}IMPORTE, 0) " +
               $"ELSE ISNULL({p}TOTAL, {p}IMPORTE) / NULLIF({p}CANTIDAD, 0) END";
    }
}
