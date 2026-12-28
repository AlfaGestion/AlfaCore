namespace AlfaCore.Models;

/// <summary>Borrador de factura nueva: nunca se persiste como pedido o remito auxiliar.</summary>
public sealed class CargaComprobantesDirecta
{
    public Guid Borrador { get; set; } = Guid.NewGuid();
    public string Tc { get; set; } = "FC";
    public int? FacturaAsociadaId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EsPedidoPortal { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? PedidoPortalAReemplazarId { get; set; }
    /// <summary>ID (V_MV_CPTE) del comprobante que se está modificando: al grabar se reescribe con el mismo tipo y número.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? EditarId { get; set; }
    public string Cliente { get; set; } = "";
    /// <summary>Null hereda del cliente; vacío selecciona el maestro sin lista.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ListaPrecio { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ClasePrecio { get; set; }
    public string UnidadNegocio { get; set; } = "";
    public string Deposito { get; set; } = "";
    public string Observaciones { get; set; } = "";
    /// <summary>Fecha del comprobante; null = hoy. Electrónicos: ARCA admite hasta 5 días antes o después.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Fecha { get; set; }
    /// <summary>Vendedor del comprobante; null = el del cliente.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Vendedor { get; set; }
    /// <summary>
    /// "Incluir en reparto/acopio" (ChkReparto de V_mv_vta): la mercadería queda pendiente de entrega (IdReparto = -1).
    /// Null = el valor por defecto del cliente (FCC_Sin_OC) o el fijado por configuración.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? IncluirEnReparto { get; set; }
    /// <summary>Condición de venta elegida (V_TA_Cpra_Vta); null = la del cliente. Con 0 días es contado, desde 1 día es cuenta corriente.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CondicionVenta { get; set; }
    /// <summary>Motivo de venta elegido (V_TA_MotivoVta); null = el del cliente.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? MotivoVenta { get; set; }
    /// <summary>Lugar de entrega (hasta 200 caracteres: V_MV_CPTE.TRANSPORTE_NOMBRE + TRANSPORTE_DOMICILIO, como FrmDatosReparto).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? LugarEntrega { get; set; }
    /// <summary>Fecha de entrega (V_MV_CPTE.FechaEntrega); null = la del comprobante.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FechaEntrega { get; set; }
    /// <summary>Factura ya emitida en la web de ARCA (talonario manual): número, CAE y vencimiento informados por el usuario.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? NumeroManual { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CaeManual { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? VtoCaeManual { get; set; }
    public List<CargaComprobantesDirectaLinea> Lineas { get; set; } = [];
    /// <summary>
    /// Descuento final sobre todo el comprobante, en porcentaje (para redondear o bonificar). Se reparte entre los renglones
    /// como un descuento adicional, así IVA y asiento cierran solos. Lo gobierna el permiso V_Descuentos del usuario.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DescuentoFinalPorcentaje { get; set; }
    /// <summary>Descuento final como importe sobre el total con IVA; si viene, manda sobre el porcentaje.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DescuentoFinalImporte { get; set; }
    /// <summary>Medios de pago de una venta de contado (condición de venta con 0 días); vacío en cuenta corriente.</summary>
    public List<CargaComprobantesPago> Pagos { get; set; } = [];
    /// <summary>
    /// Factura generada por la facturación automática (MA_CUENTAS_AUTOCPTES): al grabar actualiza
    /// FechaUltMov y suma una cuota, igual que v_FacturacionAutomatica.vbp. Null en las cargas comunes.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? FacturacionAutomaticaCuenta { get; set; }
    /// <summary>
    /// Sucursal del cliente (MA_CUENTASSUC.SUCURSAL, V_MV_CPTE.SucursalCuenta). 0 = el cliente principal.
    /// Con sucursal, el receptor sale de <see cref="Services.CargaComprobantesReceptor"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SucursalCuenta { get; set; }
}

/// <summary>Medio de pago de la cobranza de contado: cuenta de MA_CUENTAS con MEDIODEPAGO (como el POS).</summary>
public sealed class CargaComprobantesPago
{
    public string CodigoMedioPago { get; set; } = "";
    /// <summary>Cero en un único medio: se completa con el total del comprobante.</summary>
    public decimal Importe { get; set; }
}

public sealed class CargaComprobantesDirectaLinea
{
    /// <summary>Vacío en un renglón de "otros conceptos" (sin artículo): se usa <see cref="Concepto"/>.</summary>
    public string Articulo { get; set; } = "";
    /// <summary>Texto de un renglón de otros conceptos (V_MV_CPTE_OBSERV); requiere PrecioUnitarioNeto.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Concepto { get; set; }
    /// <summary>Otro concepto no gravado (AlicIVA = -1 en Alfa Gestión).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ConceptoNoGravado { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool EsConcepto => string.IsNullOrWhiteSpace(Articulo) && Concepto is not null;
    public decimal Cantidad { get; set; } = 1;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Bultos { get; set; }
    /// <summary>Unidad de medida del renglón (como la columna UD del legacy); vacía = la unidad base del artículo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Unidad { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PrecioUnitarioNeto { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Descuento { get; set; }
    /// <summary>Artículo con PideEquivalencia: <see cref="Bultos"/> es la cantidad equivalente cargada a mano y no convierte la cantidad.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PideEquivalencia { get; set; }
}

/// <summary>Datos del cliente elegido en la carga directa (tarjeta del encabezado).</summary>
public sealed class CargaComprobantesClienteResumen
{
    public string Codigo { get; set; } = "";
    public string RazonSocial { get; set; } = "";
    public string DocumentoTipo { get; set; } = "";
    public string Documento { get; set; } = "";
    public string CondicionIva { get; set; } = "";
    public string Domicilio { get; set; } = "";
    public string Localidad { get; set; } = "";
    public string Provincia { get; set; } = "";
    public string Telefono { get; set; } = "";
    public string Mail { get; set; } = "";
    public string VendedorCodigo { get; set; } = "";
    public string VendedorNombre { get; set; } = "";
    public string CondicionVenta { get; set; } = "";
    /// <summary>Código de la condición de venta del cliente (la descripción está en <see cref="CondicionVenta"/>).</summary>
    public string CondicionVentaCodigo { get; set; } = "";
    public string MotivoVentaCodigo { get; set; } = "";
    /// <summary>LugarEntrega del cliente; vacío si no tiene (el legacy toma entonces domicilio y localidad).</summary>
    public string LugarEntrega { get; set; } = "";
    public int DiasVencimiento { get; set; }
    public string ListaCodigo { get; set; } = "";
    public string ListaNombre { get; set; } = "";
    public int Clase { get; set; }
    public string ClaseNombre { get; set; } = "";
    public decimal LimiteCredito { get; set; }
    /// <summary>Descuento (%) del cliente: se ofrece como descuento final de la carga.</summary>
    public decimal Descuento { get; set; }
    public bool Bloqueado { get; set; }
    /// <summary>MA_CUENTASADIC.FCC_Sin_OC: el cliente entra por defecto en reparto/acopio.</summary>
    public bool IncluirEnReparto { get; set; }
}

public sealed record CargaComprobantesPoliticaPrecio(bool PuedeEditarPrecio, bool PuedeEditarDescuento,
    decimal MaximoDescuento, decimal? MaximoDescuentoLinea = null);
