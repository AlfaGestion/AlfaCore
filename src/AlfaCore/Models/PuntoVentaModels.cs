using System.Globalization;

namespace AlfaCore.Models;

public sealed class PuntoVentaContextDto
{
    public string UsuarioActual { get; init; } = string.Empty;
    public string SistemaActual { get; init; } = string.Empty;
    public string SesionSqlActiva { get; init; } = string.Empty;
    public string CajaActual { get; init; } = string.Empty;
    public bool EsAdministrador { get; init; }
    public bool UsaProforma { get; init; } = true;
    /// <summary>USAFCELECTRONICA = SI. Con NO el POS no ofrece ni graba FC/NC: sin factura electrónica
    /// habilitada esos comprobantes saldrían sin CAE.</summary>
    public bool UsaFacturaElectronica { get; init; }
    public bool VerProformaUsuario { get; init; } = true;
    public string TipoComprobanteDefault { get; init; } = "FC";
    public string SucursalDefault { get; init; } = "0001";
    public string LetrasDisponibles { get; init; } = string.Empty;
    public string FuenteSucursal { get; init; } = string.Empty;
    public bool UsaCajaDefault { get; init; }
}

public static class PuntoVentaComprobanteKeys
{
    public const string Factura = "FC";
    public const string Proforma = "FP";
    public const string NotaPedido = "NP";
    public const string Remito = "RM";
    public const string NotaCredito = "NC";
    public const string NotaCreditoProforma = "NCFP";

    public static readonly IReadOnlyList<string> Todos = [Factura, Proforma, NotaPedido, Remito, NotaCredito, NotaCreditoProforma];
}

public static class PuntoVentaComprobantePermissionKeys
{
    public const string Factura = "D6054-COMPROBANTE-FC";
    public const string Proforma = "D6054-COMPROBANTE-FP";
    public const string NotaPedido = "D6054-COMPROBANTE-NP";
    public const string Remito = "D6054-COMPROBANTE-RM";
    public const string NotaCredito = "D6054-COMPROBANTE-NC";
    public const string NotaCreditoProforma = "D6054-COMPROBANTE-NCFP";
    public const string NotaDebito = "D6054-COMPROBANTE-ND";
    public const string Presupuesto = "D6054-COMPROBANTE-PR";

    /// <summary>Clave de permiso de un tipo de comprobante de la Carga de comprobantes (FC, NC, ND, FP, NCFP, PR, NP, RM); vacío si no se controla.</summary>
    public static string ParaTc(string tc) => tc.Trim().ToUpperInvariant() switch
    {
        "ND" => NotaDebito,
        "PR" => Presupuesto,
        var otro => Para(otro)
    };

    public static string Para(string comprobante) => comprobante.Trim().ToUpperInvariant() switch
    {
        PuntoVentaComprobanteKeys.Factura => Factura,
        PuntoVentaComprobanteKeys.Proforma => Proforma,
        PuntoVentaComprobanteKeys.NotaPedido => NotaPedido,
        PuntoVentaComprobanteKeys.Remito => Remito,
        PuntoVentaComprobanteKeys.NotaCredito => NotaCredito,
        PuntoVentaComprobanteKeys.NotaCreditoProforma => NotaCreditoProforma,
        _ => string.Empty
    };
}

public sealed class PuntoVentaCatalogFiltersDto
{
    public string Texto { get; set; } = string.Empty;
    public string IdFamilia { get; set; } = string.Empty;
    public string IdRubro { get; set; } = string.Empty;
    /// <summary>Punto de venta: aplica su lista/clase de precio y sus rubros (0 = sin punto de venta).</summary>
    public int IdPuntoVenta { get; set; }
    /// <summary>No limita a los rubros del punto de venta (tecla de la botonera con un rubro o artículo de otro).</summary>
    public bool IgnorarRubrosPuntoVenta { get; set; }
    /// <summary>Si se informa, trae exactamente esos artículos (ignora rubro y rubros del punto de venta).</summary>
    public IReadOnlyList<string>? Codigos { get; set; }
    /// <summary>Si se informa, limita a estos rubros (grupo de la botonera).</summary>
    public IReadOnlyList<string>? IdRubros { get; set; }
    public int TamanioPagina { get; set; } = 24;
    public int Pagina { get; set; } = 1;
}

