namespace AlfaCore.Models;

/// <summary>Aviso de la campana de la barra superior (recordatorios y novedades del usuario).</summary>
public sealed class AvisoDto
{
    /// <summary>Identifica el aviso para marcarlo como leído (ej. "cal:123:aviso", "res:45", "nov:7").</summary>
    public string Clave { get; set; } = string.Empty;
    public string Tipo { get; set; } = AvisoTipos.Evento;
    public string Titulo { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
    /// <summary>Momento al que se refiere el aviso (inicio del evento, alta de la reserva, publicación).</summary>
    public DateTime FechaHora { get; set; }
    /// <summary>Ruta interna (sin base) a la que lleva el aviso; vacía si se lee en el mismo panel.</summary>
    public string Ruta { get; set; } = string.Empty;
    public bool Leido { get; set; }
    /// <summary>Contenido ampliado que se muestra en el panel (novedades).</summary>
    public string Contenido { get; set; } = string.Empty;
}

public static class AvisoTipos
{
    public const string Guardia = "GUARDIA";
    public const string Reunion = "REUNION";
    public const string Capacitacion = "CAPACITACION";
    public const string Evento = "EVENTO";
    public const string Reserva = "RESERVA";
    public const string Asignado = "ASIGNADO";
    public const string Novedad = "NOVEDAD";
    public const string Ticket = "TICKET";
    public const string Crm = "CRM";
    public const string TopeIa = "TOPE_IA";
    public const string Conversacion = "CONVERSACION";
    public const string AsistenteAprendizaje = "ASISTENTE_APRENDIZAJE";
    public const string CalificacionMala = "CALIFICACION_MALA";
    public const string InformeCliente = "INFORME_CLIENTE";
}

/// <summary>Respuesta del cliente a un informe de ticket (Conforme o Consulta) desde el link público.</summary>
public sealed record AvisoInformeRespuestaFuente(
    long IdRespuesta, long IdTicket, int Numero, string IdTecnico, string UsuarioInforme,
    string Tipo, string Nombre, string Texto, string Cliente, DateTime FechaHora);

/// <summary>Encuesta de satisfacción respondida con "Mal" (2026-10-19).</summary>
public sealed record AvisoCalificacionFuente(long IdEncuesta, long IdConversacion, string Contacto, string Comentario, DateTime FechaRespuesta);

/// <summary>Correcciones del asistente pendientes de aprobar (solo para administradores de Conversaciones).</summary>
public sealed record AvisoCorreccionesFuente(int Pendientes, int UltimoId, DateTime UltimaFecha);

/// <summary>Última asignación de una conversación abierta asignada a un técnico del usuario.</summary>
public sealed class AvisoConversacionFuente
{
    public long IdConversacion { get; set; }
    public long IdAsignacion { get; set; }
    public string IdTecnico { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public string UsuarioAccion { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }

    /// <summary>El asistente la asignó porque el cliente pide novedades de un tema pendiente.</summary>
    public bool EsPedidoNovedades => Observaciones.StartsWith("Pide novedades", StringComparison.OrdinalIgnoreCase);

    /// <summary>El asistente la asignó porque el cliente avisa que su tema ya se resolvió.</summary>
    public bool EsAvisoResuelto => Observaciones.StartsWith("Avisa que se resolvi", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Oportunidad abierta del CRM asignada a un técnico/vendedor del usuario.</summary>
public sealed class AvisoCrmFuente
{
    public long IdOportunidad { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string EtapaNombre { get; set; } = string.Empty;
    public string UsuarioAlta { get; set; } = string.Empty;
    public DateTime FechaAlta { get; set; }
    public DateTime? FechaModificacion { get; set; }
}

/// <summary>Ticket abierto asignado a un técnico del usuario.</summary>
public sealed class AvisoTicketFuente
{
    public long IdTicket { get; set; }
    public int Numero { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string EstadoNombre { get; set; } = string.Empty;
    public string UsuarioAlta { get; set; } = string.Empty;
    public DateTime FechaAlta { get; set; }
    public DateTime? FechaModificacion { get; set; }
}

/// <summary>Evento de calendario con los datos que necesita el centro de avisos.</summary>
public sealed class AvisoEventoFuente
{
    public long IdEvento { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Tipo { get; set; } = string.Empty;
    public DateTime FechaInicio { get; set; }
    public DateTime FechaFin { get; set; }
    public bool TodoElDia { get; set; }
    public string IdTecnico { get; set; } = string.Empty;
    public string UsuarioAlta { get; set; } = string.Empty;
    public DateTime? FechaAlta { get; set; }
    public int? MinutosAntes { get; set; }
    public long? IdReserva { get; set; }
    public string ReservaCliente { get; set; } = string.Empty;
    public string ReservaRazonSocial { get; set; } = string.Empty;
    public string ReservaTipoCapacitacion { get; set; } = string.Empty;
    public DateTime? ReservaFechaAlta { get; set; }
}

/// <summary>Novedad publicada que el usuario todavía no leyó.</summary>
public sealed class AvisoNovedadFuente
{
    public long IdNovedad { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Bajada { get; set; } = string.Empty;
    public string Resumen { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public DateTime FechaPublicacion { get; set; }
}
