using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras (sin base) de la guía de carga, tomadas de v_mv_Reparto.frm.</summary>
public static class GuiaCargaCalculo
{
    public const string Tc = "VJ";
    public const string Letra = "X";

    /// <summary>Comprobantes que se pueden repartir (Busca/Inserta del legacy).</summary>
    public static readonly IReadOnlyList<string> TiposRepartibles = ["RM", "FC", "ND", "FP", "TK", "TKFC", "NC", "NCFP"];

    /// <summary>Los que se ofrecen como pendientes: las notas de crédito, solo con IncluirEnRepartoNC = SI.</summary>
    public static IReadOnlyList<string> TiposPendientes(bool incluirNotasDeCredito)
        => incluirNotasDeCredito ? TiposRepartibles : TiposRepartibles.Where(t => !EsCredito(t)).ToList();

    public static bool EsCredito(string tc) => tc.Trim().ToUpperInvariant() is "NC" or "NCFP";

    /// <summary>Marca que deja la guía en V_MV_STOCK.ControladoPor.</summary>
    public static string Marca(string guia) => $"{Tc} {guia.Trim()}";

    /// <summary>Estado de cobro que muestra el reparto; un remito no tiene.</summary>
    public static string EstadoPago(string tc, decimal? saldo, decimal? importe)
    {
        if (tc.Trim().ToUpperInvariant() is "RM" or "NP") return "";
        if ((saldo ?? 0m) <= 0m) return "Pago";
        return saldo != importe ? "Pago parcial" : "Impago";
    }

    /// <summary>
    /// Totales de los comprobantes elegidos o aplicados. Las compras no suman y las notas de crédito restan importe. De un
    /// comprobante con entregas parciales el importe se cuenta una sola vez.
    /// </summary>
    public static GuiaTotales Totales(IEnumerable<GuiaComprobante> comprobantes, bool bultosPorCantidad)
    {
        var filas = comprobantes as IReadOnlyCollection<GuiaComprobante> ?? comprobantes.ToList();
        var suman = filas.Where(c => !c.Compra).ToList();
        return new(filas.Count, suman.Sum(c => c.Kilos), suman.Sum(c => bultosPorCantidad ? c.Cantidad : c.Bultos), suman.Sum(c => c.M3),
            suman.GroupBy(c => (c.Tc.ToUpperInvariant(), c.Comprobante)).Sum(g => EsCredito(g.Key.Item1) ? -g.First().Importe : g.First().Importe));
    }

    /// <summary>
    /// Comprobante escrito o leído del código de barras: "RM 1-317 X", "FC000600000002B" (tipo + sucursal + número + letra) o, con el
    /// tipo aparte, "0001-00000317 X". Null si no se entiende.
    /// </summary>
    public static (string Tc, string Comprobante)? Leer(string? texto, string? tcAparte = null)
    {
        var valor = (texto ?? "").Trim().ToUpperInvariant();
        var barras = Regex.Match(valor, @"^([A-Z]{2,4})?\s*(\d{4})(\d{8})([A-Z])$");
        var suelto = barras.Success ? barras : Regex.Match(valor, @"^([A-Z]{2,4})?\s*(\d{1,4})\s*-\s*(\d{1,8})\s*-?\s*([A-Z])$");
        if (!suelto.Success) return null;
        var tc = suelto.Groups[1].Success ? suelto.Groups[1].Value : (tcAparte ?? "").Trim().ToUpperInvariant();
        return tc.Length == 0 ? null : (tc, suelto.Groups[2].Value.PadLeft(4, '0') + suelto.Groups[3].Value.PadLeft(8, '0') + suelto.Groups[4].Value);
    }

    /// <summary>0001-00000068 X, para mostrar.</summary>
    public static string Numero(string comprobante)
        => comprobante.Length == 13 ? $"{comprobante[..4]}-{comprobante.Substring(4, 8)} {comprobante[12..]}" : comprobante;

    /// <summary>Comodines del filtro de zona (* o %); null si es una zona exacta.</summary>
    public static string? PatronZona(string zona)
        => zona.Contains('*') || zona.Contains('%') ? zona.Trim().Replace('*', '%') : null;

    /// <summary>Primer día del mes de hace dos meses: el «Fecha comprometida desde» que propone el legacy.</summary>
    public static DateTime DesdePropuesto(DateTime hoy) => new DateTime(hoy.Year, hoy.Month, 1).AddMonths(-2);
}