public static class PuntoVentaCatalogoKeys
{
    public const string Top = "@TOP@";
}

public sealed class PuntoVentaCatalogDto
{
    public IReadOnlyList<PuntoVentaArticleDto> Articulos { get; init; } = [];
    public string ListaPrecioActual { get; init; } = string.Empty;
    public string NombreListaPrecioActual { get; init; } = string.Empty;
    public string ClasePrecioActual { get; init; } = "1";
    public string ClasePrecioOfertaActual { get; init; } = string.Empty;
    public bool UsaPrecioFallback { get; init; }
    public bool TieneMasResultados { get; init; }
    public int PaginaActual { get; init; } = 1;
}

public sealed class PuntoVentaFamilyDto
{
    public string IdFamilia { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
}

public sealed class PuntoVentaArticleDto
{
    public string IdArticulo { get; init; } = string.Empty;
    public string CodigoBarra { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public string Presentacion { get; init; } = string.Empty;
    public string Procedencia { get; init; } = string.Empty;
    public string IdFamilia { get; init; } = string.Empty;
    public string Familia { get; init; } = string.Empty;
    public string IdRubro { get; init; } = string.Empty;
    public string IdUnidad { get; init; } = string.Empty;
    public decimal PrecioUnitario { get; init; }
    public decimal PrecioOriginal { get; init; }
    public bool EsPrecioOferta { get; init; }
    /// <summary>Descuento (%) del cliente de la venta (VT_CLIENTES.Descuento); 0 si no tiene o es consumidor final sin descuento.</summary>
    public decimal DescuentoCliente { get; init; }
    public decimal TasaIva { get; init; }
    public bool Exento { get; init; }
    public bool NoControlaStock { get; init; }
    public bool Pesable { get; init; }
    public string RutaImagen { get; init; } = string.Empty;
}

public sealed class PuntoVentaCartItemDto
{
    public Guid LineaId { get; set; } = Guid.NewGuid();
    public IReadOnlyList<PuntoVentaAdicionalAplicado> Adicionales { get; set; } = [];
    public int? IdLineaPedidoSalon { get; set; }
    /// <summary>Renglón de una NP cuando la factura se carga desde el mismo POS.</summary>
    public int? OrigenLineaId { get; set; }
    public string IdArticulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Presentacion { get; set; } = string.Empty;
    public decimal PrecioUnitario { get; set; }
    public decimal PrecioOriginal { get; set; }
    public bool EsPrecioOferta { get; set; }
    public decimal Cantidad { get; set; } = 1m;
    public decimal TasaIva { get; set; }
    public bool Exento { get; set; }
    public bool NoGravado { get; set; }
    public string Familia { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    /// <summary>
    /// Descuento (%) sobre el precio de lista de este renglón (el del cliente). <see cref="PrecioUnitario"/> sigue siendo el de
    /// lista; <see cref="Subtotal"/> y lo que se cobra ya lo llevan descontado, y <c>sp_web_CpteInsumos</c> recibe el
    /// precio con descuento más este porcentaje para dejar el renglón con su descuento, como Alfa Gestión.
    /// </summary>
    public decimal DescuentoPorc { get; set; }
    /// <summary>Precio unitario que se cobra: el de lista menos el descuento.</summary>
    public decimal PrecioCobrado => DescuentoPorc > 0 ? Math.Round(PrecioUnitario * (1m - DescuentoPorc / 100m), 4) : PrecioUnitario;
    public decimal Subtotal => Math.Round(Cantidad * PrecioCobrado, 2);
}

public sealed class PuntoVentaArticleImageDto
{
    public string RutaCompleta { get; init; } = string.Empty;
    public string MimeType { get; init; } = "application/octet-stream";
    public string NombreArchivo { get; init; } = string.Empty;
}

public sealed class PuntoVentaSettingsDto
{
    public string ClasePrecioDefault { get; set; } = "1";
    /// <summary>Dígitos mínimos del teléfono de una nota de pedido (TA_CONFIGURACION: NP_TELEFONO_MIN_DIGITOS).</summary>
    /// <summary>Horario de entrega de las NP (TA_CONFIGURACION: NP_HORA_ENTREGA_DESDE / HASTA / PASO_MIN).</summary>
    public TimeOnly NpHoraEntregaDesde { get; set; } = AlfaCore.Services.HoraEntregaFranjas.DesdePorDefecto;
    public TimeOnly NpHoraEntregaHasta { get; set; } = AlfaCore.Services.HoraEntregaFranjas.HastaPorDefecto;
    public int NpHoraEntregaPasoMin { get; set; } = AlfaCore.Services.HoraEntregaFranjas.PasoMinPorDefecto;
    public int NpTelefonoMinDigitos { get; set; } = AlfaCore.Services.PuntoVentaNpValidacion.TelefonoMinDigitosPorDefecto;
    public string ComprobanteHabitual { get; set; } = "FC";
    public string SucursalDefault { get; set; } = string.Empty;
    public bool UsaProforma { get; set; } = true;
    public string VerificadorRutaImagenes { get; set; } = string.Empty;
    public string CuentaConsumidorFinal { get; set; } = string.Empty;
    public string CuentaCaja { get; set; } = string.Empty;
    public string CuentaVentasOtrosConceptos { get; set; } = string.Empty;
    /// <summary>Clave para cancelar la venta, vaciar el carrito y cerrar la pantalla de facturación (TPV_ClaveCancelar). Vacía = no pide.</summary>
    public string ClaveCancelar { get; set; } = string.Empty;
    /// <summary>Clave para cargar una cantidad negativa (TPV_ClaveCantidadNegativa). Vacía = no pide.</summary>
    public string ClaveCantidadNegativa { get; set; } = string.Empty;
    /// <summary>Clave para emitir una nota de crédito NC/NCFP (TPV_ClaveNotaCredito). Vacía = no pide.</summary>
    public string ClaveNotaCredito { get; set; } = string.Empty;
    public bool CobranzaPFSoloEfectivo { get; set; }
    public string RutaImagenesLegacy { get; set; } = string.Empty;
    public string EmailServer { get; set; } = string.Empty;
    public string EmailPort { get; set; } = string.Empty;
    public string EmailCuenta { get; set; } = string.Empty;
    public string EmailPassword { get; set; } = string.Empty;
    public string EmailSsl { get; set; } = string.Empty;
    public string FtpCodigoCta { get; set; } = string.Empty;
    public string MedioDePagoContado { get; set; } = string.Empty;
    /// <summary>Si está activo, el recargo de tarjeta se informa como importe sin IVA.</summary>
    public bool RecargoTarjetaSinIva { get; set; }
    /// <summary>Radio máximo de entrega. Vacío = sin límite configurado.</summary>
    public string DistanciaMaximaEntregaKm { get; set; } = string.Empty;
    public bool RelacionaCobranzasConNotasPedido { get; set; }
    public string ModalidadReciboAnticipo { get; set; } = PuntoVentaReciboAnticipoModalidadKeys.NoImprimir;
    public string FormatoReciboAnticipo { get; set; } = PuntoVentaReciboAnticipoFormatoKeys.Ticket80;
    public bool ReciboAnticipoMuestraEmpresa { get; set; } = true;
    public bool ReciboAnticipoMuestraPedido { get; set; } = true;
    public bool ReciboAnticipoMuestraCliente { get; set; } = true;
    public bool ReciboAnticipoMuestraImportes { get; set; } = true;
    public bool ReciboAnticipoMuestraMediosPago { get; set; } = true;
    public bool ReciboAnticipoMuestraEntrega { get; set; } = true;
    public bool ReciboAnticipoMuestraUsuario { get; set; } = true;
    public bool CargaRapidaGrafica { get; set; }
    public string ModoIngresoRapido { get; set; } = "DESHABILITADO";
    /// <summary>Muestra la etiqueta "Oferta $..." sobre los artículos en oferta del punto de venta.</summary>
    public bool MostrarBadgeOferta { get; set; } = true;
    /// <summary>Oculta el input de código/código de barras del facturador para este punto de venta.</summary>
    public bool OcultarCodigoBarra { get; set; }
    public bool TecladoAlCostado { get; set; }
    public bool TicketCompacto { get; set; }
    public bool RemitosSoloDelDia { get; set; }
    public string ImporteRapido1 { get; set; } = "1000";
    public string ImporteRapido2 { get; set; } = "2000";
    public string ImporteRapido3 { get; set; } = "5000";
    public string ImporteRapido4 { get; set; } = "10000";
    public string ImporteRapido5 { get; set; } = "20000";
    public string ImporteRapido6 { get; set; } = "50000";
    public string CantidadRapida1 { get; set; } = "0.25";
    public string CantidadRapida2 { get; set; } = "0.5";
    public string CantidadRapida3 { get; set; } = "1";
    public string CantidadRapida4 { get; set; } = "6";
    public string CantidadRapida5 { get; set; } = "12";
    public string CantidadRapida6 { get; set; } = "0";
    /// <summary>Override opcional del POS. Null = tomar el formato del Diseñador de comprobantes.</summary>
    public int? ImporteDecimalesOverride { get; set; }
    /// <summary>Override opcional del POS. Null = tomar el formato del Diseñador de comprobantes.</summary>
    public int? CantidadDecimalesOverride { get; set; }
    public int ImporteDecimales { get; set; } = 2;
    public int CantidadDecimales { get; set; } = 2;
    public bool MostrarSignoPesos { get; set; } = true;
    public bool SeparadorMilesImportes { get; set; } = true;
    public bool SeparadorMilesCantidades { get; set; } = true;
    public bool ConfirmarCantidadPrecio { get; set; }
}

public enum PosIngresoRapidoModo
{
    Importe,
    Cantidad
}

public sealed record PosIngresoRapidoConfirmado(PosIngresoRapidoModo Modo, decimal Valor);

public static class PosIngresoRapidoCalculador
{
    public static bool TryParse(string? texto, out decimal valor)
    {
        var normalizado = (texto ?? string.Empty).Trim().Replace(',', '.');
        return decimal.TryParse(normalizado, NumberStyles.Number, CultureInfo.InvariantCulture, out valor);
    }

