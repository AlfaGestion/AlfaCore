using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Armado del asiento de un movimiento de caja y bancos, igual que CyB.exe (CyB.frm, ActualizaLineasMP): cada renglón cargado genera
/// dos renglones de MV_ASIENTOS, primero el del debe y después el del haber, por el mismo importe. Sin base de datos: se prueba aislado.
/// </summary>
internal static class CajaMovimientosCalculo
{
    /// <summary>Comprobantes que CyB no deja usar (son comerciales: tienen su propio módulo).</summary>
    internal static readonly string[] TcProhibidos = ["OT", "PR", "FC", "NC", "ND", "FCC", "NCC", "NDC", "FP", "FPC", "NCFP", "NCCP"];
    internal static readonly int[] Clearings = [0, 24, 48, 72, 96, 120, 144, 168];
    internal const int MaximoRenglones = 100, LargoDetalle = 199;

    internal static IReadOnlyList<CajaOperacion> Operaciones { get; } = Enum.GetValues<CajaOperacion>();

    /// <summary>Grupos de medios de pago del listado, en el orden de las tarjetas.</summary>
    internal static IReadOnlyList<CajaMedioGrupo> GruposMedio { get; } =
    [
        new("EF", "Efectivo", "bi-cash-stack"),
        new("BC", "Bancos", "bi-bank"),
        new("CH", "Cheques de terceros", "bi-wallet2"),
        new("TJ", "Tarjetas", "bi-credit-card"),
        new("DC", "Documentos", "bi-file-earmark-text"),
        new("RT", "Retenciones", "bi-percent"),
        new("OT", "Otros medios", "bi-three-dots")
    ];

    /// <summary>Grupo de una cuenta: las de TipoVista BC son bancos; retenciones = medios que empiezan con R; vacío = no es medio de pago.</summary>
    internal static string GrupoMedio(string? medioDePago, string? tipoVista)
    {
        var medio = (medioDePago ?? "").Trim().ToUpperInvariant();
        if ((tipoVista ?? "").Trim().Equals("BC", StringComparison.OrdinalIgnoreCase)) return "BC";
        if (medio is "EF" or "CH" or "TJ" or "DC") return medio;
        if (medio.StartsWith('R')) return "RT";
        return medio.Length > 0 ? "OT" : "";
    }

    /// <summary>La misma regla que <see cref="GrupoMedio"/>, en SQL, para el alias de MA_CUENTAS indicado.</summary>
    internal static string GrupoMedioSql(string m) =>
        $"(CASE WHEN LTRIM(RTRIM(ISNULL({m}.TipoVista,''))) = 'BC' THEN 'BC' " +
        $"WHEN UPPER(LTRIM(RTRIM(ISNULL({m}.MedioDePago,'')))) IN ('EF','CH','TJ','DC') THEN UPPER(LTRIM(RTRIM({m}.MedioDePago))) " +
        $"WHEN UPPER(LTRIM(RTRIM(ISNULL({m}.MedioDePago,'')))) LIKE 'R%' THEN 'RT' " +
        $"WHEN LTRIM(RTRIM(ISNULL({m}.MedioDePago,''))) <> '' THEN 'OT' ELSE '' END)";

    internal static string ClaveConfiguracion(CajaOperacion op) => op switch
    {
        CajaOperacion.IngresoCaja => "EQU_CYB_DebitoCaja",
        CajaOperacion.EgresoCaja => "EQU_CYB_CreditoCaja",
        CajaOperacion.DepositoCheques => "EQU_CYB_DepositoCheque",
        CajaOperacion.IngresoBanco => "EQU_CYB_DebitoBanco",
        CajaOperacion.EgresoBanco => "EQU_CYB_CreditoBanco",
        _ => "EQU_CYB_EmisionCheque"
    };

    internal static string Nombre(CajaOperacion op) => op switch
    {
        CajaOperacion.IngresoCaja => "Ingreso a caja",
        CajaOperacion.EgresoCaja => "Egreso de caja",
        CajaOperacion.DepositoCheques => "Depósito de cheques",
        CajaOperacion.IngresoBanco => "Ingreso al banco",
        CajaOperacion.EgresoBanco => "Egreso del banco",
        _ => "Emisión de cheques"
    };

