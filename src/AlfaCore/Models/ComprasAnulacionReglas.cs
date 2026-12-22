namespace AlfaCore.Models;

/// <summary>
/// Reglas sin base de datos de Compras → Anulación de comprobantes (port de la rama «GestionCompras» de
/// FrmAnulCpteVta.frm, proyecto V_MV_ANULACIONES del Alfa Gestión). A diferencia de Ventas, en Compras el legacy
/// borra físicamente el comprobante (salvo los pagos, que quedan marcados como anulados) y siempre pide el proveedor,
/// porque dos proveedores pueden mandar el mismo número.
/// </summary>
public static class ComprasAnulacionReglas
{
    /// <summary>Pantalla del menú web (equivale a D5009 «Anulación de Comprobantes» de Compras en el legacy).</summary>
    public const string MenuKey = "D50-ANULACION";

    /// <summary>Tipos de la primera etapa, en el orden del submenú Anulación de Compras del legacy.</summary>
    public static IReadOnlyList<string> TiposSoportados { get; } = ["FCC", "NCC", "NDC", "RMC", "RC", "PG"];

    /// <summary>Opción del legacy por tipo (TA_TAREAS). RC no tiene opción propia: solo la da D5009.</summary>
    public static IReadOnlyDictionary<string, string> TareaLegacy { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["FCC"] = "D500301", ["NCC"] = "D500302", ["NDC"] = "D500304", ["RMC"] = "D500306", ["PG"] = "D500307"
    };

    public static string ClavePermiso(string tc) => $"{MenuKey}-{tc.Trim().ToUpperInvariant()}";

    public static bool EsSoportado(string? tc) => tc is not null && TiposSoportados.Contains(tc.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Pagos (ProcesoAnulaPAGOS): viven en V_MV_CPTE y quedan marcados como anulados; no se borran.</summary>
    public static bool EsPago(string tc) => tc.Trim().ToUpperInvariant() is "PG" or "PGFP";

    /// <summary>
    /// Una NCC (o la ND de proveedor) no se anula si generó una nota de crédito pendiente (NCPE):
    /// ValidaExistenciaComprobanteCompras. El legacy no lo controla en la NDC.
    /// </summary>
    public static bool ControlaNcpe(string tc) => tc.Trim().ToUpperInvariant() is "NCC" or "ND";

    /// <summary>Las aplicaciones de un reparto (VJ) no se avisan (ValidacionesCPTE_Compras).</summary>
    public static bool AplicacionAvisa(string tcAplicado) => !tcAplicado.Trim().Equals("VJ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Qué va a pasar, en el orden del legacy, para mostrar antes de anular.</summary>
    public static IReadOnlyList<string> Pasos(string tc, bool tieneAsiento, bool tieneStock, bool tieneAsociado)
    {
        var t = tc.Trim().ToUpperInvariant();
        var pasos = new List<string>();
        if (EsPago(t))
        {
            if (tieneAsociado) pasos.Add("Se anula también el comprobante asociado al pago.");
            pasos.Add("Se marca el pago como anulado.");
            if (tieneAsiento) pasos.Add("Se borra el asiento del pago (los cheques de terceros que entregó vuelven a cartera).");
            pasos.Add("Se borran sus aplicaciones: los comprobantes que pagaba vuelven a quedar con saldo.");
            pasos.Add("Antes de borrar, AlfaCore guarda una copia del asiento y las aplicaciones.");
            return pasos;
        }
        if (tieneStock) pasos.Add("Se borran los movimientos de stock del comprobante y se actualiza la recepción de la orden de compra, si tenía.");
        if (tieneAsiento) pasos.Add("Se borra el asiento (sale del Libro de IVA Compras).");
        pasos.Add("Se borran las aplicaciones: los pagos o comprobantes vinculados dejan de estarlo.");
        if (t == "FCC") pasos.Add("Si la factura salió de una orden de compra o un remito, ese comprobante vuelve a quedar pendiente.");
        pasos.Add("Se borra el comprobante con sus renglones, observaciones y percepciones (el número del proveedor queda libre).");
        pasos.Add("Antes de borrar, AlfaCore guarda una copia de todo lo que se borra.");
        return pasos;
    }
}
