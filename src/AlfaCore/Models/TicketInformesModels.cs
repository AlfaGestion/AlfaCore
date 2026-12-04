namespace AlfaCore.Models;

public static class TicketInformeEstados
{
    public const string Borrador = "BORRADOR";
    public const string Publicado = "PUBLICADO";
}

/// <summary>Informe al cliente de un ticket (TICK_INFORMES).</summary>
public sealed class TicketInformeDto
{
    public int IdInforme { get; set; }
    public long IdTicket { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Html { get; set; } = string.Empty;
    public string Estado { get; set; } = TicketInformeEstados.Borrador;
    public bool GeneradoIA { get; set; }
    public string UsuarioAlta { get; set; } = string.Empty;
    public DateTime FechaHoraAlta { get; set; }
    public string UsuarioModificacion { get; set; } = string.Empty;
    public DateTime? FechaHoraModificacion { get; set; }
    public DateTime? FechaHoraPublicacion { get; set; }
    public int Vistas { get; set; }
    public DateTime? UltimaVista { get; set; }
    public string UltimaRespuestaTipo { get; set; } = string.Empty;
    public string UltimaRespuestaNombre { get; set; } = string.Empty;
    public DateTime? UltimaRespuestaFecha { get; set; }

    public bool Publicado => Estado == TicketInformeEstados.Publicado;
}

public sealed class TicketInformeGuardarRequest
{
    public int? IdInforme { get; set; }
    public long IdTicket { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Html { get; set; } = string.Empty;
    public bool GeneradoIA { get; set; }
    public string Usuario { get; set; } = string.Empty;
}

/// <summary>Dónde se publica el link: la base y la empresa de la sesión, y la raíz del sitio.</summary>
public sealed record TicketInformeDestino(string IdWeb, int IdBase, string BaseUrl);

/// <summary>Lo que ve el cliente en la página pública.</summary>
public sealed class TicketInformePublicoDto
{
    public int IdInforme { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Html { get; set; } = string.Empty;
    public int NumeroTicket { get; set; }
    public string TituloTicket { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public DateTime? FechaHoraPublicacion { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }
    /// <summary>WhatsApp de soporte (TICKETS-INFORME-WHATSAPP-SOPORTE): si está, «Tengo una consulta» ofrece escribir por ahí.</summary>
    public string WhatsAppSoporte { get; set; } = string.Empty;

    /// <summary>Mensaje ya escrito para la consulta por WhatsApp: quién escribe y de qué ticket.</summary>
    public string MensajeWhatsAppConsulta(string? nombre)
    {
        var quien = (nombre ?? string.Empty).Trim();
        var cliente = Cliente.Trim();
        var deParte = quien.Length > 0 && cliente.Length > 0 ? $"soy {quien}, de {cliente}"
            : quien.Length > 0 ? $"Soy {quien}" : cliente.Length > 0 ? $"te escribo de parte de {cliente}" : "te escribo";
        return $"Hola, {deParte}. Tengo una consulta sobre el informe del ticket #{NumeroTicket} ({TituloTicket.Trim()}): ";
    }
}

/// <summary>Datos del ticket que usan la plantilla y la IA para armar el informe.</summary>
public sealed class TicketInformeContexto
{
    public long IdTicket { get; set; }
    public int Numero { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public DateTime FechaHoraAlta { get; set; }
    public List<(DateTime Fecha, string Tipo, string Texto, string Usuario)> Actividad { get; set; } = [];
    public List<(DateTime Fecha, string Direccion, string Texto)> Mensajes { get; set; } = [];
    public List<(DateTime Fecha, int Minutos, string Texto)> Partes { get; set; } = [];
}

public static class TicketInformeRespuestaTipos
{
    public const string Conforme = "CONFORME";
    public const string Consulta = "CONSULTA";
}

/// <summary>
/// A quién se avisa cuando el cliente responde un informe (Conforme o Consulta): al técnico responsable del ticket;
/// si el ticket no tiene técnico, a los coordinadores de Tickets (TICKETS-AVISO-COORDINADORES); si tampoco hay,
/// a quien escribió el informe. Única regla para la campana (CentroAvisosService) y el push (TicketInformesService).
/// </summary>
public static class TicketInformeAvisos
{
    public static bool EsParaUsuario(string idTecnicoTicket, string usuarioInforme, IReadOnlyCollection<string> tecnicosDelUsuario,
        string usuario, IReadOnlyCollection<string> coordinadores)
    {
        var tecnico = (idTecnicoTicket ?? string.Empty).Trim();
        if (tecnico.Length > 0)
            return tecnicosDelUsuario.Any(t => string.Equals(t.Trim(), tecnico, StringComparison.OrdinalIgnoreCase));
        var u = (usuario ?? string.Empty).Trim();
        if (coordinadores.Count > 0)
            return coordinadores.Any(c => string.Equals(c.Trim(), u, StringComparison.OrdinalIgnoreCase));
        return u.Length > 0 && string.Equals((usuarioInforme ?? string.Empty).Trim(), u, StringComparison.OrdinalIgnoreCase);
    }

    public static string Titulo(string tipo, int numeroTicket)
        => tipo == TicketInformeRespuestaTipos.Conforme
            ? $"Ticket #{numeroTicket}: el cliente dio conforme el informe"
            : $"Ticket #{numeroTicket}: el cliente hizo una consulta sobre el informe";

    public static string Detalle(string tipo, string quien, string texto)
    {
        var q = (quien ?? string.Empty).Trim();
        var t = (texto ?? string.Empty).Trim();
        if (t.Length > 160) t = t[..160] + "…";
        return tipo == TicketInformeRespuestaTipos.Conforme
            ? (q.Length > 0 ? $"{q} dice que está todo bien." : "Dice que está todo bien.") + (t.Length > 0 ? $" «{t}»" : string.Empty)
            : (q.Length > 0 ? $"{q}: " : string.Empty) + $"«{t}»";
    }

    /// <summary>Lista de coordinadores tal como se guarda en TICKETS-AVISO-COORDINADORES.</summary>
    public static IReadOnlyList<string> Coordinadores(string? valor)
        => new TicketsAvisosConfigDto { Coordinadores = valor ?? string.Empty }.CoordinadoresLista();
}

/// <summary>Respuesta del cliente desde la página pública (TICK_INFORME_RESPUESTAS).</summary>
public sealed class TicketInformeRespuestaDto
{
    public int IdRespuesta { get; set; }
    public int IdInforme { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
}

/// <summary>Datos para mandar el informe: a quién (contacto del ticket o cliente) y por dónde.</summary>
public sealed class TicketInformeEnvioDto
{
    public string Link { get; set; } = string.Empty;
    public int NumeroTicket { get; set; }
    public string TituloInforme { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public long? IdConversacion { get; set; }
    /// <summary>La conversación del ticket permite mandar texto libre ahora (ventana de 24 h de WhatsApp abierta).</summary>
    public bool WhatsAppDisponible { get; set; }
    public DateTime? WhatsAppVence { get; set; }
    /// <summary>Plantilla aprobada con la que sale el informe por WhatsApp (TICKETS-WA-INFORME-PLANTILLA). Null: no hay.</summary>
    public string? PlantillaWhatsApp { get; set; }
    /// <summary>Cómo le llega el mensaje al cliente (cuerpo de la plantilla con los datos del informe).</summary>
    public string PlantillaWhatsAppVistaPrevia { get; set; } = string.Empty;
}

public sealed class TicketInformeMailRequest
{
    public int IdInforme { get; set; }
    public string Para { get; set; } = string.Empty;
    public string Asunto { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
    public bool AdjuntarPdf { get; set; } = true;
    public string Usuario { get; set; } = string.Empty;
}
