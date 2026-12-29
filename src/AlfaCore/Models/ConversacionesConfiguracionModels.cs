namespace AlfaCore.Models;

public static class ConversacionWhatsAppProviderModes
{
    public const string MetaOnly = "META_ONLY";
    public const string WebOnly = "WEB_ONLY";
    public const string MetaAndWeb = "META_AND_WEB";
}

public static class ConversacionWhatsAppProviders
{
    public const string MetaCloud = "META_CLOUD";
    public const string WhatsAppWeb = "WHATSAPP_WEB";
}

public static class ConversacionWhatsAppWebSessionModes
{
    public const string Qr = "QR";
    public const string PhoneNumber = "PHONE_NUMBER";
}

public static class ConversacionWhatsAppWebSessionStatuses
{
    public const string Disconnected = "DISCONNECTED";
    public const string PendingQr = "PENDING_QR";
    public const string Connected = "CONNECTED";
}

public sealed class ConversacionWhatsAppConfigDto
{
    public string ProviderMode { get; set; } = ConversacionWhatsAppProviderModes.MetaOnly;
    public string DefaultProvider { get; set; } = ConversacionWhatsAppProviders.MetaCloud;
    public string VerifyToken { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string PhoneNumberId { get; set; } = string.Empty;
    public string BusinessAccountId { get; set; } = string.Empty;
    [System.Text.Json.Serialization.JsonIgnore]
    public string? MessagingAccountId { get; set; }
    public string AppSecret { get; set; } = string.Empty;
    public string ApiVersion { get; set; } = "v22.0";
    public string PublicBaseUrl { get; set; } = string.Empty;
    public string WebhookPath { get; set; } = "/api/conversaciones/whatsapp/webhook";
    public string WebSessionMode { get; set; } = ConversacionWhatsAppWebSessionModes.Qr;
    public string WebPhoneNumber { get; set; } = string.Empty;
    public string WebSessionStatus { get; set; } = ConversacionWhatsAppWebSessionStatuses.Disconnected;
    public string WebDisplayName { get; set; } = string.Empty;
    public string WebInstanceName { get; set; } = string.Empty;
    public string WebPairingToken { get; set; } = string.Empty;
    public string WebPairingCode { get; set; } = string.Empty;
    public string WebPairingQrPayload { get; set; } = string.Empty;
    public string WebPairingQrDataUrl { get; set; } = string.Empty;
    public DateTime? WebPairingGeneratedAtUtc { get; set; }
    public DateTime? WebPairingExpiresAtUtc { get; set; }
    public string WebRuntimeState { get; set; } = string.Empty;
    public string WebLastError { get; set; } = string.Empty;
    public int? WebWorkerProcessId { get; set; }
    public DateTime? WebRuntimeUpdatedAtUtc { get; set; }
    public string ConfigSource { get; set; } = string.Empty;

    public bool IsConfiguredForSend =>
        !string.IsNullOrWhiteSpace(AccessToken) &&
        !string.IsNullOrWhiteSpace(PhoneNumberId);

    public bool IsConfiguredForVerify =>
        !string.IsNullOrWhiteSpace(VerifyToken);

    public bool IsReadyForMetaSetup =>
        IsConfiguredForSend &&
        IsConfiguredForVerify &&
        !string.IsNullOrWhiteSpace(PublicBaseUrl);

    public bool UsesMetaProvider =>
        string.Equals(ProviderMode, ConversacionWhatsAppProviderModes.MetaOnly, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ProviderMode, ConversacionWhatsAppProviderModes.MetaAndWeb, StringComparison.OrdinalIgnoreCase);

    public bool UsesWebProvider =>
        string.Equals(ProviderMode, ConversacionWhatsAppProviderModes.WebOnly, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ProviderMode, ConversacionWhatsAppProviderModes.MetaAndWeb, StringComparison.OrdinalIgnoreCase);

    public bool IsWebSessionReady =>
        string.Equals(WebSessionStatus, ConversacionWhatsAppWebSessionStatuses.Connected, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(WebInstanceName);

    public bool HasWebPairingQr =>
        !string.IsNullOrWhiteSpace(WebPairingQrDataUrl) &&
        WebPairingExpiresAtUtc.HasValue;

    public bool HasWebPairingCode =>
        !string.IsNullOrWhiteSpace(WebPairingCode) &&
        WebPairingExpiresAtUtc.HasValue;

    public string GetWebhookUrl()
    {
        var baseUrl = (PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var path = string.IsNullOrWhiteSpace(WebhookPath) ? "/api/conversaciones/whatsapp/webhook" : WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return string.IsNullOrWhiteSpace(baseUrl) ? path : $"{baseUrl}{path}";
    }
}

public sealed class ConversacionWhatsAppWebPairingRequestDto
{
    public bool IncludeTextCode { get; set; } = true;
}

public sealed class ConversacionInstagramConfigDto
{
    public string AppId { get; set; } = string.Empty;
    public string AppSecret { get; set; } = string.Empty;
    public string VerifyToken { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string InstagramAccountId { get; set; } = string.Empty;
    public string FacebookPageId { get; set; } = string.Empty;
    public string ApiVersion { get; set; } = "v22.0";
    public string PublicBaseUrl { get; set; } = string.Empty;
    public string WebhookPath { get; set; } = "/api/conversaciones/instagram/webhook";
    public string ConfigSource { get; set; } = string.Empty;

    public bool IsConfiguredForSend =>
        !string.IsNullOrWhiteSpace(AccessToken) &&
        !string.IsNullOrWhiteSpace(InstagramAccountId);

    public bool IsConfiguredForVerify =>
        !string.IsNullOrWhiteSpace(VerifyToken);

    public bool IsReadyForMetaSetup =>
        IsConfiguredForSend &&
        IsConfiguredForVerify &&
        !string.IsNullOrWhiteSpace(PublicBaseUrl);

    public string GetWebhookUrl()
    {
        var baseUrl = (PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var path = string.IsNullOrWhiteSpace(WebhookPath) ? "/api/conversaciones/instagram/webhook" : WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return string.IsNullOrWhiteSpace(baseUrl) ? path : $"{baseUrl}{path}";
    }
}

public sealed class ConversacionFacebookConfigDto
{
    public string AppId { get; set; } = string.Empty;
    public string AppSecret { get; set; } = string.Empty;
    public string VerifyToken { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string PageId { get; set; } = string.Empty;
    public string PageUsername { get; set; } = string.Empty;
    public string ApiVersion { get; set; } = "v22.0";
    public string PublicBaseUrl { get; set; } = string.Empty;
    public string WebhookPath { get; set; } = "/api/conversaciones/facebook/webhook";
    public string ConfigSource { get; set; } = string.Empty;

    public bool IsConfiguredForSend =>
        !string.IsNullOrWhiteSpace(AccessToken) &&
        !string.IsNullOrWhiteSpace(PageId);

    public bool IsConfiguredForVerify =>
        !string.IsNullOrWhiteSpace(VerifyToken);

    public bool IsReadyForMetaSetup =>
        IsConfiguredForSend &&
        IsConfiguredForVerify &&
        !string.IsNullOrWhiteSpace(PublicBaseUrl);

    public string GetWebhookUrl()
    {
        var baseUrl = (PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var path = string.IsNullOrWhiteSpace(WebhookPath) ? "/api/conversaciones/facebook/webhook" : WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return string.IsNullOrWhiteSpace(baseUrl) ? path : $"{baseUrl}{path}";
    }
}

public sealed class ConversacionMercadoLibreConfigDto
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public string SellerId { get; set; } = string.Empty;
    public string SiteId { get; set; } = "MLA";
    public string PublicBaseUrl { get; set; } = string.Empty;
    public string WebhookPath { get; set; } = "/api/conversaciones/mercadolibre/webhook";
    public string OAuthCallbackPath { get; set; } = "/api/conversaciones/mercadolibre/oauth/callback";
    public string ApiBaseUrl { get; set; } = "https://api.mercadolibre.com";
    public string ConfigSource { get; set; } = string.Empty;

    /// <summary>
    /// La base está conectada con la app central de ALFA NET: el Client Secret viene del servidor
    /// (MercadoLibreCentral) y nunca se graba en TA_CONFIGURACION.
    /// </summary>
    public bool CredencialesCentrales { get; set; }

    public bool IsConfiguredForAuth =>
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);

    public bool IsConfiguredForApi =>
        IsConfiguredForAuth &&
        !string.IsNullOrWhiteSpace(AccessToken);

    public bool IsReadyForWebhook =>
        !string.IsNullOrWhiteSpace(PublicBaseUrl);

    public string GetWebhookUrl()
    {
        var baseUrl = (PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var path = string.IsNullOrWhiteSpace(WebhookPath) ? "/api/conversaciones/mercadolibre/webhook" : WebhookPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return string.IsNullOrWhiteSpace(baseUrl) ? path : $"{baseUrl}{path}";
    }

    public string GetOAuthCallbackUrl()
    {
        var baseUrl = (PublicBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var path = string.IsNullOrWhiteSpace(OAuthCallbackPath) ? "/api/conversaciones/mercadolibre/oauth/callback" : OAuthCallbackPath.Trim();
        if (!path.StartsWith('/'))
            path = "/" + path;

        return string.IsNullOrWhiteSpace(baseUrl) ? path : $"{baseUrl}{path}";
    }
}

/// <summary>
/// Chat embebible en sitios externos (canal WEBCHAT). Se persiste en TA_CONFIGURACION (claves
/// CONV_WEBCHAT_*). La clave pública del sitio vive en AlfaCentral.dbo.bases.WebChatSiteKey en modo
/// SaaS; en instalaciones de una sola base se guarda acá, en <see cref="SiteKey"/>.
/// </summary>
public sealed class ConversacionWebChatConfigDto
{
    public const string DefaultColor = "#0ea5e9";
    public const string DefaultTitulo = "¿Te ayudamos?";
    public const string DefaultMensajeBienvenida = "¡Hola! Escribinos tu consulta y te respondemos enseguida.";

    public bool Activo { get; set; }

    /// <summary>Dominios desde los que se acepta el widget, separados por coma. Vacío = cualquiera.</summary>
    public string DominiosPermitidos { get; set; } = string.Empty;

    public string MensajeBienvenida { get; set; } = DefaultMensajeBienvenida;
    public string Titulo { get; set; } = DefaultTitulo;
    public string Color { get; set; } = DefaultColor;

    /// <summary>El visitante puede mandar imágenes (CONV_WEBCHAT_IMAGENES; sin valor = sí).</summary>
    public bool PermiteImagenes { get; set; } = true;

    /// <summary>El visitante puede mandar notas de voz (CONV_WEBCHAT_AUDIOS; sin valor = sí).</summary>
    public bool PermiteAudios { get; set; } = true;

    /// <summary>Solo instalaciones no SaaS (CONV_WEBCHAT_SITE_KEY). En SaaS la clave está en la base central.</summary>
    public string SiteKey { get; set; } = string.Empty;

    public string ConfigSource { get; set; } = string.Empty;

    /// <summary>Color validado (#RRGGBB): se inyecta en el CSS del widget dentro del sitio del cliente.</summary>
    public string ColorSeguro
        => System.Text.RegularExpressions.Regex.IsMatch(Color ?? string.Empty, "^#[0-9a-fA-F]{6}$")
            ? Color!
            : DefaultColor;

    public IReadOnlyList<string> GetDominiosPermitidos()
        => (DominiosPermitidos ?? string.Empty)
            .Split([',', ';', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NormalizeHost)
            .Where(host => host.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    /// Sin dominios configurados acepta cualquier origen. Con dominios, exige un header Origin cuyo
    /// host coincida con alguno o sea un subdominio suyo (cliente.com habilita www.cliente.com).
    /// </summary>
    public bool IsOriginAllowed(string? origin)
    {
        var dominios = GetDominiosPermitidos();
        if (dominios.Count == 0)
            return true;

        if (string.IsNullOrWhiteSpace(origin) || !Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri))
            return false;

        var host = uri.Host.ToLowerInvariant();
        return dominios.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));
    }

    private static string NormalizeHost(string value)
    {
        var raw = value.Trim().ToLowerInvariant();
        if (raw.Length == 0)
            return string.Empty;

        if (!raw.Contains("://", StringComparison.Ordinal))
            raw = "https://" + raw;

        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) ? uri.Host : string.Empty;
    }
}

public sealed class ConversacionAlfaKnowledgeConfigDto
{
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string KnowledgeBaseId { get; set; } = string.Empty;
    /// <summary>
    /// Instrucciones curadas de cómo debe actuar/responder el asistente (persona, tono, reglas,
    /// qué escalar). Se anteponen a la sugerencia de respuesta. Editable por el admin.
    /// </summary>
    public string Instrucciones { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 15;
    public string ConfigSource { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(BaseUrl) &&
        !string.IsNullOrWhiteSpace(ApiKey);

    public string FullChatUrl
        => string.IsNullOrWhiteSpace(BaseUrl)
            ? string.Empty
            : BaseUrl.Trim().TrimEnd('/') + "/";
}

/// <summary>
/// Secciones de <see cref="ConversacionAutomatizacionesConfigDto"/> que se pueden guardar por separado.
/// Cada pantalla de Configuración graba solo las claves de su sección, así un guardado no pisa con
/// valores viejos lo que otro usuario cambió en otra sección.
/// </summary>
[Flags]
public enum ConversacionAutomatizacionSeccion
{
    Ninguna = 0,
    Horario = 1,
    Bienvenida = 2,
    Asistente = 4,
    AutoCierre = 8,
    Sla = 16,
    Informe = 32,
    Encuesta = 64,
    Todas = Horario | Bienvenida | Asistente | AutoCierre | Sla | Informe | Encuesta
}

/// <summary>
/// Automatizaciones "Nivel 0" (sin IA, sin aprobación de operador): respuesta fija cuando llega
/// un mensaje de WhatsApp fuera del horario de atención configurado.
/// </summary>
public sealed class ConversacionAutomatizacionesConfigDto
{
    public bool Activo { get; set; }
    public string MensajeFueraHorario { get; set; } = string.Empty;
    public bool Lunes { get; set; } = true;
    public bool Martes { get; set; } = true;
    public bool Miercoles { get; set; } = true;
    public bool Jueves { get; set; } = true;
    public bool Viernes { get; set; } = true;
    public bool Sabado { get; set; }
    public bool Domingo { get; set; }
    public string HoraDesde { get; set; } = "09:00";
    public string HoraHasta { get; set; } = "18:00";

    // Bienvenida al primer contacto (Nivel 0, regla fija). Se manda una sola vez, cuando llega el
    // primer mensaje de una conversación nueva de WhatsApp y todavía no le respondimos nada.
    public bool BienvenidaActivo { get; set; }
    public string BienvenidaMensaje { get; set; } = "¡Hola! Gracias por escribirnos. En un momento te atendemos. 🙂";

    // Nivel 3 - bot autónomo con guardarraíles. Apagado por defecto: responde solo cuando está
    // explícitamente activo y con contexto suficiente; si no, deja la conversación para un humano.
    public bool BotActivo { get; set; }
    /// <summary>El bot solo responde conversaciones sin técnico asignado (si un humano la tomó, calla).</summary>
    public bool BotSoloSinAsignar { get; set; } = true;
    /// <summary>Palabras (separadas por coma) en el mensaje del cliente que fuerzan escalar a un humano.</summary>
    public string BotPalabrasEscalado { get; set; } = "humano, persona, reclamo, operador, hablar con alguien";
    /// <summary>Tope de respuestas automáticas por conversación antes de escalar (evita loops).</summary>
    public int BotMaxRespuestas { get; set; } = 5;

    /// <summary>El bot solo responde fuera del horario de atención configurado (Automatizaciones); dentro
    /// del horario calla y lo dejan para un agente humano.</summary>
    public bool BotSoloFueraHorario { get; set; }

    /// <summary>Minutos de espera desde que llega el mensaje antes de que el bot responda, para darle
    /// margen a un agente humano a atender primero. 0 = responde de inmediato.</summary>
    public int BotEsperaMinutos { get; set; }

    /// <summary>Segundos que el bot espera a que el cliente termine de escribir: varios mensajes
    /// seguidos ("Buen día" + "Buenas tardes", "no actualizan las cajas" + "2,3y4") se contestan juntos
    /// con una sola respuesta. 0 = contesta cada mensaje apenas llega.</summary>
    public int BotAgruparSegundos { get; set; } = 6;

    /// <summary>Horas que el bot queda callado en una conversación después de que una persona del equipo le
    /// contesta al cliente o se asigna la charla: el caso es suyo. Se corta antes si la conversación se cierra o
    /// si alguien reactiva el asistente. 0 = sólo calla ante el mensaje que ya contestó la persona.</summary>
    public int BotPausaTrasTecnicoHoras { get; set; } = 24;

    /// <summary>Horas hacia atrás que lee el asistente de la charla actual (desde el último cierre). Si nadie
    /// cierra la conversación, evita que mezcle temas viejos. 0 = todo desde el último cierre.</summary>
    public int BotContextoHoras { get; set; } = 48;

    /// <summary>Modelo de OpenAI del asistente (CONV_ASISTENTE_MODELO). Vacío = el Estándar
    /// (<see cref="AsistenteModeloPorDefecto"/>).</summary>
    public string AsistenteModelo { get; set; } = string.Empty;

    /// <summary>
    /// Modelos que se pueden elegir. Cada uno necesita su precio en ALFA_CENTRAL.IA_PRECIO_MODELO
    /// (CentralIaSchema) para que su consumo cuente en el tope de créditos. Precios de lista de OpenAI
    /// (USD por millón de tokens: entrada / entrada en caché / salida) verificados el 26/11/2026 en
    /// https://developers.openai.com/api/docs/pricing. "Veces el anterior" es el costo medido por respuesta
    /// con el bot completo y las mismas 6 charlas para cada modelo (2026-11-26, 20 respuestas por modelo);
    /// el anterior (gpt-4o-mini) gastó 1 crédito por respuesta en el consumo real de ALFANET de noviembre.
    /// Se probaron también gpt-4.1-mini, gpt-4.1, gpt-5-nano, gpt-5-mini, gpt-5.4-nano y gpt-5.6-luna: más
    /// caros, más largos o con fallas (ver docs/modulos/conversaciones.md).
    /// </summary>
    // gpt-4o-mini (el modelo hasta noviembre de 2026) quedó fuera de la lista: es peor y más caro que el
    // Estándar. Su precio sigue en la central porque lo usan otras funciones de IA.
    public static readonly IReadOnlyList<AsistenteModeloOpcion> AsistenteModelosDisponibles =
    [
        new("gpt-6-luna", "Estándar", 0.10m, 0.01m, 0.50m, 0.4m,
            "Interpreta el contexto de la conversación y resuelve la mayoría de las consultas de atención y soporte."),
        new("gpt-6.1-terra", "Avanzado", 1.00m, 0.05m, 5.00m, 3.3m,
            "Mayor capacidad de análisis, para conversaciones extensas o consultas de mayor complejidad.")
    ];

    /// <summary>El modelo del asistente cuando la base no eligió ninguno (el Estándar).</summary>
    public const string AsistenteModeloPorDefecto = "gpt-6-luna";

    /// <summary>El modelo que usa el asistente: el elegido o, si no hay, el Estándar.</summary>
    public string AsistenteModeloEfectivo
        => string.IsNullOrWhiteSpace(AsistenteModelo) ? AsistenteModeloPorDefecto : AsistenteModelo.Trim();

    /// <summary>Lo que gastó, en promedio, una respuesta del asistente con el modelo anterior (créditos).</summary>
    public const decimal CreditosPorRespuestaEconomico = 1.0m;

    /// <summary>Cuándo el bot abre un ticket al derivar (texto para la IA). Vacío = criterio por defecto
    /// (ConversacionAsistenteService.CriterioTicketPorDefecto): sólo trabajo a fondo.</summary>
    public string BotTicketCriterio { get; set; } = string.Empty;

    /// <summary>
    /// Canales en los que responde el bot (CONV_BOT_CANALES). Sin configurar = todos, para que una base
    /// que ya tenía el bot activo siga igual. Ej: activo en Chat web e Instagram, apagado en WhatsApp.
    /// </summary>
    public List<string> BotCanales { get; set; } = [.. BotCanalesDisponibles.Select(x => x.Codigo)];

    /// <summary>Si el bot no encuentra respuesta (deriva), genera un ticket vinculado a la conversación.</summary>
    public bool BotGeneraTicket { get; set; } = true;
    /// <summary>Etiqueta que lleva cada ticket que crea el asistente, para filtrarlos en Tickets (CONV_BOT_TICKET_ETIQUETA; vacía = "Bot").</summary>
    public string BotTicketEtiqueta { get; set; } = "Bot";

    /// <summary>Solo Chat web: el bot le pide al visitante su WhatsApp y la razón social para saber quién escribe.</summary>
    public bool BotWebPideDatos { get; set; } = true;

    public static IReadOnlyList<(string Codigo, string Nombre)> BotCanalesDisponibles { get; } =
    [
        ("WHATSAPP", "WhatsApp"),
        ("INSTAGRAM", "Instagram"),
        ("FACEBOOK", "Facebook Messenger"),
        ("MERCADOLIBRE", "Mercado Libre"),
        ("WEBCHAT", "Chat del sitio web")
    ];

    public bool BotRespondeEnCanal(string? canal)
        => !string.IsNullOrWhiteSpace(canal)
           && BotCanales.Any(x => string.Equals(x, canal.Trim(), StringComparison.OrdinalIgnoreCase));

    // Auto-cierre por inactividad. Cierra conversaciones donde estamos esperando al cliente
    // (último mensaje nuestro) y no responde. Manda un aviso previo antes de cerrar. Apagado por
    // defecto. Aplica a todos los canales; el aviso/cierre solo se envían si el canal lo permite.
    public bool AutoCierreActivo { get; set; }
    /// <summary>Horas de inactividad (esperando al cliente) para mandar el aviso previo. 23 deja
    /// la ventana de 24h de WhatsApp todavía abierta para poder escribirle.</summary>
    public int AutoCierreHorasAviso { get; set; } = 23;
    /// <summary>Horas tras el aviso, sin respuesta del cliente, para cerrar la conversación.</summary>
    public int AutoCierreHorasCierre { get; set; } = 24;
    public string AutoCierreMensajeAviso { get; set; } = "¿Seguís ahí? Si no tenemos novedades, vamos a cerrar esta conversación. Escribinos cuando quieras. 🙂";
    /// <summary>Mensaje al cerrar (opcional; vacío = cierra sin mensaje).</summary>
    public string AutoCierreMensajeCierre { get; set; } = "Cerramos esta conversación por inactividad. Cuando lo necesites, escribinos de nuevo. ¡Gracias!";

    // Seguimientos / SLA. Cuando el cliente está esperando respuesta (último mensaje entrante) hace
    // más de X horas, deja una nota interna de recordatorio; si sigue sin respuesta hace Y horas y
    // estaba asignada, la desasigna para que otro la tome. No manda nada al cliente (todos los canales).
    public bool SlaActivo { get; set; }
    public int SlaHorasRecordatorio { get; set; } = 2;
    public int SlaHorasReasignar { get; set; } = 4;

    /// <summary>Encuesta de satisfacción al cerrar una conversación de WhatsApp (API de Meta) (2026-10-19).</summary>
    public bool EncuestaActiva { get; set; }

    public string EncuestaPregunta { get; set; } = ConversacionEncuestaTextos.PreguntaPorDefecto;

    /// <summary>Días mínimos antes de volver a mandarle la encuesta al mismo cliente; 0 = en cada cierre (2026-10-22).</summary>
    public int EncuestaDiasEntre { get; set; } = EncuestaDiasEntrePorDefecto;

    public const int EncuestaDiasEntrePorDefecto = 7;
    public const int EncuestaDiasEntreMaximo = 365;

    public static int NormalizarEncuestaDiasEntre(int dias)
        => Math.Clamp(dias, 0, EncuestaDiasEntreMaximo);

    // Bot de Conversaciones (cerebro del bot). Se persiste en dbo.CONV_ASISTENTE (texto largo).
    /// <summary>Comportamiento / persona / instrucciones del asistente (system prompt).</summary>
    public string AsistenteComportamiento { get; set; } = string.Empty;

    /// <summary>Información del negocio pegada: fuente de verdad que se inyecta en cada respuesta.</summary>
    public string AsistenteInformacion { get; set; } = string.Empty;

    /// <summary>SOLO_INFO | GENERAL | GENERAL_AVISA (qué hace cuando la info no alcanza).</summary>
    public string AsistentePolitica { get; set; } = "GENERAL_AVISA";

    /// <summary>Fuera de horario, que atienda el asistente IA (en vez del mensaje fijo).</summary>
    public bool AsistenteFueraHorario { get; set; }

    /// <summary>Palabras que marcan urgencia (se atienden en cualquier horario): sube prioridad y avisa a técnicos configurados.</summary>
    public string AsistenteUrgenciaPalabras { get; set; } = string.Empty;

    /// <summary>Template Meta usado para alertar a técnicos cuando el bot detecta urgencia.</summary>
    public string AsistenteUrgenciaTemplate { get; set; } = "cliente_consultando_urgencia";

    /// <summary>Ids de técnicos vigentes que reciben alertas de urgencia por WhatsApp.</summary>
    public List<string> AsistenteUrgenciaTecnicos { get; set; } = [];

    /// <summary>Usar AlfaKnowledge (documentos/archivos) como fuente adicional para responder.</summary>
    public bool AsistenteUsaKnowledge { get; set; } = true;

    // Herramientas del asistente (tool-calling): qué datos reales puede consultar en vivo, además
    // del texto pegado. Cada una se ofrece al modelo solo si está activa Y aplica al tipo de cuenta
    // (Cliente/Proveedor) vinculada a la conversación -- ver ConversacionAsistenteHerramientasService.
    /// <summary>Puede consultar precio real de artículos (lista de precios del cliente si hay uno vinculado).</summary>
    public bool AsistenteHerramientaPrecios { get; set; }
    /// <summary>Puede consultar saldo de cuenta corriente (total/detalle) cuando la conversación está vinculada a un Cliente.</summary>
    public bool AsistenteHerramientaSaldoCliente { get; set; }
    /// <summary>Puede consultar saldo de cuenta corriente (total/detalle) cuando la conversación está vinculada a un Proveedor.</summary>
    public bool AsistenteHerramientaSaldoProveedor { get; set; }
    /// <summary>Puede consultar estado de Notas de Pedido (TC='NP') del cliente vinculado.</summary>
    public bool AsistenteHerramientaPedidos { get; set; }
    /// <summary>Puede ofrecer el link al portal de autogestión (hoy solo existe para Cliente).</summary>
    public bool AsistenteHerramientaPortalLink { get; set; }
    public bool AsistenteAutogestionPortal { get; set; }
    /// <summary>Transcribe los audios entrantes con IA y responde como si fueran texto (tiene costo por minuto).</summary>
    public bool AsistenteTranscribeAudios { get; set; }
    /// <summary>Mira las imágenes que manda el cliente (fotos, capturas de errores) y responde con lo que ve.</summary>
    public bool AsistenteLeeImagenes { get; set; }
    /// <summary>El link al Portal Cliente entra directo a la cuenta (un solo uso, vence en 60 minutos).</summary>
    public bool AsistentePortalAccesoDirecto { get; set; }
    /// <summary>Arma Notas de Pedido desde el chat con artículos del catálogo web; se graban solo si el cliente confirma.</summary>
    public bool AsistenteHerramientaTomarPedidos { get; set; }
    /// <summary>
    /// Da de alta como Cliente a quien escribe sin cuenta vinculada (nombre, DNI y dirección pedidos por chat),
    /// se graba solo si el contacto confirma. Si parece un cliente existente no crea otro: lo vincula o deriva.
    /// </summary>
    public bool AsistenteHerramientaAltaClientes { get; set; }
    /// <summary>Sin cuenta vinculada, reconoce al Cliente cuyo teléfono cargado coincide con el del chat (uno solo).</summary>
    public bool AsistenteIdentificaPorTelefono { get; set; }
    /// <summary>Antes de dar datos privados (saldo, pedidos, portal, pedido nuevo) pregunta una sola vez por teléfono si escribe por la cuenta vinculada.</summary>
    public bool AsistenteConfirmaIdentidad { get; set; } = true;
    /// <summary>
    /// Permite que el bot informe precios a consumidores finales/leads usando la fuente real de
    /// AlfaCore (CUENTACONSUMIDORFINAL/lista/clase). Default seguro: false.
    /// </summary>
    public bool CatalogoMuestraPrecioConsumidor { get; set; }

    /// <summary>
    /// Tono/persona que usa la IA al redactar el resumen mensual por cliente (Informes). Solo define
    /// el estilo: el formato (viñetas, tope de palabras, no inventar, sin saludo/firma) queda fijo en
    /// código. Si está vacío, se usa <see cref="DefaultInformeInstrucciones"/>.
    /// </summary>
    public string InformeInstrucciones { get; set; } = DefaultInformeInstrucciones;

    public const string DefaultInformeInstrucciones =
        "Sos parte del equipo de soporte técnico de software y le escribís al cliente un resumen de la " +
        "atención que le dimos durante el mes. El objetivo es poner en valor nuestro trabajo: dejá claro " +
        "todo lo que hicimos por él y cómo lo ayudamos, resaltando lo resuelto y la dedicación del equipo " +
        "(sin exagerar ni inventar). Tono profesional, cercano y positivo, en español rioplatense: tratalo " +
        "de \"vos\" y escribí en primera persona del plural (trabajamos, resolvimos, quedamos). Mostrate " +
        "servicial y dejá la puerta abierta a seguir ayudándolo.";

    public string ConfigSource { get; set; } = string.Empty;

    public bool IsConfigured => Activo && !string.IsNullOrWhiteSpace(MensajeFueraHorario);
    public bool BotIsConfigured => BotActivo;
}

/// <summary>
/// Qué código de dbo.TA_CLASIFICACIONES cuenta como prioridad 1 (más importante), 2 o 3 para
/// ordenar la cola de espera. Un cliente sin clasificación, o con una que no está en ninguna de
/// las 3, cae en "el resto" (prioridad 4, la más baja). Se guarda en dbo.TA_CONFIGURACION con las
/// claves CLASIFICA1/2/3 — las mismas, sin prefijo, que ya usa Desktop, no son propias de este
/// módulo.
/// </summary>
public sealed record ConversacionClasificacionOptionDto(string Codigo, string Descripcion);

public sealed class ConversacionPrioridadConfigDto
{
    public string Clasifica1 { get; set; } = string.Empty;
    public string Clasifica2 { get; set; } = string.Empty;
    public string Clasifica3 { get; set; } = string.Empty;
}

/// <summary>
/// Un número de WhatsApp Business (Phone Number ID de Meta) con los usuarios del sistema
/// vinculados a él. Una conversación queda fijada a uno de estos números apenas se crea (por la
/// ventana de 24 h de Meta, que es por par número-cliente) y no vuelve a cambiar. Un usuario
/// normal solo ve/responde conversaciones de los números donde está vinculado; un administrador
/// de Conversaciones (dbo.CONV_ADMINISTRADORES) ve y responde por cualquiera.
/// </summary>
public sealed class ConversacionWhatsAppNumeroDto
{
    public int IdNumero { get; set; }
    public string PhoneNumberId { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public bool Activo { get; set; } = true;
    /// <summary>
    /// Id técnico del Business/Portfolio de Meta dueño de este número (viene de Embedded Signup, ver
    /// AuthorizedPhoneForImport.MetaBusinessId). Vacío para números sin ese origen (p. ej. agregados por
    /// Phone Number ID manualmente). Nunca se muestra al cliente -- sólo sirve para resolver el NOMBRE
    /// del portfolio (WhatsAppConnectionCardStatusExtensions/ConversacionesConfiguracion lo resuelven vía
    /// una consulta en lote, nunca un GET a Meta) y para la sección "Información técnica" de soporte.
    /// </summary>
    public string MetaBusinessId { get; set; } = string.Empty;
    /// <summary>Id técnico de la WABA dueña de este número. Mismo origen y mismo criterio de visibilidad
    /// que <see cref="MetaBusinessId"/> -- nunca al cliente, sólo soporte interno.</summary>
    public string WabaId { get; set; } = string.Empty;
    public string WebSessionMode { get; set; } = ConversacionWhatsAppWebSessionModes.Qr;
    public string WebPhoneNumber { get; set; } = string.Empty;
    public string WebSessionStatus { get; set; } = ConversacionWhatsAppWebSessionStatuses.Disconnected;
    public string WebDisplayName { get; set; } = string.Empty;
    public string WebInstanceName { get; set; } = string.Empty;
    public string WebPairingToken { get; set; } = string.Empty;
    public string WebPairingCode { get; set; } = string.Empty;
    public string WebPairingQrPayload { get; set; } = string.Empty;
    public string WebPairingQrDataUrl { get; set; } = string.Empty;
    public DateTime? WebPairingGeneratedAtUtc { get; set; }
    public DateTime? WebPairingExpiresAtUtc { get; set; }
    public string WebRuntimeState { get; set; } = string.Empty;
    public string WebLastError { get; set; } = string.Empty;
    public int? WebWorkerProcessId { get; set; }
    public DateTime? WebRuntimeUpdatedAtUtc { get; set; }
    public List<string> Usuarios { get; set; } = [];

    public bool IsWebSessionReady =>
        string.Equals(WebSessionStatus, ConversacionWhatsAppWebSessionStatuses.Connected, StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(WebInstanceName);

    /// <summary>Número conectado con Meta (no por QR). Los QR sin terminar guardan "WEBPENDING-..." como id.</summary>
    public bool EsDeMeta =>
        !string.IsNullOrWhiteSpace(PhoneNumberId)
        && !PhoneNumberId.Trim().StartsWith("WEBPENDING-", StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrWhiteSpace(WebInstanceName);

    /// <summary>Único criterio para ofrecer plantillas: el mismo que usa la lista de Canales.</summary>
    public bool OfrecePlantillas => Activo && EsDeMeta;

    /// <summary>Se puede escribir desde este WhatsApp. Uno dado de baja (Activo = false) nunca, aunque le quede sesión.</summary>
    public bool PuedeEnviar => Activo && (EsDeMeta || IsWebSessionReady);

    public bool HasWebPairingQr =>
        !string.IsNullOrWhiteSpace(WebPairingQrDataUrl) &&
        WebPairingExpiresAtUtc.HasValue;

    public bool HasWebPairingCode =>
        !string.IsNullOrWhiteSpace(WebPairingCode) &&
        WebPairingExpiresAtUtc.HasValue;
}

public sealed class ConversacionAlfaKnowledgeConnectionTestResultDto
{
    public bool Success { get; set; }
    public int StatusCode { get; set; }
    public string Service { get; set; } = string.Empty;
    public string Database { get; set; } = string.Empty;
    public string DataSource { get; set; } = string.Empty;
    public string KnowledgeBase { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
/// <summary>
/// Regla del motor de palabras clave de Conversaciones. Vigila los mensajes entrantes
/// de cualquier canal y, si coincide una palabra clave, aplica sus acciones (responder,
/// derivar a un técnico, fijar prioridad). Ver CONV_REGLAS.
/// </summary>
public sealed class ConversacionReglaDto
{
    public int IdRegla { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public bool Activa { get; set; } = true;
    public int Orden { get; set; } = 100;

    /// <summary>CONTIENE | IGUAL | EMPIEZA.</summary>
    public string TipoCoincidencia { get; set; } = "CONTIENE";

    /// <summary>Palabras/frases separadas por coma o salto de línea (coincide con cualquiera).</summary>
    public string Palabras { get; set; } = string.Empty;

    /// <summary>'' = todos los canales; o WHATSAPP/INSTAGRAM/FACEBOOK/MERCADOLIBRE.</summary>
    public string Canal { get; set; } = string.Empty;

    /// <summary>Solo actúa si la conversación no tiene un técnico asignado.</summary>
    public bool SoloSinAsignar { get; set; } = true;

    public string RespuestaTexto { get; set; } = string.Empty;

    /// <summary>IdTecnico a asignar (derivar); vacío = no deriva.</summary>
    public string AsignarTecnico { get; set; } = string.Empty;

    /// <summary>BAJA | MEDIA | ALTA | URGENTE; vacío = no cambia la prioridad.</summary>
    public string Prioridad { get; set; } = string.Empty;

    /// <summary>Si coincide, detiene el resto de reglas y las auto-respuestas (bienvenida/bot).</summary>
    public bool Detener { get; set; } = true;

    /// <summary>SIEMPRE | DENTRO | FUERA del horario configurado en Automatizaciones.</summary>
    public string Horario { get; set; } = "SIEMPRE";

    /// <summary>La regla solo dispara en el primer mensaje entrante de la conversación.</summary>
    public bool SoloPrimerContacto { get; set; }
}

/// <summary>Un modelo de OpenAI que se puede elegir para el asistente, con su precio de lista (USD por millón de tokens).</summary>
public sealed record AsistenteModeloOpcion(string Codigo, string Nombre, decimal UsdEntrada, decimal UsdEntradaCache, decimal UsdSalida,
    decimal VecesElEconomico, string Descripcion)
{
    /// <summary>Créditos aproximados por respuesta del asistente.</summary>
    public decimal CreditosPorRespuesta => Math.Round(ConversacionAutomatizacionesConfigDto.CreditosPorRespuestaEconomico * VecesElEconomico, 1);

    /// <summary>Consumo para mostrar: "Aprox. 0,4 créditos por respuesta".</summary>
    public string ConsumoTexto => $"Aprox. {CreditosPorRespuesta.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("es-AR"))} crédito{(CreditosPorRespuesta == 1 ? string.Empty : "s")} por respuesta";
}
