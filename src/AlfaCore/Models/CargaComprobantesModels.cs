namespace AlfaCore.Models;

public sealed class CargaComprobantesFiltro
{
    public string TipoOrigen { get; set; } = "NP";
    public string Busqueda { get; set; } = string.Empty;
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public string Vendedor { get; set; } = string.Empty;
    public string Zona { get; set; } = string.Empty;
    public string UnidadNegocio { get; set; } = string.Empty;
    public string Deposito { get; set; } = string.Empty;
    /// <summary>Solo para el origen "FA" (facturación automática): fecha a facturar; vacía = hoy.</summary>
    public DateTime? FechaFacturacion { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

/// <summary>
/// Mail de comprobantes: mismas claves que v_FacturacionAutomatica.vbp (TP_V_factAutomatica_txtAsunto,
/// TP_V_factAutomatica_txtmensaje, TP_V_factAutomatica_chkemailauto), así el texto se comparte con el VB6.
/// </summary>
public sealed class ComprobanteMailConfig
{
    public string Asunto { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
    public bool EnviarAlEmitir { get; set; }
    /// <summary>Si tiene un mail, todos los envíos van ahí (para probar sin escribirle a los clientes).</summary>
    public string MailPrueba { get; set; } = string.Empty;

    // ── Compartir por WhatsApp (claves propias de AlfaCore, grupo VENTAS: VENTAS-WA-COMPROBANTE-*) ──
    /// <summary>Número de Conversaciones que envía; 0 = el único activo o el predeterminado.</summary>
    public int IdNumeroWhatsApp { get; set; }
    /// <summary>Plantilla aprobada con encabezado DOCUMENT (la factura va como PDF adjunto); 0 = elegir al compartir.</summary>
    public long IdPlantillaWhatsApp { get; set; }
    /// <summary>Si tiene un celular, todos los WhatsApp de comprobantes van ahí (para probar sin escribirle a los clientes).</summary>
    public string WhatsAppPrueba { get; set; } = string.Empty;

    /// <summary>
    /// Mensaje que se usa (y se muestra en la configuración) mientras la base no tiene uno propio
    /// (TP_V_FACTAUTOMATICA_TXTMENSAJE vacío). No se graba solo: así una base que todavía envía desde
    /// Alfa Gestión no recibe la marca &lt;PORTAL&gt;, que el escritorio no reemplaza.
    /// </summary>
    public const string MensajePredeterminado = """
        Hola, <NOMBRE>.

        Te enviamos adjunta la factura correspondiente al período <PERIODO>.

        Datos del comprobante:
        <DETALLEFACTURA>

        Datos para el pago:
        <FORMADEPAGO>

        Podés ver esta factura, tu cuenta corriente y tus comprobantes desde tu portal, sin usuario ni clave:
        <PORTAL>

        Ante cualquier consulta, quedamos a disposición.

        Saludos.
        """;

    public static readonly IReadOnlyList<(string Marca, string Descripcion)> Marcas =
    [
        ("<PERIODO>", "Mes y año del comprobante (ej. 11-2026)"),
        ("<NOMBRE>", "Razón social del cliente"),
        ("<FORMADEPAGO>", "Forma de pago de la unidad de negocio (configuración FormaDePago_UN_x)"),
        ("<DETALLEFACTURA>", "Fecha, número y total del comprobante"),
        ("<PORTAL>", "Botón «Ver mi cuenta en el portal»: enlace personal al Portal Cliente sin usuario ni clave (vence a los VENTAS-MAIL-PORTAL-DIAS días, 30 por defecto). Se genera al enviar; Alfa Gestión no la reemplaza")
    ];
}

/// <summary>Mail listo para revisar antes de enviar (visor de comprobantes).</summary>
public sealed class ComprobanteMailBorrador
{
    public string Tc { get; set; } = string.Empty;
    public string IdComprobante { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public string Para { get; set; } = string.Empty;
    public string Asunto { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
    public string? MailPrueba { get; set; }
    public string? UltimoEnvio { get; set; }
}

public sealed class ComprobanteMailResultado
{
    public bool Enviado { get; set; }
    public string Para { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
}

/// <summary>Plantilla de WhatsApp que puede llevar la factura: aprobada, activa y con encabezado DOCUMENT.</summary>
public sealed class ComprobanteWhatsAppPlantilla
{
    public long IdPlantilla { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Cuerpo { get; set; } = string.Empty;
}

/// <summary>WhatsApp listo para revisar antes de compartir un comprobante (visor de comprobantes).</summary>
public sealed class ComprobanteWhatsAppBorrador
{
    public string Tc { get; set; } = string.Empty;
    public string IdComprobante { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    /// <summary>Celular del cliente (contacto de cobranzas, si no el del cliente); editable.</summary>
    public string Telefono { get; set; } = string.Empty;
    public long IdPlantilla { get; set; }
    public IReadOnlyList<ComprobanteWhatsAppPlantilla> Plantillas { get; set; } = [];
    /// <summary>Valores de las variables {{N}} por plantilla, para la vista previa.</summary>
    public IReadOnlyDictionary<long, IReadOnlyList<string>> Valores { get; set; } = new Dictionary<long, IReadOnlyList<string>>();
    public string? TelefonoPrueba { get; set; }
    /// <summary>Por qué no se puede compartir por WhatsApp (sin números, sin plantillas con PDF...). Vacío = se puede.</summary>
    public string Problema { get; set; } = string.Empty;
    /// <summary>El problema es que no hay plantilla con PDF: se ofrece crearla.</summary>
    public bool FaltaPlantilla { get; set; }
}

/// <summary>Filtros del visor de comprobantes de ventas.</summary>
public sealed class ComprobantesVisorFiltro
{
    public string Tc { get; set; } = string.Empty;
    public string Busqueda { get; set; } = string.Empty;
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public string UnidadNegocio { get; set; } = string.Empty;
    public bool IncluirAnulados { get; set; } = true;
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    /// <summary>Columna de orden: fecha, tipo, numero, cliente, importe, unidad, usuario. Vacío = fecha.</summary>
    public string Orden { get; set; } = string.Empty;
    public bool Descendente { get; set; } = true;
}

/// <summary>Un comprobante de ventas en el visor (V_MV_CPTE).</summary>
public sealed class ComprobantesVisorFila
{
    public int Id { get; set; }
    public string Tc { get; set; } = string.Empty;
    public string TcDescripcion { get; set; } = string.Empty;
    public string IdComprobante { get; set; } = string.Empty;
    public int IdComplemento { get; set; }
    public DateTime? Fecha { get; set; }
    public string Cuenta { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public bool Anulada { get; set; }
    public string UnidadNegocio { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string? Cae { get; set; }
    /// <summary>Último envío por mail (V_MA_EMAILMOV): "02/11/2026 18:30 · a@b.com · OK".</summary>
    public string? UltimoMail { get; set; }
    /// <summary>Formato de pantalla: 0010-00000519 C.</summary>
    public string Numero => IdComprobante.Length == 13 ? $"{IdComprobante[..4]}-{IdComprobante.Substring(4, 8)} {IdComprobante[12..]}" : IdComprobante;
}

public sealed class ComprobantesVisorResultado
{
    public IReadOnlyList<ComprobantesVisorFila> Items { get; set; } = [];
    public int Total { get; set; }
    public decimal ImporteTotal { get; set; }
    public int PageNumber { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    /// <summary>Tipos de comprobante de ventas (V_TA_CPTE) para el filtro.</summary>
    public IReadOnlyList<CargaComprobantesOpcionFiltro> Tipos { get; set; } = [];
}

/// <summary>Resultado de validar o emitir la factura automática de un cliente.</summary>
public sealed class CargaComprobantesFacturacionAutomaticaResultado
{
    public string Cuenta { get; set; } = string.Empty;
    /// <summary>VALIDADA (vista previa, nada grabado), GRABADA, PENDIENTE (requiere recuperar) o ERROR.</summary>
    public string Estado { get; set; } = string.Empty;
    public string Letra { get; set; } = string.Empty;
    public int PuntoVenta { get; set; }
    public int Talonario { get; set; }
    public string? Tc { get; set; }
    public string? Comprobante { get; set; }
    public string? Cae { get; set; }
    public decimal Total { get; set; }
    public decimal Iva { get; set; }
    public string Concepto { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
    public Guid? Operacion { get; set; }
    public IReadOnlyList<CargaComprobantesFacturacionAutomaticaLinea> Lineas { get; set; } = [];
    /// <summary>Envío por mail de la factura emitida: null (no se pidió), ENVIADO o ERROR.</summary>
    public string? MailEstado { get; set; }
    public string? MailMensaje { get; set; }
}

public sealed record CargaComprobantesFacturacionAutomaticaLinea(string Texto, decimal Importe);

/// <summary>Cliente en condiciones de facturación automática a una fecha (consulta, como el VB6).</summary>
public sealed class CargaComprobantesFacturacionAutomaticaFila
{
    /// <summary>Código interno (MA_CUENTAS.CODIGO): abre la ficha del cliente.</summary>
    public string Cuenta { get; set; } = string.Empty;
    /// <summary>Código visible del cliente.</summary>
    public string CtaCodigo { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    /// <summary>Concepto tal como está en la ficha (puede tener la marca &lt;PERIODO&gt;).</summary>
    public string Concepto { get; set; } = string.Empty;
    /// <summary>Concepto con &lt;PERIODO&gt; reemplazado por el mes/año a facturar.</summary>
    public string ConceptoFactura { get; set; } = string.Empty;
    public string Tc { get; set; } = string.Empty;
    public string Periodicidad { get; set; } = string.Empty;
    /// <summary>Última facturación automática; null = nunca facturó.</summary>
    public DateTime? FechaUltimoMovimiento { get; set; }
    public string UnidadNegocio { get; set; } = string.Empty;
    public string Vendedor { get; set; } = string.Empty;
    public string VendedorNombre { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public int Conceptos { get; set; }
    /// <summary>Sucursal del cliente (MA_CUENTAS_AUTOCPTES.SucursalCuenta); 0 = principal. Cada sucursal es una factura.</summary>
    public int SucursalCuenta { get; set; }
    /// <summary>Razón social de la sucursal (MA_CUENTASSUC); vacío para la principal.</summary>
    public string SucursalNombre { get; set; } = string.Empty;
    /// <summary>Identidad de la fila: la cuenta, o «cuenta#sucursal» para una sucursal.</summary>
    public string Clave => Services.CargaComprobantesFacturacionAutomatica.Clave(Cuenta, SucursalCuenta);
}

public sealed class CargaComprobantesContexto
{
    /// <summary>HOMOLOGACION (base de prueba), PRODUCCION (emisión real) o DESHABILITADA (base real sin habilitar).</summary>
    public string ModoEmision { get; set; } = "HOMOLOGACION";
    public string ModoEmisionMotivo { get; set; } = string.Empty;
    /// <summary>
    /// Tipo inicial de un comprobante nuevo (TA_CONFIGURACION TPV_COMPROBANTE_DEFAULT). Vacío = factura
    /// electrónica, como siempre. Lo usan las demos de venta, que no tienen certificado de ARCA.
    /// </summary>
    public string TcDefault { get; set; } = string.Empty;
    public bool EmisionReal => ModoEmision == "PRODUCCION";
    public bool PuedeEmitir => ModoEmision != "DESHABILITADA";
    public Guid SesionId { get; set; }
    public string Sistema { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string UnidadNegocio { get; set; } = string.Empty;
    public bool AdminCentral { get; set; }
    public bool PuedeEditarPrecio { get; set; }
    public bool PuedeEditarDescuento { get; set; }
    public bool PuedeCambiarLista { get; set; }
    public bool PuedeCambiarClase { get; set; }
    /// <summary>RETAIL=SI: se vende siempre con lista y con la clase de venta fija.</summary>
    public bool Retail { get; set; }
    /// <summary>Clase fija de Retail, para mostrar ("4 · VENTA").</summary>
    public string ClaseRetail { get; set; } = string.Empty;
    /// <summary>TA_USUARIOS.ModificaCostos: puede ver costo y margen en el detalle de precios.</summary>
    public bool VeCostos { get; set; }
    public IReadOnlyList<CargaComprobantesOpcionFiltro> ListasPrecio { get; set; } = [];
    public IReadOnlyList<CargaComprobantesOpcionFiltro> ClasesPrecio { get; set; } = [];
    public bool EntregaParcial { get; set; }
    public bool DescargaStockRemitos { get; set; }
    /// <summary>UsaModuloRepartos: muestra "Incluir en reparto/acopio" en los comprobantes que sacan stock.</summary>
    public bool UsaModuloRepartos { get; set; }
    /// <summary>FijarEgresoPorReparto: toda salida de stock va a reparto (tilde fijo).</summary>
    public bool FijarEgresoPorReparto { get; set; }
    /// <summary>PideLugarEntrega: el lugar de entrega se pide siempre al grabar.</summary>
    public bool PideLugarEntrega { get; set; }
    /// <summary>CUENTACONSUMIDORFINAL: ese cliente paga exacto (sin pago parcial ni anticipo).</summary>
    public string CuentaConsumidorFinal { get; set; } = "";
    /// <summary>CARGA-VENTAS-PIDE-BULTOS=SI: la fila de ingreso pide la cantidad de bultos (si no, se calcula sola).</summary>
    public bool PideBultosEnCarga { get; set; }
    /// <summary>VendedorObligatorio=SI (legacy): el comprobante no se graba sin vendedor (el elegido o el del cliente).</summary>
    public bool VendedorObligatorio { get; set; }
    /// <summary>CARGA-VENTAS-CONSOLIDA-RENGLONES=SI: el mismo artículo y unidad se suman en un renglón (por defecto NO).</summary>
    public bool ConsolidaRenglones { get; set; }
    /// <summary>CARGA-VENTAS-PERMITE-PRECIO-CERO=SI: se acepta un renglón con precio 0 (bonificación).</summary>
    public bool PermitePrecioCero { get; set; }
    /// <summary>CARGA-VENTAS-BULTOS-IGUAL-CANTIDAD (por defecto SI, como el legacy): sin equivalencia en BL, bultos = cantidad.</summary>
    public bool BultosIgualCantidad { get; set; } = true;
    /// <summary>Condiciones de venta (V_TA_Cpra_Vta); Grupo = días de plazo (0 = contado).</summary>
    public IReadOnlyList<CargaComprobantesOpcionFiltro> CondicionesVenta { get; set; } = [];
    public IReadOnlyList<CargaComprobantesOpcionFiltro> MotivosVenta { get; set; } = [];
    /// <summary>DescargaStockxReparto: lo marcado en reparto no descarga stock (queda comprometido hasta la entrega).</summary>
    public bool DescargaStockPorReparto { get; set; }
    public int Decimales { get; set; } = 2;
    public bool PreciosFinales { get; set; }
    public bool PreciosFinalesNeto { get; set; }
    public bool RevalorizaRemitos { get; set; }
    public bool AjustaRedondeoTotal { get; set; }
    public bool UsaFacturaProforma { get; set; }
    /// <summary>TA_USUARIOS.VerProforma: el usuario puede cargar proformas (sin la columna o sin dato, sí).</summary>
    public bool VerProformaUsuario { get; set; } = true;
    /// <summary>TA_USUARIOS.V_Descuentos: el usuario puede dar un descuento final (sin la columna o sin dato, sí).</summary>
    public bool DescuentoFinalUsuario { get; set; } = true;
    public bool RobaIvaProforma { get; set; }
    public bool ProformaSinRegistracion { get; set; }
    public bool ArtExentoANoGrav { get; set; }
    public decimal AlicuotaGeneral { get; set; }
    public int PuntoVentaElectronico { get; set; }
    public IReadOnlyList<CargaComprobantesTalonario> Talonarios { get; set; } = [];
    public IReadOnlyList<CargaComprobantesTalonario> TalonariosDirecta { get; set; } = [];
    public IReadOnlyList<CargaComprobantesOpcionFiltro> Vendedores { get; set; } = [];
    public IReadOnlyList<CargaComprobantesOpcionFiltro> Zonas { get; set; } = [];
    public IReadOnlyList<CargaComprobantesOpcionFiltro> UnidadesNegocio { get; set; } = [];
    public IReadOnlyList<CargaComprobantesOpcionFiltro> Depositos { get; set; } = [];
    /// <summary>Comportamiento de la pantalla de carga directa según TA_CONFIGURACION (como Alfa Gestión).</summary>
    public CargaComprobantesPantalla Pantalla { get; set; } = new();
}

/// <summary>
/// Opciones de la pantalla de carga que en Alfa Gestión se configuran en TA_CONFIGURACION
/// (V_mv_vta.frm / ClsCmnCptes.InicializaGrids / ObtieneTabIndex). Todo se lee en un solo lugar.
/// </summary>
public sealed class CargaComprobantesPantalla
{
    /// <summary>V_DescuentoPorArticulos=SI: se muestra la columna % Dto. del renglón.</summary>
    public bool DescuentoPorRenglon { get; set; }
    /// <summary>VentasModificaDescuento: además del permiso del usuario, la base debe permitir editarlo.</summary>
    public bool ModificaDescuento { get; set; } = true;
    /// <summary>VentasModificaPrecio (solo NO lo bloquea, como el legacy cuando la clave existe).</summary>
    public bool ModificaPrecio { get; set; } = true;
    /// <summary>UsaListasDePrecios=SI: se muestra el selector de lista de precios.</summary>
    public bool UsaListas { get; set; }
    /// <summary>ConfirmaPrecio=SI: después de la cantidad siempre se pasa por el precio.</summary>
    public bool ConfirmaPrecio { get; set; }
    /// <summary>CodPidePrecio: código de artículo que obliga a ingresar el precio.</summary>
    public string CodigoPidePrecio { get; set; } = string.Empty;
    /// <summary>TIPOEAN: plantilla del código de balanza (ej. 0CCCCCPPPPPP). Vacío = sin interpretación.</summary>
    public string TipoEan { get; set; } = string.Empty;
    /// <summary>DECIMALESEAN: 0 a 4, divisor del importe/peso embebido en el código de balanza.</summary>
    public int DecimalesEan { get; set; }
    /// <summary>VentasMuestraImagenArticulo=SI: panel con la imagen del artículo que se carga o edita.</summary>
    public bool MuestraImagen { get; set; }
    /// <summary>Posición de ingreso (Sec_*, 1 = primero; 0 = orden natural) por campo de la cabecera.</summary>
    public IReadOnlyDictionary<string, int> Orden { get; set; } = new Dictionary<string, int>();
}

public sealed class CargaComprobantesOpcionFiltro
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    /// <summary>Dato asociado opcional (ej. unidad de negocio de un depósito).</summary>
    public string Grupo { get; set; } = string.Empty;
}

public sealed class CargaComprobantesElectronicaEstado
{
    public string Ambiente { get; set; } = string.Empty;
    public int PuntoVenta { get; set; }
    public long UltimaFacturaA { get; set; }
    public long UltimaFacturaB { get; set; }
    public long UltimaFacturaC { get; set; }
}

public sealed class CargaComprobantesElectronicaPrueba
{
    public Guid Operacion { get; set; }
    public int OrigenId { get; set; }
    public string Estado { get; set; } = "";
    public int PuntoVenta { get; set; }
    public int TipoComprobante { get; set; }
    public long Numero { get; set; }
    public decimal Importe { get; set; }
    public string? Cae { get; set; }
    public DateTime? Vencimiento { get; set; }
}

public sealed class CargaComprobantesTalonario
{
    public string Tc { get; set; } = "FC";
    public int Talonario { get; set; }
    public string UnidadNegocio { get; set; } = string.Empty;
    public string Letras { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    // Punto de venta por letra (V_TA_CPTE.x_SUC_DEFAULT), para mostrar el talonario como en Alfa.
    public int PuntoA { get; set; }
    public int PuntoB { get; set; }
    public int PuntoC { get; set; }
    public int PuntoX { get; set; }

    /// <summary>Puntos de venta del talonario por letra, agrupando las letras con el mismo punto: "A/B 0002 · C 0010".</summary>
    public string Puntos
    {
        get
        {
            var porLetra = new List<(string Letra, int Punto)>();
            foreach (var letra in (Letras ?? string.Empty).ToUpperInvariant().Distinct())
            {
                var punto = letra switch { 'A' => PuntoA, 'B' => PuntoB, 'C' => PuntoC, 'X' => PuntoX, _ => 0 };
                if (punto > 0) porLetra.Add((letra.ToString(), punto));
            }
            return string.Join(" · ", porLetra.GroupBy(x => x.Punto)
                .Select(g => $"{string.Join("/", g.Select(x => x.Letra))} {g.Key:0000}"));
        }
    }
}

public sealed class CargaComprobantesOrigen
{
    public int Id { get; set; }
    /// <summary>Sucursal del cliente en una carga directa (0 = principal). Ver CargaComprobantesReceptor.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SucursalCuenta { get; set; }
    public string Tc { get; set; } = string.Empty;
    public string Comprobante { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; }
    public string Cuenta { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public string UnidadNegocio { get; set; } = string.Empty;
    public string Deposito { get; set; } = string.Empty;
    public string Lista { get; set; } = string.Empty;
    public string Moneda { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public bool TieneReservas { get; set; }
    public bool TienePreparacion { get; set; }
    public bool TieneStock { get; set; }
    public bool TieneDevolucion { get; set; }
    public bool TieneOtrosDetalles { get; set; }
    public string Observaciones { get; set; } = string.Empty;
    public bool DatosCalculoDisponibles { get; set; }
    public bool ExentoIvaArticulos { get; set; }
    public bool TieneAjustesGlobales { get; set; }
    /// <summary>Descuento (%) del cliente (VT_CLIENTES.Descuento): en la carga directa es el descuento final por defecto.</summary>
    public decimal DescuentoCliente { get; set; }
    public bool TienePercepciones { get; set; }
    public IReadOnlyList<CargaComprobantesLineaOrigen> Lineas { get; set; } = [];
}

public sealed class CargaComprobantesLineaOrigen
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PrecioReferenciaNeto { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ReferenciaOrigenId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CantidadReferencia { get; set; }
    /// <summary>Carga directa: unidad base del artículo cuando el renglón se vende en otra unidad (IDUNIDADBASE).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UnidadBase { get; set; }
    /// <summary>Carga directa: unidades base que vale una unidad del renglón (CANTIDADUD del legacy); 0 = 1.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal FactorUnidad { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal EquivalenciaReferencia { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CostoReferencia { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal BultosReferencia { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal KilosReferencia { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public decimal MetrosCubicosReferencia { get; set; }
    /// <summary>Renglón de otros conceptos (sin artículo): se graba en V_MV_CPTE_OBSERV, sin stock.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EsConcepto { get; set; }
    public int Id { get; set; }
    public int Secuencia { get; set; }
    public string Articulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Unidad { get; set; } = string.Empty;
    public string Deposito { get; set; } = string.Empty;
    public decimal CantidadOriginal { get; set; }
    public decimal CoeficienteUnidad { get; set; }
    public decimal Pendiente { get; set; }
    public decimal Precio { get; set; }
    public decimal PrecioSinIva { get; set; }
    public decimal AlicuotaIva { get; set; }
    public decimal AlicuotaIvaRecargo { get; set; }
    public decimal ImpuestoInternoUnitario { get; set; }
    public decimal ItcUnitario { get; set; }
    public bool Exento { get; set; }
    public decimal Descuento { get; set; }
    public decimal TotalOriginal { get; set; }
    public int RenglonesArticulo { get; set; }
}

public sealed class CargaComprobantesCantidad
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int OrigenId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PrecioUnitarioNeto { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Descuento { get; set; }
    public int LineaId { get; set; }
    public decimal Cantidad { get; set; }
}

public sealed class CargaComprobantesSimulacion
{
    public decimal ImporteReferencia { get; set; }
    public int LineasSeleccionadas { get; set; }
    public string EfectoStock { get; set; } = string.Empty;
    public IReadOnlyList<string> Avisos { get; set; } = [];
    public CargaComprobantesLiquidacion? Liquidacion { get; set; }
    public IReadOnlyList<string> PendientesCalculo { get; set; } = [];
}

/// <summary>Liquidación de artículos con precios históricos; no autoriza emisión.</summary>
public sealed class CargaComprobantesLiquidacion
{
    public decimal NetoGravado { get; set; }
    public decimal NetoNoGravado { get; set; }
    public decimal Iva { get; set; }
    public decimal ImpuestosInternos { get; set; }
    public decimal Total { get; set; }
    public IReadOnlyList<CargaComprobantesLiquidacionLinea> Lineas { get; set; } = [];
    public IReadOnlyList<CargaComprobantesLiquidacionIva> Alicuotas { get; set; } = [];
}

public sealed class CargaComprobantesLiquidacionLinea
{
    public int LineaId { get; set; }
    public decimal Cantidad { get; set; }
    public decimal Neto { get; set; }
    public decimal Iva { get; set; }
    public decimal ImpuestosInternos { get; set; }
    public decimal Total { get; set; }
    public bool Exento { get; set; }
    public decimal Alicuota { get; set; }
}

public sealed class CargaComprobantesLiquidacionIva
{
    public decimal Alicuota { get; set; }
    public decimal Neto { get; set; }
    public decimal Iva { get; set; }
}
