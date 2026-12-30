using System.Text.Json;

namespace AlfaCore.Models;

public static class ConversacionCanales
{
    public const string WhatsApp = "WHATSAPP";
    public const string Instagram = "INSTAGRAM";
    public const string Facebook = "FACEBOOK";
    public const string MercadoLibre = "MERCADOLIBRE";
    public const string WebChat = "WEBCHAT";
    public const string Interno = "INTERNO";
}

public sealed class ConversacionesInboxFilters
{
    public const string EstadoSinFinalizar = "__SIN_FINALIZAR__";
    public string Modo { get; set; } = "pendientes";
    public string Search { get; set; } = string.Empty;
    public string ClienteCodigo { get; set; } = string.Empty;
    public string? IdTecnicoActual { get; set; }
    public string? CodigoEstado { get; set; }
    /// <summary>Canal exacto (WHATSAPP/INSTAGRAM/FACEBOOK/MERCADOLIBRE/WEBCHAT/INTERNO), o "SOCIAL" como valor
    /// especial que trae WhatsApp+Instagram+Facebook+WebChat combinados (ver GetInboxAsync).</summary>
    public string? Canal { get; set; }
    public int? IdNumeroWhatsApp { get; set; }
    public string? UsuarioActual { get; set; }
    public string? SistemaActual { get; set; }
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    public string? Auditoria { get; set; }
    public string? TipoMensaje { get; set; }
    /// <summary>Solo conversaciones con esta etiqueta (CONV_CONVERSACION_ETIQUETAS).</summary>
    public int? IdEtiqueta { get; set; }
    public int Limit { get; set; } = 50;
    public int Offset { get; set; }
    /// <summary>"recientes" (default, actividad más reciente primero) o "cola_espera" (ver <see cref="ConversacionesInboxOrden"/>).</summary>
    public string Orden { get; set; } = ConversacionesInboxOrden.Recientes;
    /// <summary>Código de TA_CLASIFICACIONES que cuenta como prioridad 1/2/3 — solo se usan cuando Orden = "cola_espera".</summary>
    public string? Clasifica1 { get; set; }
    public string? Clasifica2 { get; set; }
    public string? Clasifica3 { get; set; }
    /// <summary>
    /// Base esperada por la ruta que inició la carga. El servicio la valida contra la sesión activa
    /// antes de consultar SQL para impedir que una sesión anterior atienda la petición.
    /// </summary>
    public int? ExpectedBaseId { get; set; }
}

public static class ConversacionesInboxOrden
{
    public const string Recientes = "recientes";
    public const string ColaEspera = "cola_espera";
}

public sealed class ConversacionesEstadisticasFilters
{
    public DateTime Desde { get; set; } = DateTime.Today;
    public DateTime Hasta { get; set; } = DateTime.Today;
    public string? IdTecnico { get; set; }
    public int? ExpectedBaseId { get; set; }
}

public sealed class ConversacionesEstadisticasDto
{
    public DateTime Desde { get; set; }
    public DateTime Hasta { get; set; }
    public int ConversacionesTotales { get; set; }
    public int ConversacionesAbiertas { get; set; }
    public int ConversacionesPendientes { get; set; }
    public int ConversacionesEnGestion { get; set; }
    public int ConversacionesCerradas { get; set; }
    public int ConversacionesArchivadas { get; set; }
    public int ConversacionesSinAsignar { get; set; }
    public int ConversacionesAsignadas { get; set; }
    public int ConversacionesNuevas { get; set; }
    public int ConversacionesActivasEnRango { get; set; }
    public int ClientesUnicos { get; set; }
    public int ConversacionesReabiertas { get; set; }
    public int MensajesEntrantes { get; set; }
    public int MensajesSalientes { get; set; }
    public int MensajesInternos { get; set; }
    public int MensajesConAdjuntos { get; set; }
    public int ConversacionesConRespuesta { get; set; }
    public int ConversacionesSinRespuesta { get; set; }
    public int ConversacionesCerradasEnRango { get; set; }
    public int TicketsCreados { get; set; }
    public int Asignaciones { get; set; }
    public int CambiosEstado { get; set; }
    public TimeSpan? PromedioPrimeraRespuesta { get; set; }
    public TimeSpan? PromedioCierre { get; set; }
    public List<ConversacionesEstadisticaEstadoDto> PorEstado { get; set; } = [];
    public List<ConversacionesEstadisticaTecnicoDto> PorTecnico { get; set; } = [];
    public List<ConversacionesEstadisticaDiaDto> PorDia { get; set; } = [];
    public List<ConversacionesEstadisticaActividadDto> Actividad { get; set; } = [];
    public List<ConversacionesEstadisticaTipoMensajeDto> PorTipoMensaje { get; set; } = [];
    public List<ConversacionesEstadisticaClienteDto> PorCliente { get; set; } = [];
    public List<ConversacionesEstadisticaConversacionDto> TopConversaciones { get; set; } = [];
    public List<ConversacionesEstadisticaTemaDto> TemasFrecuentes { get; set; } = [];
    public List<ConversacionesEstadisticaTemaDto> FrasesFrecuentes { get; set; } = [];

