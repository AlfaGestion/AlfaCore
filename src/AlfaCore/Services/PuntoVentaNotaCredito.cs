namespace AlfaCore.Services;

/// <summary>
/// Reglas de las notas de crédito del POS (NC electrónica y NCFP proforma): son excepciones, piden clave de autorización
/// y no se pueden emitir sin informar el comprobante que corrigen.
/// </summary>
public static class PuntoVentaNotaCredito
{
    public const string Nc = "NC";
    public const string NcFp = "NCFP";
    public const string CampoOrigen = "ComprobanteOrigen";

    private static readonly string[] OrigenNc = ["FC", "ND", "TK", "TKFC", "RM"];
    private static readonly string[] OrigenNcFp = ["FP", "RM"];

    public static bool EsNotaCredito(string? tc)
        => (tc ?? "").Trim().ToUpperInvariant() is Nc or NcFp;

    /// <summary>Tipos de comprobante que una NC / NCFP puede corregir (como el legacy: facturas, débitos y remitos devueltos).</summary>
    public static IReadOnlyList<string> TiposOrigenPermitidos(string? tcNotaCredito)
        => (tcNotaCredito ?? "").Trim().ToUpperInvariant() switch
        {
            Nc => OrigenNc,
            NcFp => OrigenNcFp,
            _ => []
        };

    /// <summary>Mensaje de error si falta o no corresponde el comprobante origen; null si está bien (o si no es una NC).</summary>
    public static string? Validar(string? tcNotaCredito, string? tcOrigen, string? comprobanteOrigen)
    {
        if (!EsNotaCredito(tcNotaCredito)) return null;
        if (string.IsNullOrWhiteSpace(tcOrigen) || string.IsNullOrWhiteSpace(comprobanteOrigen))
            return $"Para emitir una {(tcNotaCredito ?? "").Trim().ToUpperInvariant()} tenés que indicar el comprobante origen que corrige.";
        var origen = tcOrigen.Trim().ToUpperInvariant();
        if (!TiposOrigenPermitidos(tcNotaCredito).Contains(origen))
            return $"Una {(tcNotaCredito ?? "").Trim().ToUpperInvariant()} no puede corregir un comprobante {origen}. Elegí {string.Join(", ", TiposOrigenPermitidos(tcNotaCredito))}.";
        return null;
    }

    /// <summary>Lo que el usuario escribió para buscar un número ("0001-00012345 B" → "000100012345B"): solo letras y dígitos.</summary>
    public static string NormalizarBusqueda(string? texto)
        => new((texto ?? "").Where(char.IsLetterOrDigit).ToArray());
}
