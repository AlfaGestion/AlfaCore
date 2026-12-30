using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Dónde se guarda un permiso de acción.</summary>
public enum PermisoWebAlmacen
{
    /// <summary>dbo.ALFACORE_TAREAS_WEB, como cualquier opción del menú.</summary>
    Tareas,

    /// <summary>dbo.ALFACORE_PERMISOS_WEB_EXPLICITOS: no cuenta como restricción del menú.</summary>
    Explicitos,

    /// <summary>dbo.CONV_ADMINISTRADORES: quién ve y responde por todos los números (la usa la bandeja).</summary>
    ConversacionesVerTodos
}

/// <summary>
/// Permiso que no es una pantalla del menú sino una parte de un módulo (por ejemplo "Configurar
/// Conversaciones"). Se muestra en Autorización de tareas y en Perfiles debajo de su módulo.
/// </summary>
/// <param name="Explicito">
/// true = solo lo tiene quien lo tenga tildado: no se da por "sin permisos cargados = ve todo" y tampoco
/// convierte al usuario en "restringido" (no le esconde el resto del menú).
/// </param>
/// <param name="PorDefectoAdministrador">
/// true = los usuarios con TA_USUARIOS.Administrador lo tienen sin necesidad de tildarlo; si se les destilda
/// queda grabada la negación (<see cref="PermisosWebCatalogo.SufijoDenegado"/>). Solo para permisos explícitos.
/// </param>
public sealed record PermisoWebAccion(
    string Clave,
    string PadreClave,
    string Nombre,
    string Descripcion,
    bool Explicito,
    PermisoWebAlmacen Almacen,
    bool PorDefectoAdministrador = false);

/// <summary>
/// Catálogo único de permisos de acción (2026-11-18). Las filas de dbo.ALFACORE_MENU_WEB las crea el
/// script 2026-11-18-001; acá se define qué significa cada una. Para sumar uno nuevo: agregarlo acá y
/// en un script de actualización (fila en ALFACORE_MENU_WEB sin RutaWeb, con PadreClave del módulo).
/// </summary>
public static class PermisosWebCatalogo
{
    public const string Conversaciones = "D010185-WEB-CONVERSACIONES";
    public const string ConversacionesPlantillas = "D010185-WEB-CONV-PLANTILLAS";
    public const string ConversacionesConfigurar = "D010185-WEB-CONV-CONFIG";
    public const string ConversacionesVerTodos = "D010185-WEB-CONV-TODOS";
    public const string ConversacionesRespuestas = "D010185-WEB-CONV-RESPUESTAS";

    /// <summary>Seguridad &gt; Perfiles de permisos.</summary>
    public const string PerfilesMenu = "D015-WEB-PERFILES";

    /// <summary>Habilita Alfa GO para el usuario.</summary>
    public const string AlfaGo = "D015-WEB-ALFAGO";

    /// <summary>Seguridad &gt; Accesos a Conversaciones (quién ve todos los números y quién atiende cada número).</summary>
    public const string AccesosConversacionesMenu = "D015-WEB-ACCESOS-CONV";

    public const string PuntoVentaComprobanteFactura = PuntoVentaComprobantePermissionKeys.Factura;
    public const string PuntoVentaComprobanteProforma = PuntoVentaComprobantePermissionKeys.Proforma;
    public const string PuntoVentaComprobanteNotaPedido = PuntoVentaComprobantePermissionKeys.NotaPedido;
    public const string PuntoVentaComprobanteRemito = PuntoVentaComprobantePermissionKeys.Remito;
    public const string PuntoVentaComprobantes = "D6054-COMPROBANTES";
    public const string PuntoVentaBotonera = "D6054-WEB-BOTONERA";
    public const string ArticulosEtiquetas = "D010115-WEB-ETIQUETAS";
    public const string ArticulosEtiquetasConfigurar = "D010115-WEB-ETIQUETAS-CONFIG";

    /// <summary>Tickets &gt; Asistencia remota: ver y copiar las claves de los equipos de los clientes.</summary>
    public const string AsistenciaRemotaClaves = "D010185-WEB-ASISREM-CLAVES";

