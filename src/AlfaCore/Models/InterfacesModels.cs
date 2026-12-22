using System.Text.Json;

namespace AlfaCore.Models;

public sealed class InterfacesFilters
{
    public DateTime? Desde { get; set; } = DateTime.Today.AddDays(-30);
    public DateTime? Hasta { get; set; } = DateTime.Today;
    public int? IdEstado { get; set; }
    public int? IdTipoDocumento { get; set; }
    public string RegistracionCompra { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public sealed class InterfacesEstadoOptionDto
{
    public int IdEstado { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public int Orden { get; set; }
    public bool Activo { get; set; }
    public bool PermiteEdicion { get; set; }
    public bool EsInicial { get; set; }
    public bool EsFinal { get; set; }
    public string Color { get; set; } = string.Empty;
}

public sealed class InterfacesTipoDocumentoOptionDto
{
    public int IdTipoDocumento { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public int Orden { get; set; }
    public bool Activo { get; set; }
}

public sealed class InterfacesUploadSettingsDto
{
    public string DestinoTipo { get; set; } = "FTP";
    public string DestinoNombre { get; set; } = "Recepción principal";
    public string RutaBase { get; set; } = string.Empty;
    public string FtpHost { get; set; } = string.Empty;
    public int FtpPuerto { get; set; } = 21;
    public string FtpUsuario { get; set; } = string.Empty;
    public string FtpClave { get; set; } = string.Empty;
    public bool FtpModoPasivo { get; set; } = true;
    public string EstadoInicialCodigo { get; set; } = "A_PROCESAR";
    public int TamanoMaximoMb { get; set; } = 25;
    public long TamanoMaximoBytes => Math.Max(1, TamanoMaximoMb) * 1024L * 1024L;
    public IReadOnlyList<string> ExtensionesPermitidas { get; set; } = [];

    public bool UsaFtp => string.Equals(DestinoTipo, "FTP", StringComparison.OrdinalIgnoreCase);
    public bool UsaCarpeta => string.Equals(DestinoTipo, "CARPETA", StringComparison.OrdinalIgnoreCase);

    public string GetDestinoResumen()
        => UsaFtp
            ? $"{BuildFtpBaseUrl()} · usuario {FtpUsuario}"
            : RutaBase;

    public string BuildFtpBaseUrl()
    {
        var host = (FtpHost ?? string.Empty).Trim();
        var path = NormalizeFtpPath(RutaBase);
        return string.IsNullOrWhiteSpace(host)
            ? string.Empty
            : $"ftp://{host}:{Math.Max(1, FtpPuerto)}{path}";
    }

    public static string NormalizeFtpPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "/";

        var normalized = value.Trim().Replace('\\', '/');
        if (!normalized.StartsWith('/'))
            normalized = "/" + normalized;
        return normalized.TrimEnd('/') + "/";
    }
}

public sealed class InterfacesCompraIaSettingsDto
{
    public bool Habilitado { get; set; }
    public string PythonExe { get; set; } = string.Empty;
    public string ScriptPath { get; set; } = string.Empty;
    public string WorkDir { get; set; } = string.Empty;
    public bool WorkerHabilitado { get; set; } = true;
    public int WorkerMaxParalelo { get; set; } = 1;
    public int WorkerIntervaloSegundos { get; set; } = 10;
    /// <summary>Máximo que se espera al lector de facturas por documento (TA_CONFIGURACION: InterfacesIaComprasTimeoutMinutos).</summary>
    public int LectorTimeoutMinutos { get; set; } = 10;
}

public sealed class InterfacesCompraIaProbeResultDto
{
    public string PythonVersion { get; set; } = string.Empty;
    public string ScriptPath { get; set; } = string.Empty;
    public string WorkDir { get; set; } = string.Empty;
}

public sealed class InterfacesInboxItemDto
{
    public int? CompraRegistradaId { get; set; }
    public long IdComprobanteRecibido { get; set; }
    public DateTime FechaHoraGrabacion { get; set; }
    public string UsuarioAlta { get; set; } = string.Empty;
    public string Observacion { get; set; } = string.Empty;
    public int CantidadAdjuntos { get; set; }
    public bool Eliminado { get; set; }
    public int IdEstado { get; set; }
    public string EstadoCodigo { get; set; } = string.Empty;
    public string EstadoDescripcion { get; set; } = string.Empty;
    public bool PermiteEdicion { get; set; }
    public int IdTipoDocumento { get; set; }
    public string TipoDocumentoCodigo { get; set; } = string.Empty;
    public string TipoDocumentoDescripcion { get; set; } = string.Empty;
    public string ProveedorNombre { get; set; } = string.Empty;
    public decimal? ImporteTotal { get; set; }

    // Detectados por la lectura IA (dbo.IA_Compras_CAB), no por el documento en sí.
    public string TipoComprobanteDetectado { get; set; } = string.Empty;
    public string PuntoVentaDetectado { get; set; } = string.Empty;
    public string NumeroDetectado { get; set; } = string.Empty;
    public string LetraDetectada { get; set; } = string.Empty;
    public string CuentaProveedorDetectada { get; set; } = string.Empty;

    /// <summary>
    /// Se completa cuando dbo.IA_Compras_CAB.Estado = 'APROBADO' — lo pone el módulo de compras
    /// (V_mv_Cpra.frm, AgregarActualizacionPendienteIA) al grabar el comprobante ahí, no AlfaCore.
    /// </summary>
    public DateTime? FechaAprobacionCompras { get; set; }
    public string UsuarioAprobacionCompras { get; set; } = string.Empty;
}

public sealed class InterfacesViewSettingsDto
{
    public string AgruparPor { get; set; } = InterfacesViewGroupKeys.None;
    public List<InterfacesViewColumnDto> Columnas { get; set; } = [];
}

public sealed class InterfacesViewColumnDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool Visible { get; set; }
    public int Order { get; set; }
}

public static class InterfacesViewColumnKeys
{
    public const string Numero = "numero";
    public const string Fecha = "fecha";
    public const string Tipo = "tipo";
    public const string TipoComprobanteIa = "tipocomprobanteia";
    public const string PuntoVentaIa = "puntoventaia";
    public const string NumeroIa = "numeroia";
    public const string LetraIa = "letraia";
    public const string CuentaProveedorIa = "cuentaproveedoria";
    public const string Proveedor = "proveedor";
    public const string Importe = "importe";
    public const string Estado = "estado";
    public const string AprobacionCompras = "aprobacioncompras";
    public const string Usuario = "usuario";
    public const string Observacion = "observacion";
    public const string Adjuntos = "adjuntos";
}

public static class InterfacesViewGroupKeys
{
    public const string None = "none";
    public const string Estado = "estado";
    public const string Tipo = "tipo";
}

public sealed class InterfacesAdjuntoDto
{
    public long IdAdjunto { get; set; }
    public long IdComprobanteRecibido { get; set; }
    public int Orden { get; set; }
    public string NombreOriginal { get; set; } = string.Empty;
    public string NombreGuardado { get; set; } = string.Empty;
    public string RutaRelativa { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public long TamanoBytes { get; set; }
    public bool EsPrincipal { get; set; }
    public bool Eliminado { get; set; }
    public DateTime FechaHoraGrabacion { get; set; }
}

public sealed class InterfacesHistorialDto
{
    public long IdHistorial { get; set; }
    public DateTime FechaHora { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string Pc { get; set; } = string.Empty;
    public string Accion { get; set; } = string.Empty;
    public int? IdEstadoAnterior { get; set; }
    public string EstadoAnteriorDescripcion { get; set; } = string.Empty;
    public int? IdEstadoNuevo { get; set; }
    public string EstadoNuevoDescripcion { get; set; } = string.Empty;
    public string Observacion { get; set; } = string.Empty;
    public string DataJson { get; set; } = string.Empty;
}

public sealed class InterfacesDetalleDto
{
    public int? CompraRegistradaId { get; set; }
    public long IdComprobanteRecibido { get; set; }
    public DateTime FechaHoraGrabacion { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }
    public DateTime FechaHoraEstado { get; set; }
    public DateTime? FechaHoraAnulacion { get; set; }
    public string UsuarioAlta { get; set; } = string.Empty;
    public string PcAlta { get; set; } = string.Empty;
    public string UsuarioModificacion { get; set; } = string.Empty;
    public string PcModificacion { get; set; } = string.Empty;
    public string UsuarioAnulacion { get; set; } = string.Empty;
    public string PcAnulacion { get; set; } = string.Empty;
    public int IdEstado { get; set; }
    public string EstadoCodigo { get; set; } = string.Empty;
    public string EstadoDescripcion { get; set; } = string.Empty;
    public bool PermiteEdicion { get; set; }
    public int IdTipoDocumento { get; set; }
    public string TipoDocumentoCodigo { get; set; } = string.Empty;
    public string TipoDocumentoDescripcion { get; set; } = string.Empty;
    public string Observacion { get; set; } = string.Empty;
    public string MotivoAnulacion { get; set; } = string.Empty;
    public int CantidadAdjuntos { get; set; }
    public string RutaBase { get; set; } = string.Empty;
    public string ReferenciaExterna { get; set; } = string.Empty;
    public bool Eliminado { get; set; }
    public Guid? LoteId { get; set; }
    public InterfacesCompraIaResultadoDto? LecturaCompra { get; set; }
    public IReadOnlyList<InterfacesAdjuntoDto> Adjuntos { get; set; } = [];
    public IReadOnlyList<InterfacesHistorialDto> Historial { get; set; } = [];
}

public sealed class InterfacesCompraIaResultadoDto
{
    public int Id { get; set; }
    public long? IdComprobanteRecibido { get; set; }
    public long? IdAdjuntoFuente { get; set; }
    public string Estado { get; set; } = string.Empty;
    public DateTime FechaHoraProceso { get; set; }
    public DateTime? FechaHoraInicio { get; set; }
    public DateTime? FechaHoraFin { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }
    public string UsuarioProceso { get; set; } = string.Empty;
    public string ObservacionesRevision { get; set; } = string.Empty;
    public bool SolicitarCancelacion { get; set; }
    public int Intentos { get; set; }
    public string ArchivoRutaOriginal { get; set; } = string.Empty;
    public string ArchivoNombreOriginal { get; set; } = string.Empty;
    public string ArchivoNombreRenombrado { get; set; } = string.Empty;
    public string ProveedorNombre { get; set; } = string.Empty;
    public string ProveedorCuit { get; set; } = string.Empty;
    public string ProveedorDomicilio { get; set; } = string.Empty;
    public string ProveedorCondIva { get; set; } = string.Empty;
    public string CuentaContable { get; set; } = string.Empty;
    public string MatchMetodo { get; set; } = string.Empty;
    public string TipoComprobante { get; set; } = string.Empty;
    public string Letra { get; set; } = string.Empty;
    public string PuntoVenta { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; }
    public DateTime? Vencimiento { get; set; }
    public string Cae { get; set; } = string.Empty;
    public DateTime? VtoCae { get; set; }
    public string Moneda { get; set; } = string.Empty;
    public decimal? NetoGravado { get; set; }
    public decimal? NetoNoGravado { get; set; }
    public decimal? Exento { get; set; }
    public decimal? Iva21 { get; set; }
    public decimal? Iva105 { get; set; }
    public decimal? Iva27 { get; set; }
    public decimal? PercepcionIva { get; set; }
    public decimal? PercepcionIibb { get; set; }
    public decimal? PercepcionGanancias { get; set; }
    public decimal? ImpuestosInternos { get; set; }
    public decimal? OtrosImpuestos { get; set; }
    public decimal? Total { get; set; }
    public string LectorObservaciones { get; set; } = string.Empty;
    public string LectorError { get; set; } = string.Empty;
    public string JsonResultado { get; set; } = string.Empty;
    public IReadOnlyList<InterfacesCompraIaDetalleItemDto> Items { get; set; } = [];
}

public sealed class InterfacesCompraIaQueueSnapshotDto
{
    public int Pendientes { get; set; }
    public int Procesando { get; set; }
    public int Procesados { get; set; }
    public int ConError { get; set; }
    public int Cancelados { get; set; }
    public InterfacesCompraIaWorkerStatusDto Worker { get; set; } = new();
    public IReadOnlyList<InterfacesCompraIaResultadoDto> Items { get; set; } = [];
}

public sealed class InterfacesCompraIaWorkerStatusDto
{
    public string Estado { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public DateTime? UltimaEjecucion { get; set; }
    public DateTime? UltimoInicio { get; set; }
    public DateTime? ProximoIntento { get; set; }
    public string UltimoMensaje { get; set; } = string.Empty;
    public string UltimoError { get; set; } = string.Empty;
    public int UltimosProcesados { get; set; }
}

public sealed class InterfacesCompraIaDetalleItemDto
{
    public int Id { get; set; }
    public int IdCab { get; set; }
    public int NroRenglon { get; set; }
    public string Cantidad { get; set; } = string.Empty;
    public string CodigoArticulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Ud { get; set; } = string.Empty;
    public decimal? ImporteLista { get; set; }
    public double? Dto1 { get; set; }
    public double? Dto2 { get; set; }
    public decimal? ImporteNeto { get; set; }
    public double? Iva { get; set; }
    public decimal? ImpuestosInternos { get; set; }
    public decimal? Total { get; set; }
    public string AuxNroLote { get; set; } = string.Empty;
    public string AuxNroSerie { get; set; } = string.Empty;
    public string BlPq { get; set; } = string.Empty;
    public string Moneda { get; set; } = string.Empty;
    public decimal? TotImpInt { get; set; }
}

public sealed class InterfacesCrearAdjuntoRequest
{
    public string NombreArchivo { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public long TamanoBytes { get; set; }
    public Stream Contenido { get; set; } = Stream.Null;
    public string ContentHash { get; set; } = string.Empty;
}

public sealed class InterfacesAdjuntoDuplicadoDto
{
    public long IdAdjunto { get; init; }
    public long IdComprobanteRecibido { get; init; }
    public string NombreOriginal { get; init; } = string.Empty;
    public string ContentHash { get; init; } = string.Empty;
}

public sealed class InterfacesCrearComprobanteRequest
{
    public int IdTipoDocumento { get; set; }
    public string Observacion { get; set; } = string.Empty;
    public string PromptIaAdicional { get; set; } = string.Empty;
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
    public IReadOnlyList<InterfacesCrearAdjuntoRequest> Adjuntos { get; set; } = [];

    /// <summary>
    /// Solo lo completa <see cref="AlfaCore.Services.InterfacesService.CreateLoteAsync"/>: marca todos los
    /// comprobantes creados desde el mismo lote para que, una vez leídos por IA, se puedan fusionar los que
    /// resulten ser el mismo comprobante (páginas sueltas que no se agruparon por nombre de archivo).
    /// </summary>
    public Guid? LoteId { get; set; }
}

/// <summary>
/// Alta por lote: agrupa archivos sueltos por patrón de nombre (sin costo de IA) y crea un
/// <see cref="InterfacesCrearComprobanteRequest"/> por grupo resultante, todos con el mismo LoteId.
/// Los archivos que en verdad pertenecen al mismo comprobante pero no matchearon por nombre quedan
/// como comprobantes separados hasta que la cola de lectura IA los procese: ahí, si dos comprobantes
/// del mismo lote resultan tener la misma identidad (proveedor+tipo+letra+PV+número), se fusionan solos.
/// </summary>
public sealed class InterfacesCrearLoteRequest
{
    public int IdTipoDocumento { get; set; }
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
    public IReadOnlyList<InterfacesCrearAdjuntoRequest> Archivos { get; set; } = [];
}

public sealed class InterfacesLoteGrupoResultadoDto
{
    public long IdComprobanteRecibido { get; set; }
    public string ArchivosOrigen { get; set; } = string.Empty;
}

public sealed class InterfacesLoteResultadoDto
{
    public Guid LoteId { get; set; }
    public IReadOnlyList<InterfacesLoteGrupoResultadoDto> Comprobantes { get; set; } = [];
}

public sealed class InterfacesCambioEstadoRequest
{
    public long IdComprobanteRecibido { get; set; }
    public int IdEstadoNuevo { get; set; }
    public string Observacion { get; set; } = string.Empty;
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
}

public sealed class InterfacesActualizarComprobanteRequest
{
    public long IdComprobanteRecibido { get; set; }
    public int IdTipoDocumento { get; set; }
    public string Observacion { get; set; } = string.Empty;
    public string PromptIaAdicional { get; set; } = string.Empty;
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
}

public sealed class InterfacesAgregarAdjuntosRequest
{
    public long IdComprobanteRecibido { get; set; }
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
    public IReadOnlyList<InterfacesCrearAdjuntoRequest> Adjuntos { get; set; } = [];
}

public sealed class InterfacesEliminarAdjuntoRequest
{
    public long IdAdjunto { get; set; }
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
    public string Observacion { get; set; } = string.Empty;
}

public sealed class InterfacesAdjuntoServeDto
{
    public string RutaCompleta { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public string NombreArchivo { get; set; } = string.Empty;
}

public sealed class InterfacesEliminarComprobantesRequest
{
    public IReadOnlyList<long> IdsComprobanteRecibido { get; set; } = [];
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
}

public sealed class InterfacesDetectarCompraRequest
{
    public long IdComprobanteRecibido { get; set; }
    public string PromptIaAdicional { get; set; } = string.Empty;
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
}

public sealed class InterfacesCompraIaAccionRequest
{
    public int Id { get; set; }
    public string UsuarioAccion { get; set; } = string.Empty;
    public string PcAccion { get; set; } = string.Empty;
}
