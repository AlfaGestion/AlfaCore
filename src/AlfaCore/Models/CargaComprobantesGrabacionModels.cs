namespace AlfaCore.Models;

public sealed class CargaComprobantesPlanGrabacion
{
    /// <summary>HOMOLOGACION o PRODUCCION, según el emisor validado (va al registro de la operación).</summary>
    public string AmbienteArca { get; set; } = "HOMOLOGACION";
    // Solo los consolidados guardan partes. NULL mantiene el contrato JSON de operaciones anteriores.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<CargaComprobantesPlanGrabacion>? Origenes { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ArtExentoANoGrav { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<CargaComprobantesPlanGrabacion> Partes => Origenes is { Count: > 0 } ? Origenes : [this];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CargaComprobantesDirecta? Directa { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ClasePrecio { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SentidoContable { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SignoStock { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ArcaComprobanteAsociadoDto? Asociado { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AsociadoComprobante { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AsociadoHuella { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Tc => Directa?.Tc ?? "FC";
    /// <summary>Comprobante fiscal (FC/NC/ND): libro de IVA y asiento. Puede ser electrónico (CAE por ARCA) o manual.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool EsElectronico => AlfaCore.Services.CargaComprobantesTipos.EsElectronico(Tc);
    /// <summary>Fiscal en un talonario que no es el de factura electrónica (manual o cargada desde la web de ARCA): no pide CAE.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Manual { get; set; }
    /// <summary>Código de comprobante ARCA informado en el talonario (Cpte AFIP) para los manuales; null = el que corresponde al tipo y la letra.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? CodigoAfip { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool UsaArca => EsElectronico && !Manual;
    /// <summary>CodCpteAfip que se graba: solo en fiscales; el del talonario si está informado, si no el del tipo y la letra (sin código para X).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int? TipoAfipGrabar => !EsElectronico ? null
        : Manual ? CodigoAfip ?? AlfaCore.Services.CargaComprobantesTipos.CodigoArcaFijo(Tc, Letra)
        : TipoArca > 0 ? TipoArca : null;
    /// <summary>Sin cuenta contable de comprobante no hay asiento (PR/NP/RM, o proforma con UsaFacturaProformaSinRegistracion).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool GeneraAsiento => TcContable.Length > 0;
    [System.Text.Json.Serialization.JsonIgnore] public int TipoArca => TiposDocumentoCore.Fiscal(TiposDocumentoCore.TipoParaComprobante(Tc, Letra))?.CodigoArca ?? 0;
    public int OrigenId { get; set; }
    public int Talonario { get; set; }
    public string UnidadNegocio { get; set; } = "";
    public string Usuario { get; set; } = "";
    public DateTime Fecha { get; set; }
    public DateTime Vencimiento { get; set; }
    public string CondicionIva { get; set; } = "";
    public string CondicionVenta { get; set; } = "";
    public string Motivo { get; set; } = "";
    public string Caja { get; set; } = "";
    public string TcContable { get; set; } = "";
    public string Subdiario { get; set; } = "";
    public string Periodo { get; set; } = "";
    public string Letra { get; set; } = "";
    public int PuntoVenta { get; set; }
    public bool DescargaStock { get; set; }
    /// <summary>Incluido en reparto/acopio: V_MV_CPTE.IdReparto = -1 (pendiente de entrega).</summary>
    public bool EnReparto { get; set; }
    public string MotivoStock { get; set; } = "";
    public string CuentaCliente { get; set; } = "";
    public string CuentaVentas { get; set; } = "";
    public string CuentaIva { get; set; } = "";
    /// <summary>Cuenta de ventas de otros conceptos (V_TA_INPUT_VENTAS.Otros); solo si hay renglones de concepto.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CuentaOtros { get; set; }
    /// <summary>Cuenta de impuestos internos (V_DFI_IMPINT); solo si la liquidación tiene internos.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CuentaInternos { get; set; }
    /// <summary>Medios de pago validados de una venta de contado: la grabación agrega la cobranza (CBCT/CBFP).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<CargaComprobantesPago>? Cobranza { get; set; }
    public string Huella { get; set; } = "";
    public string HuellaDatos { get; set; } = "";
    public string CuitEmisor { get; set; } = "";
    public CargaComprobantesOrigen Origen { get; set; } = new();
    public CargaComprobantesLiquidacion Liquidacion { get; set; } = new();
    public List<CargaComprobantesCantidad> Cantidades { get; set; } = [];
}

public sealed class CargaComprobantesGrabacionResultado
{
    public Guid? Borrador { get; set; }
    public string Tc { get; set; } = "FC";
    public int? FacturaAsociadaId { get; set; }
    public Guid Operacion { get; set; }
    public int OrigenId { get; set; }
    public string UnidadNegocio { get; set; } = "";
    public string Estado { get; set; } = "";
    public int? FacturaId { get; set; }
    public string? Comprobante { get; set; }
    public int? NumeroAsiento { get; set; }
    /// <summary>Cobranza de contado generada con la factura (CBCT 0003-00000001X).</summary>
    public string? Cobranza { get; set; }
    public string? Cae { get; set; }
    public DateTime? Vencimiento { get; set; }
    public string Mensaje { get; set; } = "";
}