    /// <summary>Concepto que propone el legacy (el texto de la opción del árbol): así lo siguen viendo los reportes de caja.</summary>
    internal static string ConceptoLegacy(CajaOperacion op) => op switch
    {
        CajaOperacion.IngresoCaja => "Debito Caja [E]",
        CajaOperacion.EgresoCaja => "Credito Caja [S]",
        CajaOperacion.DepositoCheques => "Deposito de Cheques",
        CajaOperacion.IngresoBanco => "Debito Banco [E]",
        CajaOperacion.EgresoBanco => "Credito Banco [S]",
        _ => "Emision de Cheques"
    };

    internal static bool EsDeBanco(CajaOperacion op) => op is CajaOperacion.IngresoBanco or CajaOperacion.EgresoBanco or CajaOperacion.EmisionCheques;

    /// <summary>El medio (caja o banco) va al debe: entra plata.</summary>
    internal static bool MedioAlDebe(CajaOperacion op) => op is CajaOperacion.IngresoCaja or CajaOperacion.IngresoBanco;

    /// <summary>Los cheques salen de la cartera: egreso de caja con cuenta de cheques de terceros, o depósito.</summary>
    internal static bool UsaCartera(CajaOperacion op, CajaCuenta medio)
        => op == CajaOperacion.DepositoCheques || (op == CajaOperacion.EgresoCaja && medio.EsChequesTerceros);

    /// <summary>Medios que se pueden elegir en cada operación (FrmCyB: TipoMov / Banco).</summary>
    internal static bool MedioValido(CajaOperacion op, CajaCuenta c, IReadOnlyCollection<CajaChequera> chequeras) => op switch
    {
        CajaOperacion.IngresoCaja or CajaOperacion.EgresoCaja => c.EsMedioCaja,
        CajaOperacion.DepositoCheques => c.EsChequesTerceros,
        CajaOperacion.IngresoBanco or CajaOperacion.EgresoBanco => c.EsBancaria && !c.MedioDePago.Equals("CH", StringComparison.OrdinalIgnoreCase),
        _ => c.EsBancaria && chequeras.Any(q => q.CuentaBanco.Equals(c.Codigo, StringComparison.OrdinalIgnoreCase) || q.CuentaBancoDiferido.Equals(c.Codigo, StringComparison.OrdinalIgnoreCase))
    };

    /// <summary>Un renglón ya validado, con las cuentas y los datos del cheque resueltos.</summary>
    internal sealed record Renglon(CajaCuenta Medio, CajaCuenta Imputacion, decimal Importe, decimal Cotizacion, string Concepto,
        string IdBanco = "", string NroCheque = "", DateTime? Vencimiento = null, int Clearing = 0, string Cuit = "", string CuentaOrigenCartera = "",
        IReadOnlyList<AsientoCentro>? Centros = null);

    internal static string DetalleRenglon(string concepto, string detalle)
    {
        var c = (concepto ?? "").Trim();
        return c.Length == 0 ? (detalle ?? "").Trim() : c.EndsWith('.') ? c : c + ".";
    }