    /// <summary>Tickets &gt; Asistencia remota: pasar al almacén cifrado las claves cargadas desde la Mesa de Ayuda VB6.</summary>
    public const string AsistenciaRemotaCifrar = "D010185-WEB-ASISREM-ADMIN";

    /// <summary>Franja "Hoy" del Inicio: ventas, cobranzas, efectivo en caja y artículos para reponer.</summary>
    public const string ResumenDelDia = "DTABLEROS-WEB-RESUMEN-DIA";

    /// <summary>Se agrega a la clave para recordar que a un administrador se le sacó un permiso que tiene por defecto.</summary>
    public const string SufijoDenegado = "-NO";

    public static IReadOnlyList<PermisoWebAccion> Acciones { get; } =
    [
        new(ResumenDelDia, "DTABLEROS", "Ver resumen del día",
            "Muestra en el Inicio lo vendido y cobrado hoy, el efectivo en caja y los artículos para reponer. Los administradores lo tienen por defecto.",
            Explicito: true, PermisoWebAlmacen.Explicitos, PorDefectoAdministrador: true),
        new(PuntoVentaBotonera, "D6054", "Editar botonera táctil",
            "Permite mover, cambiar y copiar los botones de rubros y artículos del Punto de Venta. Se da solo si se tilda (o si el usuario es administrador del sistema).",
            Explicito: true, PermisoWebAlmacen.Explicitos),
        new(ArticulosEtiquetasConfigurar, ArticulosEtiquetas, "Configurar modelos de etiquetas",
            "Permite modificar y guardar los modelos de etiquetas de artículos y góndolas de la empresa.",
            Explicito: true, PermisoWebAlmacen.Explicitos),
        new(ConsultasIaClaves.Configurar, ConsultasIaClaves.Modulo, "Configurar Asistente IA",
            "Quién puede usar el Asistente IA, qué ve cada uno y su tope de créditos. Se da solo si se tilda (o si el usuario es administrador del sistema).",
            Explicito: true, PermisoWebAlmacen.Explicitos),
        new(AsistenciaRemotaClaves, "D010185-WEB-TICKETS-ASISREM", "Ver claves de asistencia remota",
            "Ver y copiar las claves de los equipos de los clientes en Tickets → Asistencia remota. Cada vez que se ve o copia una clave queda registrado.",
            Explicito: false, PermisoWebAlmacen.Tareas),
        new(AsistenciaRemotaCifrar, "D010185-WEB-TICKETS-ASISREM", "Cifrar claves de asistencia remota",
            "Pasar al almacén cifrado las claves ya cargadas desde la Mesa de Ayuda. Se da solo si se tilda (o si el usuario es administrador del sistema).",
            Explicito: true, PermisoWebAlmacen.Explicitos),
        new(ConversacionesPlantillas, Conversaciones, "Plantillas de WhatsApp",
            "Crear, editar y mandar a aprobar plantillas de WhatsApp.",
            Explicito: false, PermisoWebAlmacen.Tareas),
        new(ConversacionesRespuestas, Conversaciones, "Respuestas rápidas",
            "Crear y editar las respuestas rápidas del chat (se usan escribiendo ::), sin poder cambiar el resto de la configuración.",
            Explicito: false, PermisoWebAlmacen.Tareas),
        new(ConversacionesConfigurar, Conversaciones, "Configurar Conversaciones",
            "Canales, números, asistente IA y reglas. Se da solo si se tilda (o si el usuario es administrador del sistema).",
            Explicito: true, PermisoWebAlmacen.Explicitos),
        new(ConversacionesVerTodos, Conversaciones, "Ver todos los números",
            "Ver y responder las conversaciones de todos los números de WhatsApp. Se da solo si se tilda.",
            Explicito: true, PermisoWebAlmacen.ConversacionesVerTodos),
        new(AlfaGo, "D0150", "Habilitar Alfa GO",
            "Permite que el usuario utilice Alfa GO. Se da solo si se tilda.",
            Explicito: true, PermisoWebAlmacen.Explicitos),
        new(PuntoVentaComprobanteFactura, PuntoVentaComprobantes, "FC · Factura",
            "Habilita Factura (electrónica o manual) en el Punto de Venta y en la Carga de comprobantes.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobanteProforma, PuntoVentaComprobantes, "FP · Factura proforma",
            "Habilita Factura proforma en el Punto de Venta.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobanteNotaPedido, PuntoVentaComprobantes, "NP · Nota de pedido",
            "Habilita Nota de pedido en el Punto de Venta.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobanteRemito, PuntoVentaComprobantes, "RM · Remito interno",
            "Habilita Remito interno en el Punto de Venta.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobantePermissionKeys.NotaCredito, PuntoVentaComprobantes, "NC · Nota de crédito",
            "Habilita Nota de crédito en el Punto de Venta y en la Carga de comprobantes.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobantePermissionKeys.NotaCreditoProforma, PuntoVentaComprobantes, "NCFP · Nota de crédito proforma",
            "Habilita Nota de crédito proforma en el Punto de Venta y en la Carga de comprobantes.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobantePermissionKeys.NotaDebito, PuntoVentaComprobantes, "ND · Nota de débito",
            "Habilita Nota de débito en la Carga de comprobantes.", false, PermisoWebAlmacen.Tareas),
        new(PuntoVentaComprobantePermissionKeys.Presupuesto, PuntoVentaComprobantes, "PR · Presupuesto",
            "Habilita Presupuesto en la Carga de comprobantes.", false, PermisoWebAlmacen.Tareas),
        .. VentasAnulacionReglas.TiposSoportados.Select(tc => new PermisoWebAccion(
            VentasAnulacionReglas.ClavePermiso(tc), VentasAnulacionReglas.MenuKey, VentasAnulacionNombre(tc),
            $"Permite anular comprobantes {tc} en Ventas → Anulación de comprobantes.", false, PermisoWebAlmacen.Tareas)),
        .. ComprasAnulacionReglas.TiposSoportados.Select(tc => new PermisoWebAccion(
            ComprasAnulacionReglas.ClavePermiso(tc), ComprasAnulacionReglas.MenuKey, ComprasAnulacionNombre(tc),
            $"Permite anular comprobantes {tc} en Compras → Anulación de comprobantes.", false, PermisoWebAlmacen.Tareas))
    ];

