namespace AlfaCore.Services;

internal static class CuentaCorrienteContableSql
{
    public const string MovimientosValidos = "a.EsResumen=0 AND a.FECHA IS NOT NULL";

    public static string ImporteSignado(bool ventas)
        => $"CONVERT(decimal(19,4),CASE WHEN a.[DEBE-HABER]='{(ventas ? "D" : "H")}' THEN a.IMPORTE ELSE -a.IMPORTE END)";
}
