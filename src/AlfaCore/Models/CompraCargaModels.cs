namespace AlfaCore.Models;

public sealed class CompraCargaOpcion
{
    public string Codigo {get;set;}="";
    public string Descripcion {get;set;}="";
    public bool RequiereCentroCosto {get;set;}
}
public sealed class CompraCargaProveedor
{
    public string Codigo {get;set;}="";
    public string Nombre {get;set;}="";
    public string Documento {get;set;}="";
    public string CondicionIva {get;set;}="";
    public string Motivo {get;set;}="";
    public string Imputacion {get;set;}="";
    public bool ExentoServicios {get;set;}
    public bool ExentoOtros {get;set;}
    public bool ExentoArticulos {get;set;}
    public bool SinOc {get;set;}
    public string Moneda {get;set;}="";
    /// <summary>Descuento (%) pactado con el proveedor (VT_PROVEEDORES.Descuento): se ofrece como descuento general de la factura.</summary>
    public decimal Descuento {get;set;}
    public string CondicionPago {get;set;}="";
    /// <summary>Días de la condición de pago; 0 o menos = contado (se ofrece pagar al registrar).</summary>
    public int DiasPago {get;set;}
    public string Domicilio {get;set;}="";
    public string Localidad {get;set;}="";
    public string Telefono {get;set;}="";
    public string Mail {get;set;}="";
}
public sealed class CompraCargaRegla
{
    public string Motivo {get;set;}="";
    public string CondicionIva {get;set;}="";
    public string Compra {get;set;}="";
    public string Iva {get;set;}="";
    public string PercepcionIva {get;set;}="";
    public string PercepcionIibb {get;set;}="";
    public string PercepcionGanancias {get;set;}="";
    public string ImpuestoInterno {get;set;}="";
}
public sealed record CompraCargaContexto(IReadOnlyList<CompraCargaOpcion> Unidades,IReadOnlyList<CompraCargaOpcion> Motivos,
    IReadOnlyList<CompraCargaOpcion> Cuentas,IReadOnlyList<decimal> Tasas,IReadOnlyList<CompraCargaRegla> Reglas,
    string Unidad,string Motivo,DateTime? Desde,DateTime? Hasta,DateTime? Cierre)
{
    public IReadOnlyList<CompraCargaTipo> Tipos {get;init;}=[];
    public IReadOnlyList<decimal> TasasFiscales {get;init;}=[];
    public IReadOnlyList<CompraCargaOpcion> CentrosCosto {get;init;}=[];
    public IReadOnlyList<CompraCargaOpcion> Depositos {get;init;}=[];
    /// <summary>Cuenta contable del descuento general (TA_CONFIGURACION COMPRAS-CUENTA-DESCUENTO). Vacía: se acredita la cuenta de compra del motivo.</summary>
    public string CuentaDescuento {get;init;}="";
    /// <summary>Máximo de renglones (artículos y conceptos) de un comprobante (TA_CONFIGURACION COMPRAS-MAX-RENGLONES).</summary>
    public int MaximoRenglones {get;init;}=CompraCargaContexto.MaximoRenglonesPorDefecto;
    public const int MaximoRenglonesPorDefecto=500;
}
public sealed class CompraCargaTipo
{
    public string Codigo {get;set;}="";
    public string Descripcion {get;set;}="";
    public string Unidad {get;set;}="";
    public int Talonario {get;set;}
    public string Letras {get;set;}="";
    public bool Externo {get;set;}
    public string Stock {get;set;}="";
    public string DebeHaber {get;set;}="";
    public string Clave=>$"{Codigo}|{Talonario}|{Unidad}";
    public bool EsComercial=>Codigo is "OC" or "RMC";
    public bool VistaPreviaDisponible=>Codigo is "FCC" or "NCC" or "NDC" or "OC" or "RMC";
    public string Alcance=>Codigo switch
    {
        "FCC"=>"Factura de compra A/C en pesos: artículos y otros conceptos. Revisá el total y el asiento antes de registrar.",
        "OC"=>"Orden de compra de artículos: se graba aprobada y numerada por el sistema. No genera asiento, libro de IVA ni stock; queda pendiente para recibirla o facturarla.",
        "RMC"=>"Remito de compra de artículos: ingresa stock con el número del proveedor. No genera asiento ni libro de IVA; al facturarlo no se repite el stock. Sin orden de compra solo para proveedores habilitados.",
        "NCC"=>"Nota de crédito de artículos y otros conceptos. Ingresá importes positivos: se invierte el asiento y el signo del libro. No aplica automáticamente contra facturas.",
        "NCCP"=>"Nota de crédito proforma: no habilitada en este circuito fiscal.",
        "NDC"=>"Nota de débito de artículos y otros conceptos: deuda e IVA según la configuración del comprobante.",
        "FPC"=>"Proforma de compra: requiere su tratamiento específico de cuenta corriente, stock e IVA. Pendiente de implementar.",
        "PG" or "PGFP" or "OPG"=>"Pago u orden de pago: corresponde al circuito de pagos a proveedores. No se procesa como factura en esta pantalla.",
        _=>"Comprobante configurado en Compras. Su circuito específico todavía no está implementado en esta pantalla."
    };
}
public sealed class CompraCargaLinea
{
    public string Descripcion {get;set;}="";
    public string Cuenta {get;set;}="";
    public string Tratamiento {get;set;}="Gravado";
    public decimal Neto {get;set;}
    public decimal Tasa {get;set;}
    public decimal? IvaInformado {get;set;}
    public string Articulo {get;set;}="";
    public string UnidadArticulo {get;set;}="";
    public string ArticuloHuella {get;set;}="";
    public decimal? CostoUnitario {get;set;}
    public decimal Cantidad {get;set;}
    /// <summary>Código que el proveedor le da al artículo en su factura: al registrar se aprende como alias (lista de compra del proveedor).</summary>
    public string CodigoProveedor {get;set;}="";
    public decimal UnidadesPorBulto {get;set;}=1;
    /// <summary>Cómo se resolvió el renglón leído (método, puntaje, bulto); solo informativo para la pantalla.</summary>
    public string Nota {get;set;}="";
}
public sealed class CompraCargaBorrador
{
    public string Tipo {get;set;}="FCC";
    public int Talonario {get;set;}
    public long? DocumentoRecibido {get;set;}
    public int? LecturaCompraId {get;set;}
    public string LecturaCompraHuella {get;set;}="";
    public bool ServiciosGastosConfirmados {get;set;}=true;
    public string Proveedor {get;set;}="";
    public string Unidad {get;set;}="";
    public string Motivo {get;set;}="";
    public string Letra {get;set;}="A";
    public string Sucursal {get;set;}="";
    public string Numero {get;set;}="";
    public DateTime Fecha {get;set;}=DateTime.Today;
    public DateTime FechaContable {get;set;}=DateTime.Today;
    public DateTime Vencimiento {get;set;}=DateTime.Today;
    public decimal PercepcionIva {get;set;}
    public decimal PercepcionIibb {get;set;}
    public decimal PercepcionGanancias {get;set;}
    public decimal ImpuestoInterno {get;set;}
    /// <summary>Descuento o bonificación general sobre el neto (sin IVA). Se prorratea por alícuota y reduce también el IVA.</summary>
    public decimal Descuento {get;set;}
    public decimal? TotalDocumento {get;set;}
    /// <summary>Observaciones libres del comprobante (C_MV_CPTE.OBSERVACIONES).</summary>
    public string Observaciones {get;set;}="";
    public string AutorizacionFiscal {get;set;}="";
    public DateTime? VencimientoAutorizacion {get;set;}
    public List<CompraCentroCosto> CentrosCosto {get;set;}=[];
    /// <summary>Compra importada de ARCA (usuario IMPORTACION) que esta carga completa: al registrar se la reemplaza si los totales coinciden con ARCA.</summary>
    public int? ReemplazaImportadaId {get;set;}
    public int? CompraOrigenId {get;set;}
    public string CompraOrigenHuella {get;set;}="";
    /// <summary>Equivale a responder Sí a "dar por finalizada la Orden de Compra" cuando quedan artículos pendientes.</summary>
    public bool CerrarSaldoOrigen {get;set;}
    public string CompraOrigenTipo {get;set;}=""; // OC o RMC; solo informativo para la pantalla, el servicio lo relee
    public string Deposito {get;set;}="";
    public int? NotaFacturaId {get;set;}
    public decimal NotaAplicar {get;set;}
    public List<CompraCargaLinea> Lineas {get;set;}=[];
}
public sealed record CompraCargaAsiento(string Cuenta,string Descripcion,decimal Debe,decimal Haber,bool CabeceraIva=false);
public sealed record CompraCargaBaseIva(string Tratamiento,decimal Tasa,decimal Neto,decimal Iva);
public sealed record CompraCargaVista(string IdComprobante,decimal Neto,decimal Iva,decimal Total,decimal? DiferenciaDocumento,
    IReadOnlyList<CompraCargaBaseIva> Bases,IReadOnlyList<CompraCargaAsiento> Asiento,IReadOnlyList<string> Errores,IReadOnlyList<string> Avisos)
{
    public string Huella {get;init;}="";
    public decimal DiferenciaAsiento=>Asiento.Sum(x=>x.Debe-x.Haber);
}
public sealed record CompraCargaOrigen(InterfacesDetalleDto Documento,CompraCargaBorrador Borrador,IReadOnlyList<string> Avisos,IReadOnlyList<CompraRenglonResuelto>? Renglones=null,CompraExistente? Existente=null);
public sealed record CompraCargaRegistroSolicitud(Guid Operacion,Guid Sesion,CompraCargaBorrador Borrador,string Huella);
public sealed record CompraCargaRegistrada(int CompraId,string Comprobante,string Periodo,int Mes,int Asiento,string TipoRegistro,decimal Total);
public sealed record CompraDocumentoConsulta(ComprobanteViewerDto Comprobante,IReadOnlyList<ComprobanteAsientoDto> Asientos);
public sealed record CompraCentroCosto(string Cuenta,string Centro,decimal Porcentaje);
public sealed record CompraBorradorGuardado(Guid Id,int Version,string Nombre,string Json,DateTime Modificado);
public class CompraConsultaFila
{
    public int Id {get;set;}
    public string Tipo {get;set;}="";
    public string Comprobante {get;set;}="";
    public string Cuenta {get;set;}="";
    public string Nombre {get;set;}="";
    public string Unidad {get;set;}="";
    public DateTime Fecha {get;set;}
    public decimal Total {get;set;}
    public bool Anulada {get;set;}
    public bool Web {get;set;}
    public string Documento {get;set;}="";
    public decimal NetoGravado {get;set;}
    public decimal Iva {get;set;}
    public DateTime? Vencimiento {get;set;}
    public string Deposito {get;set;}="";
    public string Usuario {get;set;}="";
    public DateTime? FechaCarga {get;set;}
    public string Comentarios {get;set;}="";
}