    // Clientes atendidos (2026-11-27): "¿cuántos clientes atendimos hoy?" sin mezclar mensajes y conversaciones.
    // Un cliente = cuenta vinculada, o el contacto, o el teléfono. Todos los canales salvo el chat interno.
    /// <summary>Clientes que escribieron en el rango.</summary>
    public int ClientesHablaron { get; set; }
    /// <summary>Respondidos por alguien del equipo (aunque también haya respondido el asistente).</summary>
    public int ClientesRespondidosEquipo { get; set; }
    /// <summary>Respondidos solo por el asistente de IA.</summary>
    public int ClientesRespondidosSoloBot { get; set; }
    /// <summary>Su último mensaje del rango no tuvo respuesta (ni del equipo ni del asistente).</summary>
    public int ClientesSinResponder { get; set; }
    public int ClientesRespondidos => ClientesRespondidosEquipo + ClientesRespondidosSoloBot;
    /// <summary>Mensajes que mandó el asistente de IA en el rango.</summary>
    public int RespuestasBot { get; set; }
    /// <summary>Mensajes que mandó el equipo en el rango.</summary>
    public int RespuestasEquipo { get; set; }
    public List<ConversacionesEstadisticaClienteAtendidoDto> ClientesAtendidos { get; set; } = [];
}

/// <summary>Cómo quedó atendido un cliente en el rango.</summary>
public static class ClienteAtencionEstado
{
    public const string Equipo = "EQUIPO";
    public const string SoloBot = "BOT";
    public const string SinResponder = "SIN_RESPONDER";
}

public sealed class ConversacionesEstadisticaClienteAtendidoDto
{
    public string Nombre { get; set; } = string.Empty;
    public string ClienteCodigo { get; set; } = string.Empty;
    public long IdConversacion { get; set; }
    public string Canal { get; set; } = string.Empty;
    /// <summary><see cref="ClienteAtencionEstado"/>.</summary>
    public string Estado { get; set; } = string.Empty;
    public int MensajesCliente { get; set; }
    public int RespuestasEquipo { get; set; }
    public int RespuestasBot { get; set; }
    public DateTime UltimoMensajeCliente { get; set; }
    public string TecnicoNombre { get; set; } = string.Empty;
}