    private static string ComprasAnulacionNombre(string tc) => tc switch
    {
        "FCC" => "FCC · Anular facturas de compra",
        "NCC" => "NCC · Anular notas de crédito",
        "NDC" => "NDC · Anular notas de débito",
        "RMC" => "RMC · Anular remitos de compra",
        "RC" => "RC · Anular recibos de proveedores",
        "PG" => "PG · Anular pagos",
        _ => $"{tc} · Anular"
    };

    private static string VentasAnulacionNombre(string tc) => tc switch
    {
        "FC" => "FC · Anular facturas",
        "NC" => "NC · Anular notas de crédito",
        "ND" => "ND · Anular notas de débito",
        "RM" => "RM · Anular remitos",
        "CB" => "CB · Anular cobranzas",
        "CBCT" => "CBCT · Anular cobranzas contado",
        _ => $"{tc} · Anular"
    };

    private static readonly Dictionary<string, PermisoWebAccion> PorClave =
        Acciones.ToDictionary(a => a.Clave, StringComparer.OrdinalIgnoreCase);

    public static PermisoWebAccion? Buscar(string? clave)
        => clave is not null && PorClave.TryGetValue(clave.Trim(), out var accion) ? accion : null;

    public static bool EsAccion(string? clave) => Buscar(clave) is not null;

    public static bool EsExplicito(string? clave) => Buscar(clave)?.Explicito == true;

    /// <summary>Dónde se guarda la clave: las que no son acciones del catálogo van a ALFACORE_TAREAS_WEB.</summary>
    public static PermisoWebAlmacen AlmacenDe(string? clave) => Buscar(clave)?.Almacen ?? PermisoWebAlmacen.Tareas;
}