/// <summary>Filtros de «Ver comprobantes» de compras. Las fechas vacías no filtran.</summary>
public sealed record CompraConsultaFiltro
{
    public DateTime? Desde {get;set;}
    public DateTime? Hasta {get;set;}
    public DateTime? CargaDesde {get;set;}
    public DateTime? CargaHasta {get;set;}
    public string Texto {get;set;}="";
    public string Proveedor {get;set;}="";
    public string Usuario {get;set;}="";
    public string Tipo {get;set;}="";
    public string Estado {get;set;}="ACTIVAS";
    public string Unidad {get;set;}="";
    public string Orden {get;set;}="fecha";
    public bool Descendente {get;set;}=true;
}

public sealed class CompraArticulo
{
    public string Codigo{get;set;}="";public string Descripcion{get;set;}="";public string Unidad{get;set;}="";
    public decimal Costo{get;set;}public decimal Tasa{get;set;}public bool Exento{get;set;}public bool NoStock{get;set;}public bool Especial{get;set;}
    public string Cuenta{get;set;}="";public decimal Stock{get;set;}public string Huella{get;set;}="";
    /// <summary>Código que el proveedor de la carga le da al artículo (lista de compra o ficha); "" si no se conoce o no se pidió proveedor.</summary>
    public string CodigoProveedor{get;set;}="";
    /// <summary>Código tal como está guardado en el maestro (con su alineación); solo para cruzar con el stock.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string IdCrudo{get;set;}="";
}