public sealed class ConversacionesEstadisticaEstadoDto
{
    public string CodigoEstado { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public int Cantidad { get; set; }
    public bool EsCerrado { get; set; }
}

public sealed class ConversacionesEstadisticaTecnicoDto
{
    public string IdTecnico { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public int ConversacionesAsignadas { get; set; }
    public int MensajesEnviados { get; set; }
    public int Cierres { get; set; }
    public int TicketsCreados { get; set; }
}

public sealed class ConversacionesEstadisticaDiaDto
{
    public DateTime Fecha { get; set; }
    public int Entrantes { get; set; }
    public int Salientes { get; set; }
    public int Cerradas { get; set; }
    public int Tickets { get; set; }
}

public sealed class ConversacionesEstadisticaActividadDto
{
    public string Tipo { get; set; } = string.Empty;
    public int Cantidad { get; set; }
}

public sealed class ConversacionesEstadisticaTipoMensajeDto
{
    public string Tipo { get; set; } = string.Empty;
    public int Cantidad { get; set; }
}

public sealed class ConversacionesEstadisticaTemaDto
{
    public string Texto { get; set; } = string.Empty;
    public int Cantidad { get; set; }
}

public sealed class ConversacionesEstadisticaClienteDto
{
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public int Conversaciones { get; set; }
    public int Contactos { get; set; }
    public int Entrantes { get; set; }
    public int Salientes { get; set; }
    public int Internos { get; set; }
    public int TotalMensajes { get; set; }
    public int PendientesRespuesta { get; set; }
    public int Cerradas { get; set; }
    public int Tickets { get; set; }
    public int Reabiertas { get; set; }
    public TimeSpan? PromedioPrimeraRespuesta { get; set; }
    public DateTime UltimoMovimiento { get; set; }
}

public sealed class ConversacionesEstadisticaConversacionDto
{
    public long IdConversacion { get; set; }
    public int? IdContacto { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Tecnico { get; set; } = string.Empty;
    public int Entrantes { get; set; }
    public int Salientes { get; set; }
    public int Total { get; set; }
    public DateTime UltimoMovimiento { get; set; }
}

public sealed class ConversacionInboxItemDto
{
    public long IdConversacion { get; set; }
    public string Canal { get; set; } = string.Empty;
    public string TelefonoWhatsApp { get; set; } = string.Empty;
    public string NombreVisible { get; set; } = string.Empty;
    public string UsuarioExterno { get; set; } = string.Empty;
    public string FotoPerfilUrl { get; set; } = string.Empty;
    public bool PerfilExternoVerificado { get; set; }
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public string ClasificacionDescripcion { get; set; } = string.Empty;
    /// <summary>Código de TA_CLASIFICACIONES del cliente (1..N) — se muestra como prioridad P{código}.</summary>
    public string ClasificacionCodigo { get; set; } = string.Empty;
    /// <summary>Color de la clasificación en "#RRGGBB", vacío si no hay clasificación.</summary>
    public string ClasificacionColorHex { get; set; } = string.Empty;
    public int? IdContacto { get; set; }
    public string ContactoNombre { get; set; } = string.Empty;
    public string CodigoEstado { get; set; } = string.Empty;
    public string EstadoDescripcion { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string TecnicoNombre { get; set; } = string.Empty;
    public string ResumenUltimoMensaje { get; set; } = string.Empty;
    public string DireccionUltimoMensaje { get; set; } = string.Empty;
    public string EstadoUltimoMensaje { get; set; } = string.Empty;
    public string TipoUltimoMensaje { get; set; } = string.Empty;
    public DateTime FechaHoraUltimoMensaje { get; set; }
    public DateTime? FechaHoraUltimoMensajeCliente { get; set; }
    public long? IdUltimoMensajeCliente { get; set; }
    public int CantidadMensajesCliente { get; set; }
    public int MensajesNoLeidosUsuario { get; set; }
    public bool VentanaWhatsAppActiva { get; set; }
    public DateTime? FechaHoraVencimientoVentanaWhatsApp { get; set; }
    public bool EsWhatsAppQr { get; set; }
    public bool Archivada { get; set; }
    public bool Bloqueada { get; set; }
    public bool FijadaPorUsuario { get; set; }
    public DateTime? FechaHoraFijada { get; set; }
    public string MercadoLibreQuestionStatus { get; set; } = string.Empty;
    public string MercadoLibreItemStatus { get; set; } = string.Empty;
    /// <summary>Hilo interno de avisos del sistema (Monitor de Clientes, backups): se ve en Todos, resaltado.</summary>
    public bool EsAvisoSistema { get; set; }
    /// <summary>El WhatsApp de este chat se dio de baja: se ve solo al buscar y no se puede responder.</summary>
    public bool EsHistorial { get; set; }
}

public sealed class ConversacionDetalleDto
{
    public long IdConversacion { get; set; }
    public string Canal { get; set; } = string.Empty;
    public string TelefonoWhatsApp { get; set; } = string.Empty;
    public string NombreVisible { get; set; } = string.Empty;
    public string IdentificadorExternoContacto { get; set; } = string.Empty;
    public string UsuarioExterno { get; set; } = string.Empty;
    public string FotoPerfilUrl { get; set; } = string.Empty;
    public int? SeguidoresExterno { get; set; }
    public bool PerfilExternoVerificado { get; set; }
    public bool? UsuarioSigueCuenta { get; set; }
    public bool? CuentaSigueUsuario { get; set; }
    public DateTime? FechaHoraPerfilExterno { get; set; }
    public string MercadoLibreQuestionStatus { get; set; } = string.Empty;
    public string MercadoLibreItemStatus { get; set; } = string.Empty;
    public string MercadoLibreItemPermalink { get; set; } = string.Empty;
    /// <summary>Solo WEBCHAT: última página del sitio desde la que escribió el visitante.</summary>
    public string OrigenPaginaUrl { get; set; } = string.Empty;
    /// <summary>Solo WEBCHAT: valor de data-contexto del snippet (ej. "actualizacion-v3-2").</summary>
    public string OrigenContexto { get; set; } = string.Empty;
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public List<ConversacionClienteAsociadoDto> ClientesAsociados { get; set; } = [];
    /// <summary>Descripción de TA_CLASIFICACIONES para el código en VT_CLIENTES.Clasificacion — vacío si no hay cliente identificado o no tiene clasificación cargada.</summary>
    public string ClasificacionDescripcion { get; set; } = string.Empty;
    /// <summary>Ver <see cref="ConversacionAbonoEstados"/> — solo tiene sentido cuando ClienteCodigo no está vacío.</summary>
    public string EstadoAbono { get; set; } = string.Empty;
    public int? IdContacto { get; set; }
    public string ContactoNombre { get; set; } = string.Empty;
    public string ContactoTelefono { get; set; } = string.Empty;
    public string ContactoCelular { get; set; } = string.Empty;
    public string ContactoEmail { get; set; } = string.Empty;
    public string ContactoCargo { get; set; } = string.Empty;
    public string ContactoObservaciones { get; set; } = string.Empty;
    public string ContactoNotas { get; set; } = string.Empty;
    public string ClienteObservaciones { get; set; } = string.Empty;
    public string ClienteNotaCuenta { get; set; } = string.Empty;
    public string CodigoEstado { get; set; } = string.Empty;
    public string EstadoDescripcion { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string TecnicoNombre { get; set; } = string.Empty;
    public string ResumenUltimoMensaje { get; set; } = string.Empty;
    public string Prioridad { get; set; } = string.Empty;
    public bool Archivada { get; set; }
    public bool Bloqueada { get; set; }
    public DateTime? FechaHoraPrimerMensaje { get; set; }
    public DateTime FechaHoraUltimoMensaje { get; set; }
    public DateTime? FechaHoraUltimoMensajeCliente { get; set; }
    public bool VentanaWhatsAppActiva { get; set; }
    public DateTime? FechaHoraVencimientoVentanaWhatsApp { get; set; }
    public bool EsWhatsAppQr { get; set; }
    public DateTime? FechaHoraCierre { get; set; }
    /// <summary>Ver dbo.CONV_WHATSAPP_NUMEROS — null si la conversación no tiene un número propio fijado.</summary>
    public int? IdNumeroWhatsApp { get; set; }
}

/// <summary>
/// Estado de abono al mantenimiento según dbo.MA_CUENTAS_AUTOCPTES (cualquier fila de la
/// cuenta, sin filtrar por Concepto — la más reciente por FechaUltMov gana si hay varias).
/// </summary>
public static class ConversacionAbonoEstados
{
    public const string Abonado = "Abonado";
    public const string Suspendido = "Suspendido";
    public const string SinAbono = "SinAbono";
}

public sealed class ConversacionClienteCandidateDto
{
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string Provincia { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
}

public sealed class ConversacionClienteAsociadoDto
{
    public string Codigo { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
}

public sealed class ConversacionRelacionarClienteRequest
{
    public long IdConversacion { get; set; }
    public string ClienteCodigo { get; set; } = string.Empty;
}

/// <summary>
/// Análisis IA (Nivel 1 del roadmap de automatizaciones) de una conversación:
/// resumen breve, intención del cliente y sentimiento. No usa la base de conocimiento
/// (es análisis del propio hilo), se genera con una llamada directa a OpenAI.
/// </summary>
public sealed class ConversacionAnalisisDto
{
    public string Resumen { get; set; } = string.Empty;
    public string Intencion { get; set; } = string.Empty;
    /// <summary>POSITIVO / NEUTRO / NEGATIVO.</summary>
    public string Sentimiento { get; set; } = "NEUTRO";
}

/// <summary>
/// Datos extraídos por IA de una conversación para prellenar una oportunidad/cotización:
/// un título corto y la descripción de lo que necesita el cliente.
/// </summary>
public sealed class ConversacionExtraccionDto
{
    public string Titulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
}

public sealed class ConversacionMensajeDto
{
    public long IdMensaje { get; set; }
    public long IdConversacion { get; set; }
    public string TelefonoWhatsApp { get; set; } = string.Empty;
    public string WhatsAppMessageId { get; set; } = string.Empty;
    public string WhatsAppReplyToMessageId { get; set; } = string.Empty;
    /// <summary>Original citado, aunque esté fuera de la página cargada. Sólo pertenece al mismo hilo.</summary>
    public ConversacionMensajeDto? MensajeCitado { get; set; }
    public string MessageType { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public string EstadoEnvio { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
    public string UsuarioAutor { get; set; } = string.Empty;
    public string SistemaAutor { get; set; } = string.Empty;
    public string IdTecnicoAutor { get; set; } = string.Empty;
    public string TecnicoAutorNombre { get; set; } = string.Empty;
    public bool TieneAdjuntos { get; set; }
    /// <summary>
    /// Marca interna de seguimiento (ej. "PENDIENTE"/"COMPLETADA") — nunca se envía al cliente,
    /// es solo para uso propio del agente. <c>null</c>/vacío = sin marcar.
    /// </summary>
    public string? MarcaInterna { get; set; }
    /// <summary>
    /// "HISTORY" (importado por history sync de Coexistence) o "WHATSAPP_BUSINESS_APP" (reflejo de un
    /// mensaje enviado desde la app de WhatsApp Business, vía smb_message_echoes) o vacío para mensajes
    /// normales de AlfaCore. Antes no se exponía al cliente -- un echo con autor vacío se atribuía por
    /// defecto a "Equipo Alfa", como si lo hubiera enviado AlfaCore.
    /// </summary>
    public string Origen { get; set; } = string.Empty;

    /// <summary>Automatización que mandó el mensaje (BOT, AUTOMATIZACION, ...); vacío si lo mandó una persona.</summary>
    public string AutorAutomatico { get; set; } = string.Empty;

    /// <summary>
    /// Respuesta del asistente IA: marcada como BOT, o un saliente viejo sin autor ni origen (antes de
    /// 2026-10-15 los mensajes automáticos se grababan sin marca).
    /// </summary>
    public bool EsRespuestaAsistente =>
        string.Equals(Direction, "SALIENTE", StringComparison.OrdinalIgnoreCase)
        && (string.Equals(AutorAutomatico, "BOT", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(AutorAutomatico) && string.IsNullOrWhiteSpace(UsuarioAutor) && string.IsNullOrWhiteSpace(Origen)));
}

public sealed class ConversacionMensajesPaginaDto
{
    public List<ConversacionMensajeDto> Messages { get; set; } = [];
    public int TotalMessages { get; set; }
    public bool HasMoreBefore { get; set; }
}

public sealed class ConversacionAuditoriaMensajeDto
{
    public long IdMensaje { get; set; }
    public long IdConversacion { get; set; }
    public string NombreConversacion { get; set; } = string.Empty;
    public string TelefonoWhatsApp { get; set; } = string.Empty;
    public string EstadoDescripcion { get; set; } = string.Empty;
    public string TecnicoNombre { get; set; } = string.Empty;
    public string MessageType { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
    public bool TieneAdjuntos { get; set; }
}

public sealed class ConversacionTypingRequest
{
    public long IdConversacion { get; set; }
    public string? ClienteId { get; set; }
    public string? IdTecnico { get; set; }
    public string? NombreTecnico { get; set; }
    public string? Usuario { get; set; }
    public string? Sistema { get; set; }
    public bool Escribiendo { get; set; }
}

public sealed class ConversacionTypingDto
{
    public string ClienteId { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string NombreTecnico { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string Sistema { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
}

public sealed class ConversacionAdjuntoDto
{
    public long IdAdjunto { get; set; }
    public long IdMensaje { get; set; }
    public string TipoArchivo { get; set; } = string.Empty;
    public string NombreArchivo { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public string UrlArchivo { get; set; } = string.Empty;
    public string RutaLocal { get; set; } = string.Empty;
    public long TamanoBytes { get; set; }
    public bool ArchivoDisponible { get; set; }
    public bool PuedeRecuperarse { get; set; }
    public string EstadoAlmacenamiento { get; set; } = string.Empty;
    /// <summary>Transcripción interna del audio (botón "Transcribir"); vacía si no se pidió.</summary>
    public string Transcripcion { get; set; } = string.Empty;
}

public sealed class ConversacionStickerFavoritoDto
{
    public long IdFavorito { get; set; }
    public long IdAdjunto { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
}

public sealed class ConversacionSendMessageRequest
{
    public long IdConversacion { get; set; }
    public string Texto { get; set; } = string.Empty;
    public string MessageType { get; set; } = "TEXT";
    public int? IdNumeroWhatsApp { get; set; }
    public bool UsarApiMetaPredeterminada { get; set; }
    public string? WhatsAppReplyToMessageId { get; set; }
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }

    /// <summary>
    /// Botones de respuesta rápida (máx. 3): el mensaje sale como interactivo de WhatsApp (sólo API de
    /// Meta). Se usa en la encuesta de satisfacción (2026-10-19).
    /// </summary>
    public IReadOnlyList<ConversacionBotonRespuesta>? Botones { get; set; }
}

/// <summary>Reenvío de un mensaje de texto que falló (botón "Reenviar" del mensaje con error).</summary>
public sealed class ConversacionReenviarMensajeRequest
{
    public long IdMensaje { get; set; }
    public int? IdNumeroWhatsApp { get; set; }
    public bool UsarApiMetaPredeterminada { get; set; }
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionesInboxPreferenceDto
{
    public string Canal { get; set; } = "SOCIAL";
    public int? IdNumeroWhatsApp { get; set; }
}

public sealed class ConversacionWhatsAppNumeroRequest
{
    public long IdConversacion { get; set; }
    public int IdNumeroWhatsApp { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionReaccionRequest
{
    public long IdConversacion { get; set; }
    public long IdMensaje { get; set; }
    public string Emoji { get; set; } = string.Empty;
    /// <summary>
    /// true = quitar la reacción previamente enviada por AlfaCore a este mensaje (Meta acepta un
    /// mensaje de reacción con emoji vacío para esto). Explícito en vez de inferir de Emoji vacío para
    /// que un Emoji vacío por error de cliente siga rechazándose como antes.
    /// </summary>
    public bool RemoveReaction { get; set; }
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionNotaInternaRequest
{
    public long IdConversacion { get; set; }
    public string Texto { get; set; } = string.Empty;
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionEventoInternoRequest
{
    public long IdConversacion { get; set; }
    public string Texto { get; set; } = string.Empty;
    public string? IdTecnicoAutor { get; set; }
    public string? NombreTecnicoAccion { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

/// <summary>Pausar o reactivar a mano el asistente en una conversación (queda como evento en la charla).</summary>
public sealed class ConversacionAsistentePausaRequest
{
    public long IdConversacion { get; set; }
    public bool Pausar { get; set; }
    public string? IdTecnicoAutor { get; set; }
    public string? NombreTecnicoAccion { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

/// <summary>Si el asistente puede responder en la conversación y, si no, por qué.</summary>
public enum ConversacionAsistenteEstado
{
    /// <summary>El asistente está apagado en la base (o no aplica al canal).</summary>
    NoAplica = 0,
    Activo = 1,
    /// <summary>Alguien del equipo lo pausó a mano; vuelve al reactivarlo o al cerrar la conversación.</summary>
    PausadoAMano = 2,
    /// <summary>Una persona del equipo le contestó al cliente o se asignó la charla: el caso es suyo.</summary>
    AtiendeElEquipo = 3
}

public sealed class ConversacionAsignacionRequest
{
    public long IdConversacion { get; set; }
    public string? IdTecnico { get; set; }
    public string? IdTecnicoAutor { get; set; }
    public string? NombreTecnicoAccion { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
    public string? Observaciones { get; set; }

    /// <summary>
    /// Avisar a la persona asignada (push al celular). El CRM lo apaga porque ya avisa la
    /// oportunidad, y así no le llegan dos avisos por la misma asignación.
    /// </summary>
    public bool NotificarAsignado { get; set; } = true;
}

public sealed class ConversacionEstadoRequest
{
    public long IdConversacion { get; set; }
    public string CodigoEstado { get; set; } = string.Empty;
    public string? IdTecnicoAutor { get; set; }
    public string? NombreTecnicoAccion { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
    public string? Observaciones { get; set; }
}

public sealed class ConversacionMessageResultDto
{
    public long IdMensaje { get; set; }
    public string EstadoEnvio { get; set; } = string.Empty;
    public string WhatsAppMessageId { get; set; } = string.Empty;
    public string MessageIdExterno { get; set; } = string.Empty;
}

public sealed class ConversacionWebhookResultDto
{
    public long IdWebhookLog { get; set; }
    public int MensajesDetectados { get; set; }
    public int MensajesProcesados { get; set; }
    public string Detalle { get; set; } = string.Empty;
}

public sealed class ConversacionUploadAdjuntoRequest
{
    public long IdConversacion { get; set; }
    public int? IdNumeroWhatsApp { get; set; }
    public bool UsarApiMetaPredeterminada { get; set; }
    public string NombreArchivo { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public string TipoArchivo { get; set; } = string.Empty;
    public Stream Contenido { get; set; } = Stream.Null;
    public long TamanoBytes { get; set; }
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionAdjuntoServeDto
{
    public string RutaLocal { get; set; } = string.Empty;
    public bool RutaLocalConfiable { get; set; }
    public string MimeType { get; set; } = string.Empty;
    public string NombreArchivo { get; set; } = string.Empty;
    public string NombreDescarga { get; set; } = string.Empty;
    public byte[] Contenido { get; set; } = [];
    public DateTime? FechaHoraModificacion { get; set; }
}

public sealed class ConversacionAdjuntosRecoveryResultDto
{
    public int AdjuntosRevisados { get; set; }
    public int AdjuntosDisponibles { get; set; }
    public int AdjuntosRecuperados { get; set; }
    public int MensajesHidratados { get; set; }
}

public sealed class ConversacionCrearHiloInternoRequest
{
    public string NombreHilo { get; set; } = string.Empty;
    /// <summary>
    /// Hilo de avisos automáticos del sistema (por ejemplo "MONITOR"): se ve también en la bandeja Todos,
    /// resaltado (2026-11-27). Se guarda como "SISTEMA:{valor}" en IdentificadorExternoConversacion.
    /// </summary>
    public string? AvisoSistema { get; set; }
    public string? IdTecnico { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionRenameRequest
{
    public long IdConversacion { get; set; }
    public string NombreVisible { get; set; } = string.Empty;
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionCrearWhatsAppRequest
{
    public string TelefonoWhatsApp { get; set; } = string.Empty;
    public int? IdNumeroWhatsApp { get; set; }
    public string? IdTecnico { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionCrearWhatsAppResultDto
{
    public long IdConversacion { get; set; }
    public bool Creada { get; set; }
    public bool ContactoAsociado { get; set; }
    public string TelefonoWhatsApp { get; set; } = string.Empty;
    public string NombreVisible { get; set; } = string.Empty;
}

public sealed class ConversacionWebhookRequest
{
    public JsonDocument Payload { get; set; } = JsonDocument.Parse("{}");
    public string RawPayload { get; set; } = string.Empty;
    public IDictionary<string, string> Headers { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public Action<string>? TraceStage { get; set; }
}

public sealed class ConversacionWhatsAppWebIncomingMessageDto
{
    public string InstanceName { get; set; } = string.Empty;
    public string PhoneNumberId { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    public string ReplyToMessageId { get; set; } = string.Empty;
    public string MessageType { get; set; } = "TEXT";
    public string Text { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
    public string RawJson { get; set; } = string.Empty;
}

/// <summary>
/// Ack/receipt de un mensaje SALIENTE de WhatsApp Web (messages.update de Baileys) -- nunca es un
/// mensaje nuevo, solo el cambio de estado de uno que AlfaCore ya envió. Ver worker.mjs, evento
/// "messages.update" / proto.WebMessageInfo.Status.
/// </summary>
public sealed class ConversacionWhatsAppWebAckDto
{
    public string ExternalMessageId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; }
}

public sealed class ConversacionWhatsAppWebSendResultDto
{
    public string ExternalMessageId { get; set; } = string.Empty;
    public string EstadoEnvio { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
}

public sealed class ConversacionTecnicoOptionDto
{
    public string IdTecnico { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string UsuarioAsociado { get; set; } = string.Empty;
    public string SistemaAsociado { get; set; } = string.Empty;
}

public sealed class ConversacionEstadoOptionDto
{
    public string CodigoEstado { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public bool EsCerrado { get; set; }
    public int Orden { get; set; }
}

public sealed class ConversacionPlantillaFilters
{
    /// <summary>
    /// Base esperada por la ruta que inició la carga de plantillas. El servicio la valida contra la
    /// sesión activa antes de consultar SQL para impedir lecturas de otro tenant.
    /// </summary>
    public int? ExpectedBaseId { get; set; }
    public int? IdNumeroWhatsApp { get; set; }
    public string Search { get; set; } = string.Empty;
    public string? EstadoMeta { get; set; }
    public string? Categoria { get; set; }
    public string? Idioma { get; set; }
    public bool IncluirInactivas { get; set; }
}

public sealed class ConversacionPlantillaDto
{
    public long IdPlantilla { get; set; }
    public string NombreVisible { get; set; } = string.Empty;
    public string NombreMeta { get; set; } = string.Empty;
    public string Categoria { get; set; } = ConversacionPlantillaCategorias.Marketing;
    public string Idioma { get; set; } = "es_AR";
    public string EncabezadoFormato { get; set; } = ConversacionPlantillaEncabezados.Texto;
    public string EncabezadoTexto { get; set; } = string.Empty;
    public string CuerpoTexto { get; set; } = string.Empty;
    public string PieTexto { get; set; } = string.Empty;
    public string EjemplosVariablesJson { get; set; } = string.Empty;
    public string ComponentesMetaJson { get; set; } = string.Empty;
    public string EstadoLocal { get; set; } = ConversacionPlantillaEstadosLocales.Borrador;
    public string EstadoMeta { get; set; } = string.Empty;
    public string MetaTemplateId { get; set; } = string.Empty;
    public string MetaRechazoMotivo { get; set; } = string.Empty;
    public string? WabaId { get; set; }
    public bool Activa { get; set; } = true;
    public DateTime FechaHoraGrabacion { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }
    public DateTime? FechaHoraSincronizacion { get; set; }
    public bool EsMetaRemota { get; set; }

    /// <summary>
    /// Mapping persistido posición (1-based, coincide con {{N}}) -> VariableKey del catálogo
    /// (<see cref="WhatsAppTemplateVariableCatalog"/>), solo para el componente BODY. Una posición sin
    /// entrada acá es manual (sin mapping). Se carga desde dbo.CONV_PLANTILLAS_VARIABLES.
    /// </summary>
    public Dictionary<int, string> VariableMappings { get; set; } = new();
}

public sealed class ConversacionPlantillaSaveRequest
{
    public int? IdNumeroWhatsApp { get; set; }
    public long IdPlantilla { get; set; }
    public string NombreVisible { get; set; } = string.Empty;
    public string NombreMeta { get; set; } = string.Empty;
    public string Categoria { get; set; } = ConversacionPlantillaCategorias.Marketing;
    public string Idioma { get; set; } = "es_AR";
    public string EncabezadoFormato { get; set; } = ConversacionPlantillaEncabezados.Texto;
    public string EncabezadoTexto { get; set; } = string.Empty;
    public string CuerpoTexto { get; set; } = string.Empty;
    public string PieTexto { get; set; } = string.Empty;
    public string EjemplosVariablesJson { get; set; } = string.Empty;
    public bool Activa { get; set; } = true;
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }

    /// <summary>
    /// Mapping posición -> VariableKey a persistir para el componente BODY. El servicio recalcula qué
    /// posiciones existen realmente en el CuerpoTexto final y descarta como huérfanas las que ya no
    /// aparecen; nunca infiere una VariableKey nueva a partir del texto.
    /// </summary>
    public Dictionary<int, string> VariableMappings { get; set; } = new();
}

public sealed class ConversacionPlantillaSubmitRequest
{
    public long IdPlantilla { get; set; }
    public int? IdNumeroWhatsApp { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionPlantillaSendRequest
{
    public long IdConversacion { get; set; }
    public long IdPlantilla { get; set; }
    public string NombreMeta { get; set; } = string.Empty;
    public string Idioma { get; set; } = string.Empty;
    public bool EsMetaRemota { get; set; }
    public List<string> ValoresVariables { get; set; } = [];

    /// <summary>
    /// Valores por VariableKey del catálogo (ej. "tarea.titulo"). Si la plantilla tiene guardado qué
    /// variable va en cada {{N}} (CONV_PLANTILLAS_VARIABLES), cada posición toma el valor de su key; las
    /// posiciones sin mapping (plantillas viejas) siguen usando <see cref="ValoresVariables"/> por posición.
    /// </summary>
    public Dictionary<string, string> ValoresPorVariable { get; set; } = new(StringComparer.Ordinal);
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }

    /// <summary>
    /// Archivo del encabezado (PDF o imagen) elegido al enviar, para plantillas con HEADER DOCUMENT/IMAGE.
    /// Vacío: se usa el archivo guardado con la plantilla (CONV_PLANTILLAS_ENCABEZADO), si tiene.
    /// </summary>
    public string? EncabezadoArchivoNombre { get; set; }
    public string? EncabezadoArchivoMime { get; set; }
    public byte[]? EncabezadoArchivoContenido { get; set; }
}

/// <summary>
/// Plantilla aprobada con encabezado DOCUMENT: el archivo viaja dentro de la plantilla, así que se
/// puede enviar con la ventana de 24 h vencida (un adjunto suelto no). Lo usa Cierre de caja.
/// </summary>
public sealed class ConversacionPlantillaDocumentoSendRequest
{
    public long IdConversacion { get; set; }
    public long IdPlantilla { get; set; }
    public bool EsMetaRemota { get; set; }
    public List<string> ValoresVariables { get; set; } = [];
    public string NombreArchivo { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public byte[] Contenido { get; set; } = [];
    public string? UsuarioAccion { get; set; }
    public string? SistemaAccion { get; set; }
}

public sealed class ConversacionProgramarRequest
{
    public long IdConversacion { get; set; }
    public DateTime FechaProgramada { get; set; }

    /// <summary>TEXTO | PLANTILLA (plantilla obligatoria si la ventana estará cerrada a la hora objetivo).</summary>
    public string TipoEnvio { get; set; } = "TEXTO";
    public string Texto { get; set; } = string.Empty;
    public long? IdPlantilla { get; set; }
    public List<string> ValoresVariables { get; set; } = [];
    public string? IdTecnicoAutor { get; set; }
    public string? UsuarioAccion { get; set; }
}

public sealed class ConversacionMensajeProgramadoDto
{
    public long IdProgramado { get; set; }
    public long IdConversacion { get; set; }
    public DateTime FechaProgramada { get; set; }
    public string TipoEnvio { get; set; } = "TEXTO";
    public string Texto { get; set; } = string.Empty;
    public long? IdPlantilla { get; set; }
    public string PlantillaNombre { get; set; } = string.Empty;
    public string Estado { get; set; } = "PENDIENTE";
    public string MotivoError { get; set; } = string.Empty;
    public string UsuarioAutor { get; set; } = string.Empty;
    public DateTime FechaCreacion { get; set; }
}

public sealed class ConversacionPlantillaMessageResultDto
{
    public long IdMensaje { get; set; }
    public string EstadoEnvio { get; set; } = string.Empty;
    public string WhatsAppMessageId { get; set; } = string.Empty;
}

public sealed class ConversacionPlantillasSyncResultDto
{
    public int TotalMeta { get; set; }
    public int Insertadas { get; set; }
    public int Actualizadas { get; set; }
    public int SinCambios { get; set; }
    public int ConError { get; set; }
}

public sealed class ConversacionPlantillaAutoValuesDto
{
    public List<string> Valores { get; set; } = [];
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    /// <summary>Datos que no se pudieron completar solos.</summary>
    public List<PlantillaDatoFaltante> Faltantes { get; set; } = [];
}

/// <summary>Variable de una plantilla sin dato. Clave vacía: es un dato libre, que se escribe en cada envío.</summary>
public sealed record PlantillaDatoFaltante(string Clave, int Posicion, string Mensaje);

/// <summary>
/// Formato del encabezado (HEADER) de una plantilla creada en AlfaCore. DOCUMENT: el archivo se elige
/// al enviar (ej. el Excel de Cierre de caja); para la aprobación se manda a Meta un PDF de ejemplo.
/// </summary>
public static class ConversacionPlantillaEncabezados
{
    public const string Texto = "TEXT";
    public const string Documento = "DOCUMENT";
    public const string Imagen = "IMAGE";

    public static string Normalizar(string? value)
        => value?.Trim().ToUpperInvariant() switch
        {
            Documento => Documento,
            Imagen => Imagen,
            _ => Texto
        };

    /// <summary>True si el encabezado lleva un archivo (PDF o imagen) que se manda junto con la plantilla.</summary>
    public static bool LlevaArchivo(string? value) => Normalizar(value) is Documento or Imagen;

    /// <summary>Tipos de archivo que acepta Meta para cada encabezado (para el selector de archivos).</summary>
    public static string AcceptDe(string? value) => Normalizar(value) == Imagen ? "image/jpeg,image/png" : "application/pdf";
}

/// <summary>Archivo de encabezado guardado con la plantilla (la oferta en PDF o la imagen): se usa como
/// ejemplo al pedir la aprobación en Meta y se manda por defecto al enviar la plantilla.</summary>
public sealed class ConversacionPlantillaEncabezadoArchivoDto
{
    public long IdPlantilla { get; set; }
    public string NombreArchivo { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public byte[] Contenido { get; set; } = [];
    public long TamanoBytes { get; set; }
}

public static class ConversacionPlantillaCategorias
{
    public const string Marketing = "MARKETING";
    public const string Utility = "UTILITY";
    public const string Authentication = "AUTHENTICATION";
}

public static class ConversacionPlantillaEstadosLocales
{
    public const string Borrador = "BORRADOR";
    public const string Enviada = "ENVIADA";
    public const string Sincronizada = "SINCRONIZADA";
}

/// <summary>Respuesta rápida: se inserta en el chat escribiendo "::" + <see cref="Atajo"/>.</summary>
public sealed class ConversacionRespuestaRapidaDto
{
    public int IdRespuesta { get; set; }
    public string Atajo { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
}

/// <summary>Reglas compartidas por la pantalla de configuración y el chat (sin acceso a datos).</summary>
public static class ConversacionRespuestasRapidas
{
    public const string Disparador = "::";
    public const int LargoMaximoAtajo = 40;
    public const int MaximoSugerencias = 8;

    /// <summary>
    /// Atajo tal como se guarda: sin los "::" del principio (si el usuario los escribió) y sin
    /// espacios, porque en el chat el atajo termina donde hay un espacio.
    /// </summary>
    public static string NormalizarAtajo(string? atajo)
    {
        var value = new string((atajo ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray()).TrimStart(':');
        return value.Length > LargoMaximoAtajo ? value[..LargoMaximoAtajo] : value;
    }

    /// <summary>
    /// Sugerencias para lo escrito después de "::". Primero las que empiezan con eso, después las
    /// que lo contienen en el atajo y por último las que lo contienen en el texto. Sin nada
    /// escrito devuelve todas (hasta el máximo), ordenadas por atajo.
    /// </summary>
    public static IReadOnlyList<ConversacionRespuestaRapidaDto> Filtrar(IEnumerable<ConversacionRespuestaRapidaDto> respuestas, string? consulta)
    {
        var q = (consulta ?? string.Empty).Trim().TrimStart(':');
        var lista = respuestas.Where(r => !string.IsNullOrWhiteSpace(r.Atajo)).ToList();
        if (q.Length == 0)
            return lista.OrderBy(r => r.Atajo, StringComparer.OrdinalIgnoreCase).Take(MaximoSugerencias).ToList();

        static int Rango(ConversacionRespuestaRapidaDto r, string q)
        {
            if (r.Atajo.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 0;
            if (r.Atajo.Contains(q, StringComparison.OrdinalIgnoreCase)) return 1;
            if (r.Texto.Contains(q, StringComparison.OrdinalIgnoreCase)) return 2;
            return 3;
        }

        return lista
            .Select(r => (Respuesta: r, Rango: Rango(r, q)))
            .Where(x => x.Rango < 3)
            .OrderBy(x => x.Rango)
            .ThenBy(x => x.Respuesta.Atajo, StringComparer.OrdinalIgnoreCase)
            .Take(MaximoSugerencias)
            .Select(x => x.Respuesta)
            .ToList();
    }
}

public sealed class ConversacionEtiquetaDto
{
    public int IdEtiqueta { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
}