    public static bool TryCalcularCantidad(
        PosIngresoRapidoConfirmado ingreso,
        decimal precioUnitario,
        out decimal cantidad,
        out string error)
    {
        cantidad = 0m;
        error = string.Empty;
        if (ingreso.Valor <= 0m)
        {
            error = "Ingresá un valor mayor que cero.";
            return false;
        }

        cantidad = ingreso.Modo == PosIngresoRapidoModo.Importe
            ? precioUnitario > 0m ? ingreso.Valor / precioUnitario : 0m
            : ingreso.Valor;

        if (ingreso.Modo == PosIngresoRapidoModo.Importe && precioUnitario <= 0m)
        {
            error = "El artículo no tiene un precio unitario válido para calcular la cantidad.";
            return false;
        }

        if (cantidad <= 0m)
        {
            error = "La cantidad calculada debe ser mayor que cero.";
            return false;
        }

        if (cantidad != decimal.Round(cantidad, 4, MidpointRounding.ToEven))
        {
            error = "El importe no produce una cantidad representable para este artículo.";
            return false;
        }

        return true;
    }
}

public sealed class PuntoVentaRubroDto
{
    public string IdRubro { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public int? Color { get; init; }
}

public sealed class PuntoVentaPaymentMethodDto
{
    public string Codigo { get; init; } = string.Empty;
    public string CodigoOpcional { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public string MedioDePago { get; init; } = string.Empty;
    public string Moneda { get; init; } = string.Empty;
    public bool EsMasUtilizado { get; init; }
}

public sealed class PuntoVentaPaymentLineDto
{
    public string CodigoMedioPago { get; set; } = string.Empty;
    public string DescripcionMedioPago { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public decimal Recargo { get; set; }
    public bool EsAnticipo { get; set; }
    public int IdCobranzaAnticipo { get; set; }
    public string ComprobanteAnticipo { get; set; } = string.Empty;
}

public sealed class PuntoVentaSaleRequestDto
{
    public int? IdPedidoSalon { get; set; }
    /// <summary>Id de una NP existente cuando se están guardando sus modificaciones.</summary>
    public int? IdNotaPedidoEdicion { get; set; }
    public int? IdNotaPedidoOrigen { get; set; }
    public string ComprobanteNotaPedidoOrigen { get; set; } = string.Empty;
    /// <summary>Tipo del pendiente que se factura: NP (pedido) o RM (remito).</summary>
    public string TcOrigenPendiente { get; set; } = "NP";
    public int IdCobranzaAnticipo { get; set; }
    public string ComprobanteCobranzaAnticipo { get; set; } = string.Empty;
    public decimal ImporteAnticipo { get; set; }
    /// <summary>Solo NC / NCFP: tipo y comprobante que corrige (obligatorios).</summary>
    public string TcOrigen { get; set; } = string.Empty;
    public string ComprobanteOrigen { get; set; } = string.Empty;
    public string CuentaCliente { get; set; } = string.Empty;
    public PuntoVentaClienteEventualDto? ClienteEventual { get; set; }
    public string Vendedor { get; set; } = string.Empty;
    public DateTime Fecha { get; set; } = DateTime.Today;
    public DateTime? FechaEntrega { get; set; }
    public string NombreContacto { get; set; } = string.Empty;
    public string TelefonoContacto { get; set; } = string.Empty;
    public string DocumentoContacto { get; set; } = string.Empty;
    public bool EsEntregaADomicilio { get; set; }
    public string DomicilioEntrega { get; set; } = string.Empty;
    public string LocalidadEntrega { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    /// <summary>Marca una NP como ya facturada cuando la factura se realizó fuera de este POS.</summary>
    public bool YaFacturada { get; set; }
    public string TipoComprobante { get; set; } = "FC";
    public string Sucursal { get; set; } = "0001";
    public string Letra { get; set; } = string.Empty;
    public IReadOnlyList<PuntoVentaCartItemDto> Items { get; init; } = [];
    public IReadOnlyList<PuntoVentaPaymentLineDto> Pagos { get; init; } = [];
    public IReadOnlyList<PuntoVentaNpAnticipoEdicionDto> AnticiposEdicion { get; init; } = [];
    /// <summary>Callback de presentación del POS. No forma parte de la operación SQL.</summary>
    public Func<string, Task>? Progreso { get; init; }
}

/// <summary>Un comprobante que una nota de crédito puede corregir.</summary>
public sealed class PuntoVentaComprobanteOrigenDto
{
    public string Tc { get; init; } = string.Empty;
    public string IdComprobante { get; init; } = string.Empty;
    public DateTime Fecha { get; init; }
    public string Cuenta { get; init; } = string.Empty;
    public string Cliente { get; init; } = string.Empty;
    public decimal Importe { get; init; }
    public string Numero => IdComprobante.Length >= 13
        ? $"{IdComprobante[..4]}-{IdComprobante.Substring(4, 8)}-{IdComprobante[12]}"
        : IdComprobante;
}

public sealed class PuntoVentaClienteEventualDto
{
    public string RazonSocial { get; init; } = string.Empty;
    public string DocumentoTipo { get; init; } = string.Empty;
    public string NumeroDocumento { get; init; } = string.Empty;
    public string Domicilio { get; init; } = string.Empty;
    public string Localidad { get; init; } = string.Empty;
    public string Provincia { get; init; } = string.Empty;
    public string CodigoPostal { get; init; } = string.Empty;
    public string CondicionIva { get; init; } = string.Empty;
}

public sealed class PuntoVentaSaleResultDto
{
    public int IdComprobante { get; init; }
    public int IdCobranza { get; init; }
    public bool PedidoSalonCerrado { get; init; }
    public string TipoComprobante { get; init; } = string.Empty;
    public string Sucursal { get; init; } = string.Empty;
    public string Numero { get; init; } = string.Empty;
    public string Letra { get; init; } = string.Empty;
    public string IdComprobanteTexto { get; init; } = string.Empty;
    public decimal Total { get; init; }
    /// <summary>"NoAplica" (facturación electrónica apagada/no configurada), "Aprobado", "Rechazado" o
    /// "Pendiente" (ARCA no respondió y el modo de fallo es DEGRADADO). Ver ArcaCaeEstado.</summary>
    public string CaeEstado { get; init; } = "NoAplica";
    public string? Cae { get; init; }
    public DateTime? CaeVencimiento { get; init; }
    public string? CaeMotivo { get; init; }
}

public sealed class PuntoVentaReceiptEmailRequestDto
{
    public int IdComprobante { get; init; }
    public string TipoComprobante { get; init; } = string.Empty;
    public string IdComprobanteTexto { get; init; } = string.Empty;
    public string Destinatario { get; init; } = string.Empty;
}

public sealed class PuntoVentaReceiptContextDto
{
    public string Empresa { get; init; } = string.Empty;
    public string Direccion { get; init; } = string.Empty;
    public string Telefono { get; init; } = string.Empty;
    public string EmailSugerido { get; init; } = string.Empty;
}

public sealed class PuntoVentaReceiptListItemDto
{
    public int IdComprobante { get; init; }
    public string TipoComprobante { get; init; } = string.Empty;
    public string IdComprobanteTexto { get; init; } = string.Empty;
    public DateTime? FechaHora { get; init; }
    public string Cliente { get; init; } = string.Empty;
    public decimal Total { get; init; }
    public bool Impreso { get; init; }
}

public sealed class PuntoVentaReceiptDataDto
{
    public PuntoVentaSaleResultDto Resultado { get; init; } = new();
    public PuntoVentaReceiptContextDto Contexto { get; init; } = new();
    public IReadOnlyList<PuntoVentaCartItemDto> Items { get; init; } = [];
    public IReadOnlyList<PuntoVentaPaymentLineDto> Pagos { get; init; } = [];
    public bool Impreso { get; init; }
}

public sealed class PuntoVentaCuentaImputacionDto
{
    public string Codigo { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
}

public sealed class PuntoVentaMovimientoCajaRequestDto
{
    public string Tipo { get; set; } = "I";
    public decimal Importe { get; set; }
    public string Cuenta { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
}

public sealed class PuntoVentaMovimientoCajaResultDto
{
    public bool Ok { get; init; }
    public string Mensaje { get; init; } = string.Empty;
}

public sealed class PuntoVentaMovimientoCajaDetalleDto
{
    public string Cuenta { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public string Detalle { get; init; } = string.Empty;
    public DateTime Fecha { get; init; }
    public string Tc { get; init; } = string.Empty;
    public string IdComprobante { get; init; } = string.Empty;
    public decimal Importe { get; init; }
    public string Usuario { get; init; } = string.Empty;
    public string TipoMovimiento { get; init; } = string.Empty;
}

public sealed class PuntoVentaConsolidadoCajaDto
{
    public string IdCajas { get; init; } = string.Empty;
    public string Cuenta { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public decimal Ingresos { get; init; }
    public decimal Egresos { get; init; }
    public decimal Saldo { get; init; }
    public string Moneda { get; init; } = string.Empty;
    public decimal Cotizacion { get; init; }
}