/// <summary>Documento de Recepción documental con lectura de IA todavía sin confirmar como compra (selector «Desde Recepción»).</summary>
public sealed class CompraPendienteRecepcion
{
    public long Id {get;set;}
    public DateTime Fecha {get;set;}
    public string Usuario {get;set;}="";
    public string Proveedor {get;set;}="";
    public string Tipo {get;set;}="";
    public string Comprobante {get;set;}="";
    public string Archivo {get;set;}="";
    public string Estado {get;set;}="";
    public decimal? Total {get;set;}
    public bool TieneLectura {get;set;}
}

/// <summary>Resultado de subir y leer con IA un archivo desde la carga de compras.</summary>
public sealed record CompraLecturaArchivo(long Documento,string Archivos,bool Leido,string Mensaje);

/// <summary>Posible artículo para un renglón leído, con su puntaje (0-200: código 100 + proveedor 20 + descripción 80 + costo 20).</summary>
public sealed record CompraCandidato(CompraArticulo Articulo,decimal Puntaje,string Metodo);

/// <summary>Renglón de la factura leído por la IA y cómo se lo emparejó con el maestro de artículos.</summary>
public sealed class CompraRenglonResuelto
{
    public int Numero {get;set;}
    public string CodigoProveedor {get;set;}="";
    public string Descripcion {get;set;}="";
    public decimal CantidadLeida {get;set;}
    public decimal? Total {get;set;}
    public decimal? IvaLeido {get;set;}
    /// <summary>Costo unitario leído por unidad de factura (antes de dividir por el bulto).</summary>
    public decimal CostoLeido {get;set;}
    public CompraArticulo? Articulo {get;set;}
    public decimal Puntaje {get;set;}
    public string Metodo {get;set;}="";
    public decimal UnidadesPorBulto {get;set;}=1;
    public string OrigenBulto {get;set;}="";
    public decimal Cantidad {get;set;}
    public decimal Costo {get;set;}
    public List<CompraCandidato> Candidatos {get;set;}=[];
    /// <summary>Motivo por el que el renglón quedó sin artículo (para mostrar al operador).</summary>
    public string Motivo {get;set;}="";
    /// <summary>Advertencia sobre un renglón ya resuelto (por ejemplo, importes que no cierran).</summary>
    public string Aviso {get;set;}="";
    public bool Resuelto=>Articulo is not null;
}

