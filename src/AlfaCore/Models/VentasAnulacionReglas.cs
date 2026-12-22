using System.Globalization;

namespace AlfaCore.Models;

/// <summary>
/// Reglas sin base de datos de Ventas → Anulación de comprobantes (port de FrmAnulCpteVta.frm, proyecto
/// V_MV_ANULACIONES del Alfa Gestión): qué tipos se anulan, con qué permiso y los textos que deja el legacy.
/// </summary>
public static class VentasAnulacionReglas
{
    /// <summary>Pantalla del menú web (equivale a D6007 «Anulación de Comprobantes» del legacy).</summary>
    public const string MenuKey = "D60-ANULACION";

    /// <summary>Tipos de la primera etapa, en el orden del submenú Anulación del legacy (D600401…D600406).</summary>
    public static IReadOnlyList<string> TiposSoportados { get; } = ["FC", "NC", "ND", "RM", "CB", "CBCT"];

    /// <summary>Opción del legacy por tipo (TA_TAREAS), para dar el permiso web a quien ya lo tenía.</summary>
    public static IReadOnlyDictionary<string, string> TareaLegacy { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["FC"] = "D600401", ["NC"] = "D600402", ["ND"] = "D600403", ["RM"] = "D600404", ["CB"] = "D600405", ["CBCT"] = "D600406"
    };

    public static string ClavePermiso(string tc) => $"{MenuKey}-{tc.Trim().ToUpperInvariant()}";

    public static bool EsSoportado(string? tc) => tc is not null && TiposSoportados.Contains(tc.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Cobranzas: el legacy no toca el comprobante, deja el asiento en cero (ProcesoAnulaCOBR).</summary>
    public static bool EsCobranza(string tc) => tc.Trim().ToUpperInvariant() is "CB" or "CBCT" or "CBFP";

    /// <summary>Facturas: liberan el pedido o remito de origen (rama FC/GF/FP/TK/TKFC del legacy).</summary>
    public static bool EsFactura(string tc) => tc.Trim().ToUpperInvariant() is "FC" or "GF" or "FP" or "TK" or "TKFC";

    /// <summary>
    /// Un comprobante anulado no se vuelve a anular. El legacy deja pasar RM y FP (un remito facturado puede quedar
    /// marcado como anulado) y repite el proceso sobre ellos.
    /// </summary>
    public static bool PermiteReanular(string tc) => tc.Trim().ToUpperInvariant() is "RM" or "FP";

    /// <summary>
    /// Aplicaciones que no frenan la anulación (ValidacionesCPTE): un reparto (VJ) y, en un remito, otro remito.
    /// </summary>
    public static bool AplicacionBloquea(string tcAnulado, string tcAplicado)
    {
        var aplicado = tcAplicado.Trim().ToUpperInvariant();
        if (aplicado == "VJ") return false;
        return !(aplicado == "RM" && tcAnulado.Trim().Equals("RM", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>SUCURSAL(4) + NUMERO(8) + LETRA(1), como guarda el legacy en IDCOMPROBANTE.</summary>
    public static (string Sucursal, string Numero, string Letra) Partes(string idComprobante)
    {
        var id = (idComprobante ?? string.Empty).Trim();
        if (id.Length != 13) throw new ArgumentException("El número de comprobante debe tener sucursal (4), número (8) y letra (1).", nameof(idComprobante));
        return (id[..4], id[4..12], id[12..]);
    }

    public static string NumeroVisible(string idComprobante)
    {
        var id = (idComprobante ?? string.Empty).Trim();
        return id.Length == 13 ? $"{id[..4]}-{id[4..12]} {id[12..]}" : id;
    }

    /// <summary>Importe como lo escribe el VB6 al concatenar un Currency (configuración regional argentina, sin miles).</summary>
    public static string ImporteLegacy(decimal importe) => importe.ToString("0.####", CultureInfo.GetCultureInfo("es-AR"));

    /// <summary>CABNOMBRE del asiento anulado: "Anulado ** " + nombre, cortado a 50 y sin comillas.</summary>
    public static string NombreAnulado(string nombre)
    {
        var texto = ("Anulado ** " + (nombre ?? string.Empty).Trim()).Replace("'", string.Empty);
        return texto.Length > 50 ? texto[..50] : texto;
    }

    /// <summary>
    /// DETALLE del asiento anulado: dos ÿ (Chr(255)) + "Anulado ** Importe (total) ** " + detalle, a 200 caracteres.
    /// </summary>
    public static string DetalleAnulado(decimal importeTotal, string detalle)
    {
        var texto = (new string('\u00FF', 2) + "Anulado ** Importe (" + ImporteLegacy(importeTotal) + ") ** " + (detalle ?? string.Empty).Trim()).Replace("'", string.Empty);
        return texto.Length > 200 ? texto[..200] : texto;
    }

    /// <summary>DETALLE de una cobranza anulada (ProcesoAnulaCOBR), a 200 caracteres.</summary>
    public static string DetalleCobranzaAnulada(string nroComprobanteBancario, decimal cabImporte, string detalle)
    {
        var texto = $"ANULADO ** Cpte ({(nroComprobanteBancario ?? string.Empty).Trim()}) - Importe ({ImporteLegacy(cabImporte)}) {(detalle ?? string.Empty).Trim()}";
        return texto.Length > 200 ? texto[..200] : texto;
    }

    /// <summary>DETALLE de cada renglón del contraasiento.</summary>
    public static string DetalleContraasiento(string tc, string idComprobante, string detalle)
    {
        var texto = $"(Por Anulación de Cpte: {tc.Trim()} {idComprobante.Trim()}) {(detalle ?? string.Empty).Trim()}";
        return texto.Length > 200 ? texto[..200] : texto;
    }

    /// <summary>Qué va a hacer la anulación, en el orden del legacy, para mostrarlo antes de confirmar.</summary>
    public static IReadOnlyList<string> Pasos(string tc, bool tieneAsiento, bool afectaLibroIva, string comprobanteContraasiento, bool tieneOrigen)
    {
        var t = tc.Trim().ToUpperInvariant();
        var pasos = new List<string>();
        if (EsCobranza(t))
        {
            if (tieneAsiento) pasos.Add("El asiento de la cobranza queda en cero, con la leyenda «ANULADO», y se le quitan los datos de los cheques.");
            pasos.Add("Se marca la cobranza como anulada.");
            pasos.Add("Se desaplica de los comprobantes que cancelaba: vuelven a quedar con saldo.");
            return pasos;
        }
        if (tieneAsiento)
        {
            var cn = comprobanteContraasiento.Trim();
            if (afectaLibroIva && cn.Length > 0)
                pasos.Add($"Se genera un contraasiento ({cn}) que invierte el asiento y el Libro de IVA, y se aplica al comprobante para cancelar su saldo.");
            else if (afectaLibroIva || t is "FP" or "NCFP")
                pasos.Add("El asiento y el Libro de IVA quedan en cero, con la leyenda «Anulado».");
            else
                pasos.Add("El asiento queda con la leyenda «Anulado» y sin importes en el Libro de IVA.");
        }
        pasos.Add("Se borran las aplicaciones del comprobante (lo que cancelaba y lo que tenía aplicado).");
        if (t == "RM") pasos.Add("Se anula el movimiento de stock y el remito queda anulado y finalizado.");
        else pasos.Add("Se anula el movimiento de stock y se marca el comprobante como anulado.");
        if (tieneOrigen) pasos.Add("El pedido o remito de origen vuelve a quedar pendiente para facturar o entregar.");
        return pasos;
    }
}