    /// <summary>
    /// Los dos renglones del asiento de un renglón cargado. Datos bancarios como el legacy: los cheques llevan IdBanco, número «serie-número»,
    /// clearing, vencimiento y cuentas origen/destino; ChPropio solo en la emisión (el legacy marcaba también algunos cheques de terceros, y eso
    /// después los escondía de la orden de pago web: acá van en 0).
    /// </summary>
    internal static List<CajaAsientoLinea> Lineas(CajaOperacion op, Renglon r, string detalle, DateTime fecha)
    {
        var texto = DetalleRenglon(r.Concepto, detalle);
        CajaAsientoLinea Linea(CajaCuenta cuenta, string dh, bool conCentros) => new()
        {
            Cuenta = cuenta.Codigo, CuentaNombre = cuenta.Descripcion, Dh = dh, Importe = r.Importe, Detalle = texto, Vencimiento = fecha.Date,
            Moneda = cuenta.EnMonedaExtranjera ? cuenta.Moneda.Trim() : "1", Cotizacion = cuenta.EnMonedaExtranjera ? r.Cotizacion : 1m,
            Centros = conCentros ? (r.Centros ?? []).Select(c => new AsientoCentro { CCosto = c.CCosto, Descripcion = c.Descripcion, Porcentaje = c.Porcentaje }).ToList() : []
        };
        CajaAsientoLinea Cheque(CajaAsientoLinea l, bool propio, string origen, string destino)
        {
            l.ConDatosBanco = true; l.IdBanco = r.IdBanco; l.NroCheque = r.NroCheque; l.Clearing = r.Clearing; l.ChPropio = propio;
            l.Vencimiento = (r.Vencimiento ?? fecha).Date; l.CuentaOrigen = origen; l.CuentaDestino = destino; l.Cuit = r.Cuit;
            return l;
        }
        CajaAsientoLinea Banco(CajaAsientoLinea l)
        {
            // Débito / crédito bancario: el legacy marca el banco de la cuenta (BancoCuenta), sin número ni cuentas origen/destino.
            if (r.IdBanco.Length > 0) { l.ConDatosBanco = true; l.IdBanco = r.IdBanco; l.Clearing = 0; }
            return l;
        }

        var medio = Linea(r.Medio, MedioAlDebe(op) ? "D" : "H", false);
        var imputacion = Linea(r.Imputacion, MedioAlDebe(op) ? "H" : "D", true);
        var origenCartera = r.CuentaOrigenCartera.Length > 0 ? r.CuentaOrigenCartera : r.Medio.Codigo;
        switch (op)
        {
            case CajaOperacion.IngresoCaja when r.Medio.EsChequesTerceros:
                // Entra un cheque: queda en cartera en la cuenta del medio. Origen = de dónde vino (la imputación).
                return [Cheque(medio, false, r.Imputacion.Codigo, r.Medio.Codigo), imputacion];
            case CajaOperacion.EgresoCaja when r.Medio.EsChequesTerceros:
                return [imputacion, Cheque(medio, false, origenCartera, r.Imputacion.Codigo)];
            case CajaOperacion.DepositoCheques:
                // El depósito lleva el cheque en los dos renglones (al banco y la salida de cartera).
                return [Cheque(imputacion, false, origenCartera, r.Imputacion.Codigo), Cheque(medio, false, origenCartera, r.Imputacion.Codigo)];
            case CajaOperacion.EmisionCheques:
                return [imputacion, Cheque(medio, true, r.Medio.Codigo, r.Imputacion.Codigo)];
            case CajaOperacion.IngresoBanco:
                return [Banco(medio), imputacion];
            case CajaOperacion.EgresoBanco:
                return [imputacion, Banco(medio)];
            default:
                return MedioAlDebe(op) ? [medio, imputacion] : [imputacion, medio];
        }
    }

    /// <summary>Importe en pesos de un renglón en moneda extranjera: cantidad × cotización, como FrmCotiz del legacy.</summary>
    internal static decimal Pesos(decimal cantidad, decimal cotizacion) => Math.Round(cantidad * cotizacion, 2, MidpointRounding.AwayFromZero);

    /// <summary>Número sugerido para el próximo cheque propio: el siguiente al último emitido de la serie, dentro de la chequera.</summary>
    internal static long? ProximoCheque(CajaChequera chequera, IEnumerable<string> emitidos)
    {
        var usados = emitidos.Select(n => NumeroCheque(n, chequera.Serie)).Where(n => n is not null && n >= chequera.Desde && n <= chequera.Hasta).Select(n => n!.Value).ToList();
        var proximo = usados.Count == 0 ? chequera.Desde : usados.Max() + 1;
        return proximo <= chequera.Hasta ? Math.Max(proximo, 1) : null;
    }

    /// <summary>Número de un cheque «serie-número» si es de esa serie.</summary>
    internal static long? NumeroCheque(string nro, string serie)
    {
        var t = (nro ?? "").Trim();
        var i = t.IndexOf('-');
        if (i < 0) return null;
        if (!t[..i].Trim().Equals(serie.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
        return long.TryParse(t[(i + 1)..].Trim(), out var n) ? n : null;
    }
}