/// <summary>Datos con los que se propone dar de alta un artículo nuevo desde un renglón sin coincidencia.</summary>
public sealed class CompraAltaPropuesta
{
    public string Codigo {get;set;}="";
    public string Descripcion {get;set;}="";
    public string CodigoProveedor {get;set;}="";
    public string CodigoBarra {get;set;}="";
    public string Rubro {get;set;}="";
    public string Tipo {get;set;}="";
    public string Unidad {get;set;}="";
    public decimal Tasa {get;set;}
    public bool Exento {get;set;}
    public decimal Costo {get;set;}
    /// <summary>De dónde salieron rubro, tipo y unidad: artículos anteriores del proveedor, un artículo parecido o la configuración.</summary>
    public string Origen {get;set;}="";
}

/// <summary>Compra ya cargada con el mismo proveedor, tipo y número (para avisar antes de duplicar o de completar una importación de ARCA).</summary>
public sealed class CompraExistente
{
    public int Id {get;set;}
    public string Tipo {get;set;}="";
    public string Comprobante {get;set;}="";
    public DateTime Fecha {get;set;}
    public string Usuario {get;set;}="";
    public decimal Total {get;set;}
    public decimal Iva {get;set;}
    public decimal NetoGravado {get;set;}
    public bool Anulada {get;set;}
    /// <summary>Diferencia máxima aceptada contra ARCA al completar la importación (COMPRAS-ARCA-TOLERANCIA).</summary>
    public decimal Tolerancia {get;set;}
    /// <summary>Creada por la importación de ARCA (usuario IMPORTACION) y sin cargar todavía con el comprobante físico.</summary>
    public bool ImportadaArca=>string.Equals(Usuario.Trim(),"IMPORTACION",StringComparison.OrdinalIgnoreCase);
}

