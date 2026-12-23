using System.Globalization;
using System.Text;
using AlfaCore.Common;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Control de deuda vencida de la carga de comprobantes (clave <c>NoFacturaVencidos</c>), igual que
/// <c>FiltroCptesVencidos</c> de V_mv_vta.frm: el procedimiento <c>NW_ComprobantesVencidos</c> decide qué
/// comprobantes cuentan (solo FC/FP, condición de venta que no sea contado, impagos con más de 7 días de
/// vencidos y sin autorización pendiente MA_CLAVEPIN motivo 10); el cliente solo muestra el resultado.
/// </summary>
public static class CargaComprobantesVencidos
{
    /// <summary>Como el legacy: diferencias de centavos no bloquean, solo saldos mayores a 1.</summary>
    public const decimal SaldoMinimo = 1m;
    /// <summary>Como el legacy: se listan los primeros 20.</summary>
    public const int MaximoListados = 20;

    public sealed class Vencido
    {
        public string Tc { get; set; } = "";
        public string Sucursal { get; set; } = "";
        public string Numero { get; set; } = "";
        public string Letra { get; set; } = "";
        public DateTime? Vencimiento { get; set; }
        public decimal Importe { get; set; }
        public decimal Saldo { get; set; }
    }

    /// <summary>Devuelve los comprobantes vencidos que impiden facturar (vacío si no hay o si el procedimiento no existe).</summary>
    public static async Task<IReadOnlyList<Vencido>> ConsultarAsync(SqlConnection cn, string tc, string cuenta, string vendedor,
        string condicionVenta, SqlTransaction? tx, CancellationToken ct)
    {
        if (await cn.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT OBJECT_ID(N'dbo.NW_ComprobantesVencidos')", transaction: tx, cancellationToken: ct)) is null)
            return [];
        var filas = await cn.QueryAsync<Vencido>(new CommandDefinition("dbo.NW_ComprobantesVencidos",
            // El legacy pasa la condición y el vendedor con FmtLeerCodigo(…, 4): sin ese relleno el procedimiento no la encuentra.
            new { TC = tc, CUENTA = cuenta.Trim(), VENDEDOR = CodigoPk.Format(vendedor, 4), IDCOND = CodigoPk.Format(condicionVenta, 4) },
            tx, commandType: System.Data.CommandType.StoredProcedure, cancellationToken: ct));
        return Filtrar(filas);
    }

    public static IReadOnlyList<Vencido> Filtrar(IEnumerable<Vencido> filas) =>
        filas.Where(x => x.Saldo > SaldoMinimo).ToList();

    /// <summary>
    /// Texto para el operador: por qué no se puede facturar, cuánto se debe, el detalle (hasta 20 comprobantes con su
    /// antigüedad) y qué hacer. <paramref name="hoy"/> solo existe para poder probar los días de atraso.
    /// </summary>
    public static string Mensaje(IReadOnlyList<Vencido> vencidos, DateTime? hoy = null)
    {
        var cultura = CultureInfo.GetCultureInfo("es-AR");
        var fechaHoy = (hoy ?? DateTime.Today).Date;
        var total = vencidos.Sum(x => x.Saldo);
        var sb = new StringBuilder();
        sb.Append(vencidos.Count == 1
            ? "No se puede facturar: el cliente tiene 1 comprobante impago vencido hace más de 7 días"
            : $"No se puede facturar: el cliente tiene {vencidos.Count} comprobantes impagos vencidos hace más de 7 días");
        sb.Append($" (saldo adeudado $ {total.ToString("N2", cultura)}).");
        foreach (var v in vencidos.Take(MaximoListados))
        {
            sb.Append("\n• ").Append($"{v.Tc.Trim()} {v.Sucursal.Trim()}-{v.Numero.Trim()}{v.Letra.Trim()}");
            if (v.Vencimiento is { } fecha)
                sb.Append($": venció el {fecha:dd/MM/yyyy} (hace {Math.Max(0, (fechaHoy - fecha.Date).Days)} días)");
            sb.Append($", saldo $ {v.Saldo.ToString("N2", cultura)}");
        }
        if (vencidos.Count > MaximoListados) sb.Append($"\nSe muestran los primeros {MaximoListados}.");
        sb.Append("\nCobrá esos comprobantes o autorizá la excepción en la ficha del cliente (Permite facturar comprobantes impagos vencidos).");
        return sb.ToString();
    }
}
