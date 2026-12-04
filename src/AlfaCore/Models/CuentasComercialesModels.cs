namespace AlfaCore.Models;

public enum CuentaComercialTipo
{
    Cliente = 1,
    Proveedor = 2
}

public sealed class CuentaComercialFilters
{
    public string Texto { get; set; } = string.Empty;
    public bool? Activo { get; set; } = true;
    public bool? Bloqueado { get; set; }
    public string ProvinciaCodigo { get; set; } = string.Empty;
    public string PaisCodigo { get; set; } = string.Empty;
    /// <summary>Solo clientes: true = con facturación automática activa; false = sin; null = todos.</summary>
    public bool? FacturacionAutomatica { get; set; }
    /// <summary>Clave de columna (CuentaComercialViewColumnKeys); vacío = orden por defecto.</summary>
    public string OrdenarPor { get; set; } = string.Empty;
    public bool OrdenDescendente { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public sealed class CuentaComercialGridItemDto
{
    public bool EsEventual { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string ProvinciaCodigo { get; set; } = string.Empty;
    public string ProvinciaDescripcion { get; set; } = string.Empty;
    public string PaisCodigo { get; set; } = string.Empty;
    public string PaisDescripcion { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
    public string NumeroDocumento { get; set; } = string.Empty;
    public string DocumentoTipoCodigo { get; set; } = string.Empty;
    public string IvaCodigo { get; set; } = string.Empty;
    public string IvaDescripcion { get; set; } = string.Empty;
    public string IdVendedor { get; set; } = string.Empty;
    public string NombreVendedor { get; set; } = string.Empty;
    public string IdLista { get; set; } = string.Empty;
    public bool Bloqueado { get; set; }
    public bool Activo { get; set; } = true;
    public string Calle { get; set; } = string.Empty;
    public string CodigoPostal { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public string Piso { get; set; } = string.Empty;
    public string Departamento { get; set; } = string.Empty;
}

public class CuentaComercialSaveRequest
{
    public string CodigoOriginal { get; set; } = string.Empty;
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public string Calle { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public string Piso { get; set; } = string.Empty;
    public string Departamento { get; set; } = string.Empty;
    public string CodigoPostal { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string ProvinciaCodigo { get; set; } = string.Empty;
    public string PaisCodigo { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Fax { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
    public string Web { get; set; } = string.Empty;
    public string DocumentoTipoCodigo { get; set; } = string.Empty;
    public string NumeroDocumento { get; set; } = string.Empty;
    public string IvaCodigo { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    public decimal? LimiteCredito { get; set; }
    public string CondicionComercialCodigo { get; set; } = string.Empty;
    public string ListaPrecioCodigo { get; set; } = string.Empty;
    public short? Clase { get; set; }
    public string VendedorCodigo { get; set; } = string.Empty;
    public string CuentaPrincipal { get; set; } = string.Empty;
    public string CodigoImputacion { get; set; } = string.Empty;
    public string MotivoCompraCodigo { get; set; } = string.Empty;
    /// <summary>Solo clientes: IdMotivoVta (V_TA_MotivoVta). Vacío = 1, como el legacy.</summary>
    public string MotivoVentaCodigo { get; set; } = string.Empty;
    public bool? FacturaCompraSinOc { get; set; }
    public string CodigoOpcional { get; set; } = string.Empty;
    public string MonedaCodigo { get; set; } = string.Empty;
    public string ClasificacionCodigo { get; set; } = string.Empty;
    public string LugarEntrega { get; set; } = string.Empty;
    public string DatosPago { get; set; } = string.Empty;
    public string Manual { get; set; } = string.Empty;
    public string NotaCuenta { get; set; } = string.Empty;
    public string SituacionIb { get; set; } = string.Empty;
    public string ConvenioIb { get; set; } = string.Empty;
    public string ConceptoIb { get; set; } = string.Empty;
    public string NroConstanciaIb { get; set; } = string.Empty;
    public bool Bloqueado { get; set; }
    public bool ExentoIvaServicios { get; set; }
    public bool ExentoIvaArticulos { get; set; }
    public bool ExentoIvaOtros { get; set; }
    public bool ProveedorLocal { get; set; }
    public bool ProveedorCompartido { get; set; }
    public List<CuentaComercialCondicionDescuentoDto> DescuentosCondicion { get; set; } = [];
    /// <summary>Solo clientes. Null = no se toca la facturación automática al guardar.</summary>
    public CuentaComercialFacturacionAutomaticaDto? FacturacionAutomatica { get; set; }
}

/// <summary>
/// Facturación automática de servicios del cliente (solapa Cptes-Automáticos de Alfa Gestión).
/// Cabecera en MA_CUENTAS_AUTOCPTES y conceptos en MA_CUENTAS_AUTOCPTESDET, siempre con
/// SucursalCuenta = 0 (AlfaCore no maneja sucursales de cuenta).
/// </summary>
public sealed class CuentaComercialFacturacionAutomaticaDto
{
    /// <summary>Hay cabecera grabada en la base para esta cuenta.</summary>
    public bool Configurada { get; set; }
    public bool Activo { get; set; }
    public string TipoComprobante { get; set; } = "FC";
    public string Concepto { get; set; } = string.Empty;
    public string Periodicidad { get; set; } = "Mensual";
    public DateTime? FechaUltimoMovimiento { get; set; }
    public string UnidadNegocio { get; set; } = string.Empty;
    public List<CuentaComercialFacturacionConceptoDto> Conceptos { get; set; } = [];

    /// <summary>Lo mismo que lista el combo de Alfa Gestión, en el mismo orden.</summary>
    public static readonly IReadOnlyList<string> Periodicidades =
        ["Anual", "Semestral", "Trimestral", "Bimestral", "Mensual", "Quincenal", "Semanal", "Diaria"];

    public const string MarcaPeriodo = "<PERIODO>";

    /// <summary>Tiene algo cargado que justifique grabar la cabecera.</summary>
    public bool TieneDatos => Activo || !string.IsNullOrWhiteSpace(Concepto)
        || Conceptos.Any(c => !string.IsNullOrWhiteSpace(c.Detalle));

    /// <summary>Lo que se factura: conceptos sin cuotas o con cuota pendiente (criterio de Alfa Gestión).</summary>
    public decimal TotalAFacturar => Conceptos.Where(c => !string.IsNullOrWhiteSpace(c.Detalle) && c.SeFactura).Sum(c => c.Importe);
}

public sealed class CuentaComercialFacturacionConceptoDto
{
    /// <summary>ID de MA_CUENTAS_AUTOCPTESDET; null = renglón nuevo.</summary>
    public int? Id { get; set; }
    public string Detalle { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    /// <summary>NroUltimaCuota: última cuota facturada.</summary>
    public int Cuota { get; set; }
    /// <summary>Cantidad de cuotas; 0 = se factura siempre.</summary>
    public int Cuotas { get; set; }

    public bool SeFactura => Cuotas <= 0 || Cuota <= Cuotas;
}

/// <summary>Vistas fijas de la lista (iguales para todos los usuarios). Las de facturación
/// automática son solo de clientes, como en Alfa Gestión.</summary>
/// <summary>Un detalle de facturación automática presente en los clientes seleccionados (para quitarlo por lote).</summary>
public sealed class FacturacionAutomaticaConceptoUsoDto
{
    public string Detalle { get; set; } = string.Empty;
    public int Clientes { get; set; }
    public int Renglones { get; set; }
    /// <summary>Renglones con cuotas y todas ya facturadas.</summary>
    public int Cumplidos { get; set; }
}

/// <summary>Resultado de una acción por lote sobre la facturación automática.</summary>
public sealed class FacturacionAutomaticaLoteResultadoDto
{
    public int Renglones { get; set; }
    public int Clientes { get; set; }
    /// <summary>Códigos seleccionados que no se modificaron (sin facturación automática, sin abono, etc.).</summary>
    public IReadOnlyList<string> NoModificados { get; set; } = [];
}

public static class CuentaComercialVistaFijaKeys
{
    public const string General = "general";
    public const string FacturacionPorCliente = "facturacion-por-cliente";
    public const string FacturacionPorConcepto = "facturacion-por-concepto";
}

/// <summary>Fila de las vistas de facturación automática (por cliente o por concepto).</summary>
/// <summary>Sucursal de un cliente (MA_CUENTASSUC) para el selector de la ficha.</summary>
public sealed class CuentaComercialSucursalDto
{
    public int Sucursal { get; set; }
    public string RazonSocial { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public bool DadaDeBaja { get; set; }
    /// <summary>Tiene facturación automática activa propia.</summary>
    public bool FacturacionAutomatica { get; set; }
}

/// <summary>Datos de una sucursal en el formato de la ficha. Existe = false: alta nueva, precargada con el cliente.</summary>
public sealed class CuentaComercialSucursalDetalleDto
{
    public int Sucursal { get; set; }
    public bool Existe { get; set; }
    public bool DadaDeBaja { get; set; }
    public CuentaComercialDetailDto Detalle { get; set; } = new();
}

/// <summary>Opciones de TA_CONFIGURACION para la facturación automática en la lista y la ficha de clientes.</summary>
public sealed class FacturacionAutomaticaOpcionesDto
{
    /// <summary>UsaSucursalCliente = SI: la ficha permite elegir la sucursal del cliente (MA_CUENTASSUC), como V_MA_Clientes.</summary>
    public bool UsaSucursalCliente { get; set; }
    /// <summary>FACTAUTO-MESES-SIN-AUMENTO (6 por defecto).</summary>
    public int MesesSinAumento { get; set; } = 6;
}

public sealed class FacturacionAutomaticaVistaFilaDto
{
    public string Codigo { get; set; } = string.Empty;
    public string CtaCodigo { get; set; } = string.Empty;
    public int Sucursal { get; set; }
    public string RazonSocial { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
    public DateTime? FechaUltMov { get; set; }
    public string Periodicidad { get; set; } = string.Empty;
    public string TC { get; set; } = string.Empty;
    public string UnidadNegocio { get; set; } = string.Empty;
    public string VendedorCodigo { get; set; } = string.Empty;
    public string VendedorNombre { get; set; } = string.Empty;
    public string Concepto { get; set; } = string.Empty;
    // Por cliente
    public decimal Abono { get; set; }
    public decimal Otros { get; set; }
    public decimal Total { get; set; }
    public int Conceptos { get; set; }
    /// <summary>IVA que liquida la factura (0 en factura C, proformas y receptores exentos).</summary>
    public decimal Iva { get; set; }
    public decimal TotalConIva => Total + Iva;
    /// <summary>Razón social de la sucursal (MA_CUENTASSUC); vacío para la principal.</summary>
    public string SucursalNombre { get; set; } = string.Empty;
    /// <summary>La sucursal no existe, está dada de baja o bloqueada: la carga no la factura.</summary>
    public bool SucursalInvalida { get; set; }
    /// <summary>Mail y documento del receptor (de la sucursal si la hay).</summary>
    public string MailReceptor { get; set; } = string.Empty;
    public string DocumentoNumero { get; set; } = string.Empty;
    public string DocumentoTipo { get; set; } = string.Empty;
    /// <summary>Último cambio de importe de sus conceptos (MA_CUENTAS_AUTOCPTESDET.FechaCambio); null = sin registro.</summary>
    public DateTime? UltimoCambio { get; set; }
    /// <summary>Hoy está en condiciones de facturar (misma regla de periodicidad que la carga de comprobantes).</summary>
    public bool EnCondiciones { get; set; }
    public bool EsProforma => TC.Trim() is "FP" or "NCFP";

    /// <summary>Problemas de datos que impiden facturar o mandar la factura (vista por cliente).</summary>
    public IReadOnlyList<string> Problemas
    {
        get
        {
            var lista = new List<string>();
            if (Sucursal > 0 && SucursalInvalida) lista.Add($"sucursal {Sucursal} dada de baja, bloqueada o inexistente");
            if (UnidadNegocio.Trim().Length == 0) lista.Add("sin unidad de negocio");
            if (MailReceptor.Trim().Length == 0) lista.Add("sin mail");
            // Solo se controla el CUIT: consumidor final sin documento es válido para ARCA.
            if (DocumentoTipo.Replace(".", "").Contains("CUIT", StringComparison.OrdinalIgnoreCase)
                && !Services.CuentasComercialesValidator.IsValidCuit(DocumentoNumero))
                lista.Add("CUIT inválido");
            return lista;
        }
    }
    // Por concepto
    public string Detalle { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public decimal ImporteAnterior { get; set; }
    public DateTime? FechaCambio { get; set; }
    public int Cuota { get; set; }
    public int Cuotas { get; set; }

    public bool SeFactura => Cuotas <= 0 || Cuota <= Cuotas;
}

public sealed class CuentaComercialDetailDto : CuentaComercialSaveRequest
{
    public bool Activo { get; set; } = true;
    public string TipoVista { get; set; } = string.Empty;
    public DateTime? FechaHoraGrabacion { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }

    // MA_CUENTASADIC.CLAVE tal como está guardada (el sistema la almacena en texto plano). Se
    // expone solo para la ficha del cliente en AlfaCore; la escritura va por
    // ICuentasComercialesService.SetClavePortalClienteAsync, no por el guardado general.
    // Si está vacía, el login del Portal Cliente usa NUMERO_DOCUMENTO como clave.
    public string ClavePortal { get; set; } = string.Empty;
}

public sealed class CuentaComercialLookupOptionDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
}

public sealed class CuentaComercialLookupDataDto
{
    public string TituloCuenta { get; set; } = string.Empty;
    public bool UsaListasDePrecio { get; set; }
    public List<CuentaComercialLookupOptionDto> Paises { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> Provincias { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> CondicionesIva { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> TiposDocumento { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> CondicionesComerciales { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> Vendedores { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> ListasPrecio { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> Monedas { get; set; } = [];
    public List<CuentaComercialLookupOptionDto> Clasificaciones { get; set; } = [];
    /// <summary>Solo proveedores: motivos de compra (V_TA_MotivoCpra). Si el proveedor no tiene código de imputación, la cuenta de
    /// compras sale de V_TA_Input_Compras por motivo y condición de IVA, como en el legacy.</summary>
    public List<CuentaComercialLookupOptionDto> MotivosCompra { get; set; } = [];
    /// <summary>Solo clientes: motivos de venta (V_TA_MotivoVta).</summary>
    public List<CuentaComercialLookupOptionDto> MotivosVenta { get; set; } = [];
    /// <summary>Solo clientes: comprobantes admitidos por la facturación automática (FC, FP, RM, NP).</summary>
    public List<CuentaComercialLookupOptionDto> TiposComprobanteAutomatico { get; set; } = [];
    /// <summary>Solo clientes: unidades de negocio para la facturación automática.</summary>
    public List<CuentaComercialLookupOptionDto> UnidadesNegocio { get; set; } = [];
}

public sealed class CuentaComercialCondicionDescuentoDto
{
    public string CondicionCodigo { get; set; } = string.Empty;
    public string CondicionDescripcion { get; set; } = string.Empty;
    public decimal? Descuento1 { get; set; }
    public decimal? Descuento2 { get; set; }
    public decimal? Descuento3 { get; set; }
    public decimal? Descuento4 { get; set; }
    public decimal? Descuento5 { get; set; }
}

public sealed class CuentaComercialContactoDto
{
    public int Id { get; set; }
    public int IdContacto { get; set; }
    public string NombreApellido { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Celular { get; set; } = string.Empty;
    public bool Activo { get; set; } = true;
    public bool VinculadoPorTabla { get; set; }
    public bool VinculadoPorCuentaRel { get; set; }
}

public sealed class CuentaComercialContactoCandidateDto
{
    public int Id { get; set; }
    public int IdContacto { get; set; }
    public string NombreApellido { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Celular { get; set; } = string.Empty;
    public string CuentaRel { get; set; } = string.Empty;
}

public sealed class CuentaComercialContactoCreateRequest
{
    public string CuentaCodigo { get; set; } = string.Empty;
    public string NombreApellido { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Celular { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
}

public sealed class CuentaComercialContactoQuickUpdateRequest
{
    public int Id { get; set; }
    public string CuentaCodigo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Celular { get; set; } = string.Empty;
}

public sealed class CuentaComercialContactoLinkRequest
{
    public string CuentaCodigo { get; set; } = string.Empty;
    public int ContactoId { get; set; }
}

public sealed class CuentaComercialContactoUnlinkRequest
{
    public string CuentaCodigo { get; set; } = string.Empty;
    public int ContactoId { get; set; }
}

public sealed class CuentaComercialViewSettingsDto
{
    public string AgruparPor { get; set; } = CuentaComercialViewGroupKeys.None;
    public string Vista { get; set; } = CuentaComercialViewModeKeys.Listado;
    public List<CuentaComercialViewColumnDto> Columnas { get; set; } = [];
}

public static class CuentaComercialViewModeKeys
{
    public const string Listado = "listado";
    public const string Kanban = "kanban";
}

public sealed class CuentaComercialViewColumnDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool Visible { get; set; }
    public int Order { get; set; }
    public int? WidthPx { get; set; }
}

public static class CuentaComercialViewColumnKeys
{
    public const string Codigo = "codigo";
    public const string RazonSocial = "razon-social";
    public const string Contacto = "contacto";
    public const string Localidad = "localidad";
    public const string Provincia = "provincia";
    public const string Telefono = "telefono";
    public const string Mail = "mail";
    public const string Documento = "documento";
    public const string Iva = "iva";
    public const string Vendedor = "vendedor";
    public const string Lista = "lista";
    public const string Bloqueado = "bloqueado";
}

public static class CuentaComercialViewGroupKeys
{
    public const string None = "none";
    public const string Activo = "activo";
    public const string Provincia = "provincia";
    public const string Bloqueado = "bloqueado";
}

/// <summary>Aumento, reducción o redondeo masivo de importes de facturación automática (como
/// «Aumentar Valores de Facturación automática» del VB6, más redondeo a pasos).</summary>
public sealed class FacturacionAutomaticaAumentoPedido
{
    /// <summary>Clientes elegidos; null o vacío = todos los clientes con facturación automática activa.</summary>
    public IReadOnlyList<string>? Codigos { get; set; }
    /// <summary>true: Valor es un porcentaje (negativo para bajar). false: Valor es el nuevo importe sin IVA.</summary>
    public bool Porcentaje { get; set; } = true;
    public decimal Valor { get; set; }
    /// <summary>Paso de redondeo (0,25 · 0,50 · 1 · 10 · 100 · 1000); 0 = sin redondeo.</summary>
    public decimal Redondeo { get; set; }
    /// <summary>Redondear el total con IVA (como el VB6) y recalcular el neto; si no, el importe sin IVA.</summary>
    public bool RedondearConIva { get; set; } = true;
}

public sealed class FacturacionAutomaticaAumentoFilaDto
{
    public string Cuenta { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
    public decimal Alicuota { get; set; }
    public decimal Antes { get; set; }
    public decimal Despues { get; set; }
    public decimal TotalConIvaDespues => Math.Round(Despues * (1 + Alicuota / 100m), 2, MidpointRounding.AwayFromZero);
}

public sealed class FacturacionAutomaticaAumentoResultadoDto
{
    public bool Aplicado { get; set; }
    public int Clientes { get; set; }
    public int Renglones { get; set; }
    /// <summary>Renglones que quedarían en cero o negativos: no se tocan.</summary>
    public int Omitidos { get; set; }
    public decimal TotalAntes { get; set; }
    public decimal TotalDespues { get; set; }
    /// <summary>Primeros renglones, para mostrar cómo queda.</summary>
    public IReadOnlyList<FacturacionAutomaticaAumentoFilaDto> Muestra { get; set; } = [];
}

/// <summary>Acciones por lote del listado de clientes.</summary>
public static class CuentaComercialLoteAcciones
{
    public const string Vendedor = "vendedor";
    public const string Zona = "zona";
    public const string Lista = "lista";
    public const string Condicion = "condicion";
    public const string Clase = "clase";
    public const string Clasificacion = "clasificacion";
    public const string LimiteCredito = "limite";
    public const string Bloqueo = "bloqueo";
}

public sealed class CuentaComercialLoteRequest
{
    public List<string> Codigos { get; set; } = [];
    public string Accion { get; set; } = string.Empty;
    /// <summary>Vendedor, lista, condicion o clasificacion a asignar (vacio = quitar, salvo condicion), la zona (texto),
    /// la clase (0 a 8) o el bloqueo ("1" bloquear, "0" desbloquear).</summary>
    public string Valor { get; set; } = string.Empty;
    /// <summary>Limite de credito: monto a asignar, o porcentaje si EsPorcentaje.</summary>
    public decimal Numero { get; set; }
    public bool EsPorcentaje { get; set; }
}

public sealed class CuentaComercialLoteResultadoDto
{
    public int Actualizados { get; set; }
    public List<string> Observaciones { get; set; } = [];
}
