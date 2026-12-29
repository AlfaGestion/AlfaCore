namespace AlfaCore.Models;

/// <summary>
/// Definición tipada de una variable de plantilla de WhatsApp seleccionable desde
/// "Insertar variable" en el editor de plantillas (BODY únicamente).
/// </summary>
/// <param name="Key">
/// Key estable persistida en <c>dbo.CONV_PLANTILLAS_VARIABLES.VariableKey</c>. Nunca cambia una vez
/// publicada: es lo que vincula una posición <c>{{N}}</c> del cuerpo con su significado.
/// </param>
/// <param name="Label">Etiqueta corta mostrada en el selector y debajo del cuerpo.</param>
/// <param name="Description">
/// Descripción corta (una línea) visible en el selector de variables, debajo del Label.
/// </param>
/// <param name="Group">Agrupador visual del selector (Contacto, Cobranza, Tareas, Evento del Calendario).</param>
/// <param name="RequiredContext">
/// Texto secundario que explica qué contexto hace falta para resolver la variable (ej: "Requiere una
/// tarea asociada"). Null cuando no hace falta contexto adicional más allá de la conversación activa.
/// </param>
/// <param name="CanResolveAutomaticallyInManualSend">
/// true si la variable se puede insertar en el editor. Las de Tareas, Evento del Calendario y Cierre de
/// caja se completan solas desde su módulo (que manda los valores por VariableKey); en el envío manual
/// desde Conversaciones no hay de dónde sacarlas y se piden a mano.
/// </param>
/// <param name="Detail">
/// Nota técnica opcional (fallback, configuración, etc.) que no entra en la línea de Description para
/// no alargarla. Se muestra, cuando existe, como texto terciario más chico debajo de Description en el
/// selector -- nunca reemplaza a Description ni a RequiredContext.
/// </param>
public sealed record WhatsAppTemplateVariableDefinition(
    string Key,
    string Label,
    string Description,
    string Group,
    string? RequiredContext,
    bool CanResolveAutomaticallyInManualSend,
    string? Detail = null);

/// <summary>
/// Catálogo centralizado y tipado de variables de plantillas de WhatsApp. Única fuente de verdad de
/// las VariableKey válidas para <c>dbo.CONV_PLANTILLAS_VARIABLES</c>; no debe duplicarse en Razor ni
/// en servicios. Solo incluye variables con un resolver real confirmado (nunca variables cosméticas
/// sin fuente de datos). Facturación: solo factura.detalle, que aporta Ver comprobantes → Compartir.
/// </summary>
public static class WhatsAppTemplateVariableCatalog
{
    public const string ContactName = "contact.name";
    public const string ContactPhone = "contact.phone";
    public const string ContactEmail = "contact.email";
    public const string ClienteNombre = "cliente.nombre";
    public const string ClienteCodigo = "cliente.codigo";
    public const string FechaHoy = "fecha.hoy";
    public const string FechaAyer = "fecha.ayer";
    public const string HoraActual = "hora.actual";
    public const string MesActual = "fecha.mes";
    public const string AnioActual = "fecha.anio";
    public const string CierreFecha = "cierre.fecha";
    public const string CierreCaja = "cierre.caja";
    public const string CobranzaDetalleDeuda = "cobranza.detalleDeuda";
    public const string PagoFormaPago = "pago.formaPago";
    public const string TareaTitulo = "tarea.titulo";
    public const string TareaTecnicoAsignado = "tarea.tecnicoAsignado";
    public const string TareaAutorAccion = "tarea.autorAccion";
    public const string TareaFechaHoraRegistro = "tarea.fechaHoraRegistro";
    public const string GuardiaTecnico = "guardia.tecnico";
    public const string GuardiaInicio = "guardia.inicio";
    public const string GuardiaFin = "guardia.fin";
    public const string CapacitacionTecnico = "capacitacion.tecnico";
    public const string CapacitacionCliente = "capacitacion.cliente";
    public const string CapacitacionTipo = "capacitacion.tipo";
    public const string CapacitacionFechaHora = "capacitacion.fechaHora";
    public const string FacturaDetalle = "factura.detalle";
    public const string TicketNumero = "ticket.numero";
    public const string InformeTitulo = "informe.titulo";
    public const string InformeLink = "informe.link";

