namespace AlfaCore.Services;

/// <summary>Los motivos por los que el POS pide una clave de autorización y dónde se configura cada una (TA_CONFIGURACION).</summary>
public enum PuntoVentaMotivoClave
{
    /// <summary>Cancelar la venta, vaciar el carrito o cerrar la pantalla de facturación.</summary>
    Cancelar,
    /// <summary>Cargar una cantidad negativa.</summary>
    CantidadNegativa,
    /// <summary>Emitir una nota de crédito (NC o NCFP).</summary>
    NotaCredito
}

public static class PuntoVentaAutorizacion
{
    public const string ClaveCancelar = "TPV_ClaveCancelar";
    public const string ClaveCantidadNegativa = "TPV_ClaveCantidadNegativa";
    public const string ClaveNotaCredito = "TPV_ClaveNotaCredito";

    /// <summary>La clave configurada para el motivo; vacía si no hay que pedir ninguna.</summary>
    public static string ClaveParaMotivo(PuntoVentaMotivoClave motivo, string? cancelar, string? cantidadNegativa, string? notaCredito)
        => (motivo switch
        {
            PuntoVentaMotivoClave.CantidadNegativa => cantidadNegativa,
            PuntoVentaMotivoClave.NotaCredito => notaCredito,
            _ => cancelar
        } ?? "").Trim();

    /// <summary>Si la clave ingresada coincide con la configurada (distingue mayúsculas, como el legacy). Sin clave configurada siempre es válida.</summary>
    public static bool EsValida(string? configurada, string? ingresada)
    {
        var esperada = (configurada ?? "").Trim();
        return esperada.Length == 0 || string.Equals(esperada, (ingresada ?? "").Trim(), StringComparison.Ordinal);
    }
}