/// <summary>Comprobante importado de ARCA que todavía espera su comprobante físico para completarse.</summary>
public sealed class CompraImportadaPendiente
{
    public int Id {get;set;}
    public string Tipo {get;set;}="";
    public string Comprobante {get;set;}="";
    public string Cuenta {get;set;}="";
    public string Proveedor {get;set;}="";
    public DateTime Fecha {get;set;}
    public decimal Total {get;set;}
    /// <summary>Marcada para no completarla: no aparece entre las pendientes, pero se puede volver a pendientes.</summary>
    public bool Omitida {get;set;}
}

/// <summary>Configuración de la carga por proveedor (solapa "Configuración" del legacy FrmPersonalizarCompra; mismas claves de TA_CONFIGURACION).</summary>
public sealed class CompraProveedorConfiguracion
{
    public string Proveedor{get;set;}="";
    /// <summary>% de seguro que se suma al costo de los artículos que se dan de alta (va a PRECIO3).</summary>
    public decimal Seguro{get;set;}
    /// <summary>% de utilidad para el precio de venta de las altas (solo retail).</summary>
    public decimal Utilidad{get;set;}
    /// <summary>Múltiplo al que se redondea hacia arriba el precio de venta de las altas (0 = sin redondeo).</summary>
    public decimal Redondeo{get;set;}
    /// <summary>Las altas se agregan a todas las listas de venta.</summary>
    public bool TodasLasListas{get;set;}
    /// <summary>Hasta 3 proveedores que usan los mismos códigos de artículo que este.</summary>
    public List<string> Asociados{get;set;}=[];
    /// <summary>Global: proveedor interno cuyas facturas vienen con los códigos propios de artículo.</summary>
    public string ProveedorInterdeposito{get;set;}="";
    /// <summary>Global: puntaje mínimo para aceptar un artículo encontrado automáticamente.</summary>
    public int ScoreMinimo{get;set;}=60;
    public bool Retail{get;set;}
}

/// <summary>Precio de venta de una lista recalculado con el margen actual (RespetarMKUP).</summary>
public sealed record CompraCostoListaCambio(string Lista,string Nombre,decimal PrecioAnterior,decimal PrecioNuevo,decimal Margen);

/// <summary>Cambio de costo de un artículo al registrar la compra (ActualizarCostoPorOC del legacy).</summary>
public sealed class CompraCostoCambio
{
    public string Articulo{get;set;}="";
    public string Descripcion{get;set;}="";
    public string Unidad{get;set;}="";
    public decimal CostoAnterior{get;set;}
    public decimal CostoNuevo{get;set;}
    /// <summary>Costo cargado en la factura, por unidad del artículo, con el descuento general.</summary>
    public decimal CostoFactura{get;set;}
    /// <summary>Retail: precio de lista del proveedor (clase ClasePrecioListaProv) y seguro (PRECIO3).</summary>
    public decimal PrecioProveedor{get;set;}
    public decimal Seguro{get;set;}
    public bool Actualiza{get;set;}
    /// <summary>Por qué no se actualiza (sin cambios, menor valor, costo cero).</summary>
    public string Motivo{get;set;}="";
    public List<CompraCostoListaCambio> Listas{get;set;}=[];
}

/// <summary>Qué hará el registro con los costos: se muestra antes de confirmar y se aplica en la misma transacción.</summary>
public sealed class CompraCostosPlan
{
    /// <summary>El proveedor y la configuración habilitan la actualización.</summary>
    public bool Aplica{get;set;}
    /// <summary>Si no aplica, por qué (para mostrarlo en la confirmación).</summary>
    public string Motivo{get;set;}="";
    public bool Retail{get;set;}
    public bool RespetaMargen{get;set;}
    public bool AlBorrador{get;set;}
    public bool UsaListaProveedor{get;set;}
    public string ListaProveedor{get;set;}="";
    public int ClaseProveedor{get;set;}
    public int ClaseVenta{get;set;}
    public List<CompraCostoCambio> Cambios{get;set;}=[];
    public IEnumerable<CompraCostoCambio> Actualizados=>Cambios.Where(c=>c.Actualiza);
}