    public const string GroupContacto = "Contacto";
    public const string GroupCliente = "Cliente";
    public const string GroupFecha = "Fecha y hora";
    public const string GroupCierreCaja = "Cierre de caja";
    public const string GroupCobranza = "Cobranza";
    public const string GroupTareas = "Tareas";
    public const string GroupEvento = "Evento del Calendario";
    public const string GroupCapacitacion = "Capacitación online";
    public const string GroupFacturacion = "Facturación";
    public const string GroupTickets = "Tickets";

    /// <summary>Único componente de plantilla soportado por la lógica de negocio actual.</summary>
    public const string ComponenteBody = "BODY";

    public static IReadOnlyList<WhatsAppTemplateVariableDefinition> All { get; } =
    [
        new(ContactName,
            "Nombre del contacto",
            "Nombre visible del contacto de la conversación.",
            GroupContacto,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true,
            Detail: "Si no hay nombre cargado, el saludo sale sin nombre (nunca con el teléfono)."),

        new(ContactPhone,
            "Teléfono del contacto",
            "Número de WhatsApp de la conversación.",
            GroupContacto,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true),

        new(ContactEmail,
            "Email del contacto",
            "Email del contacto vinculado a la conversación.",
            GroupContacto,
            RequiredContext: "Requiere un contacto vinculado con email cargado.",
            CanResolveAutomaticallyInManualSend: true),

        new(ClienteNombre,
            "Nombre del cliente",
            "Razón social del cliente vinculado a la conversación.",
            GroupCliente,
            RequiredContext: "Requiere que la conversación tenga un cliente vinculado.",
            CanResolveAutomaticallyInManualSend: true),

        new(ClienteCodigo,
            "Código de cliente",
            "Código de la cuenta del cliente vinculado.",
            GroupCliente,
            RequiredContext: "Requiere que la conversación tenga un cliente vinculado.",
            CanResolveAutomaticallyInManualSend: true),

        new(FechaHoy,
            "Fecha de hoy",
            "Fecha del día del envío (dd/mm/aaaa).",
            GroupFecha,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true),

        new(FechaAyer,
            "Fecha de ayer",
            "Fecha del día anterior al envío (dd/mm/aaaa).",
            GroupFecha,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true),

        new(HoraActual,
            "Hora actual",
            "Hora del envío (hh:mm).",
            GroupFecha,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true),

        new(MesActual,
            "Mes actual",
            "Mes y año del envío (ej: octubre de 2026).",
            GroupFecha,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true),

        new(AnioActual,
            "Año actual",
            "Año del envío (ej: 2026).",
            GroupFecha,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true),

        new(CobranzaDetalleDeuda,
            "Detalle de deuda",
            "Resumen de saldo y comprobantes pendientes del cliente.",
            GroupCobranza,
            RequiredContext: "Requiere que el contacto tenga un cliente vinculado con cuenta corriente resoluble.",
            CanResolveAutomaticallyInManualSend: true),

        new(PagoFormaPago,
            "Forma de pago",
            "Datos de transferencia o pago configurados para cobranza.",
            GroupCobranza,
            RequiredContext: null,
            CanResolveAutomaticallyInManualSend: true,
            Detail: "Configuración: CONV_COBRANZA_FORMA_PAGO."),

        new(TareaTitulo,
            "Título de la tarea",
            "Título de la tarea asociada al envío.",
            GroupTareas,
            RequiredContext: "Se completa sola en los avisos automáticos de Tareas (asignación y cierre). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(TareaTecnicoAsignado,
            "Técnico asignado",
            "Técnico asignado a la tarea.",
            GroupTareas,
            RequiredContext: "Se completa sola en los avisos automáticos de Tareas (asignación y cierre). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(TareaAutorAccion,
            "Autor de la acción",
            "Usuario que asignó o finalizó la tarea.",
            GroupTareas,
            RequiredContext: "Se completa sola en los avisos automáticos de Tareas (asignación y cierre). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(TareaFechaHoraRegistro,
            "Fecha y hora de registro",
            "Fecha y hora de la asignación o el cierre de la tarea.",
            GroupTareas,
            RequiredContext: "Se completa sola en los avisos automáticos de Tareas (asignación y cierre). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(GuardiaTecnico,
            "Responsable del evento",
            "Técnico o persona a cargo del evento del calendario (guardia, reunión, capacitación...).",
            GroupEvento,
            RequiredContext: "Se completa sola en los recordatorios del Calendario (guardias, reuniones, capacitaciones y otros eventos). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(GuardiaInicio,
            "Inicio del evento",
            "Fecha y hora de inicio del evento del calendario.",
            GroupEvento,
            RequiredContext: "Se completa sola en los recordatorios del Calendario (guardias, reuniones, capacitaciones y otros eventos). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(GuardiaFin,
            "Fin del evento",
            "Fecha y hora de fin del evento del calendario.",
            GroupEvento,
            RequiredContext: "Se completa sola en los recordatorios del Calendario (guardias, reuniones, capacitaciones y otros eventos). Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(CapacitacionTecnico,
            "Técnico de la capacitación",
            "Técnico u operador responsable de la capacitación online.",
            GroupCapacitacion,
            RequiredContext: "Se completa sola cuando un cliente reserva desde el enlace público de Reuniones.",
            CanResolveAutomaticallyInManualSend: true),

        new(CapacitacionCliente,
            "Cliente agendado",
            "Nombre o razón social del cliente que reservó la capacitación.",
            GroupCapacitacion,
            RequiredContext: "Se completa sola cuando un cliente reserva desde el enlace público de Reuniones.",
            CanResolveAutomaticallyInManualSend: true),

        new(CapacitacionTipo,
            "Tipo de capacitación",
            "Tipo elegido por el cliente al confirmar la reserva.",
            GroupCapacitacion,
            RequiredContext: "Se completa sola cuando un cliente reserva desde el enlace público de Reuniones.",
            CanResolveAutomaticallyInManualSend: true),

        new(CapacitacionFechaHora,
            "Fecha y hora de capacitación",
            "Fecha y hora confirmada para la capacitación.",
            GroupCapacitacion,
            RequiredContext: "Se completa sola cuando un cliente reserva desde el enlace público de Reuniones.",
            CanResolveAutomaticallyInManualSend: true),

        // Insertables en el editor (por eso true): se completan solas al enviar desde Cierre de caja
        // (valores de contexto); desde Conversaciones no hay de dónde sacarlas y se piden a mano.
        new(CierreFecha,
            "Fecha del cierre",
            "Fecha operativa del cierre de caja enviado.",
            GroupCierreCaja,
            RequiredContext: "Se completa sola al enviar desde Cierre de caja → WhatsApp.",
            CanResolveAutomaticallyInManualSend: true),

        new(CierreCaja,
            "Caja del cierre",
            "Caja (o \"Todas las cajas\") del cierre enviado.",
            GroupCierreCaja,
            RequiredContext: "Se completa sola al enviar desde Cierre de caja → WhatsApp.",
            CanResolveAutomaticallyInManualSend: true),

        // Se completa sola al compartir desde Ventas → Ver comprobantes → Compartir (WhatsApp).
        new(FacturaDetalle,
            "Detalle del comprobante",
            "Tipo, número, fecha y total del comprobante compartido (ej: FC 0002-00003874 A del 01/12/2026 por $ 1.774.000,00).",
            GroupFacturacion,
            RequiredContext: "Se completa sola al compartir desde Ventas → Ver comprobantes → Compartir. Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        // Se completan solas al enviar un informe desde la ficha del ticket → Informes → WhatsApp.
        new(TicketNumero,
            "Número de ticket",
            "Número del ticket del informe (ej: 193).",
            GroupTickets,
            RequiredContext: "Se completa sola al enviar un informe desde el ticket. Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(InformeTitulo,
            "Título del informe",
            "Título del informe enviado al cliente.",
            GroupTickets,
            RequiredContext: "Se completa sola al enviar un informe desde el ticket. Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),

        new(InformeLink,
            "Link del informe",
            "Dirección pública donde el cliente lee el informe y responde.",
            GroupTickets,
            RequiredContext: "Se completa sola al enviar un informe desde el ticket. Si mandás la plantilla a mano desde Conversaciones, se pide el valor.",
            CanResolveAutomaticallyInManualSend: true),
    ];

    private static readonly Dictionary<string, WhatsAppTemplateVariableDefinition> ByKey =
        All.ToDictionary(x => x.Key, StringComparer.Ordinal);

    public static WhatsAppTemplateVariableDefinition? Find(string? key)
        => !string.IsNullOrWhiteSpace(key) && ByKey.TryGetValue(key.Trim(), out var definition) ? definition : null;

    public static bool IsValidKey(string? key) => Find(key) is not null;

    public static IReadOnlyList<IGrouping<string, WhatsAppTemplateVariableDefinition>> GroupedForSelector()
        => All.GroupBy(x => x.Group).ToList();
}
