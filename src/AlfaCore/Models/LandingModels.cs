namespace AlfaCore.Models;

/// <summary>
/// Copy de una landing pública de módulo (/landing/{codigo}) — a mano por ahora, no sale del
/// catálogo de dbo.Modulos. Cuando haya un backend de landing pages de verdad (tipo Odoo Website),
/// esto se reemplaza por datos editables; mientras tanto vive acá para poder publicar rápido.
/// </summary>
public sealed class LandingContenido
{
    /// <summary>Código del módulo tal cual está en dbo.Modulos — para el día que esto se cruce con el catálogo real.</summary>
    public string Codigo { get; init; } = string.Empty;
    /// <summary>Identificador de URL (/landing/{slug}) — separado de Codigo porque algunos códigos (ej. "POS - PUNTO DE VENTA") no sirven como link.</summary>
    public string Slug { get; init; } = string.Empty;
    public string Nombre { get; init; } = string.Empty;
    public string Icono { get; init; } = string.Empty;
    public string Tagline { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public string MetaDescripcion { get; init; } = string.Empty;
    public decimal Precio { get; init; }
    public IReadOnlyList<string> Dependencias { get; init; } = [];
    public IReadOnlyList<LandingFeature> Features { get; init; } = [];
    /// <summary>Capturas de pantalla del producto real para la galería debajo del hero. Vacío = no se muestra esa sección.</summary>
    public IReadOnlyList<LandingCaptura> Capturas { get; init; } = [];
    public IReadOnlyList<LandingTestimonio> Testimonios { get; init; } = [];

    // --- Secciones de venta (modelo "página de venta completa", ver docs/modulos/venta-online.md).
    // Todas opcionales: un módulo sin estos datos se ve como antes.

    /// <summary>Título de la portada que promete un resultado (ej. "Cobrá en segundos…"). Vacío = se usa <see cref="Nombre"/>.</summary>
    public string Titular { get; init; } = string.Empty;
    /// <summary>Captura real para la portada (ruta bajo wwwroot). Vacío = portada centrada sin imagen.</summary>
    public string CapturaPortada { get; init; } = string.Empty;
    /// <summary>Frases cortas de la franja de confianza debajo de la portada.</summary>
    public IReadOnlyList<LandingFeature> Confianza { get; init; } = [];
    /// <summary>Claves de <see cref="VentaRubrosCatalogo"/> cuyos rubros se muestran con entrada directa a la demo.</summary>
    public IReadOnlyList<string> FamiliasRubros { get; init; } = [];
    /// <summary>Bloques grandes para lo que más vende (ej. Mercado Pago, salón y cocina).</summary>
    public IReadOnlyList<LandingDestacado> Destacados { get; init; } = [];
    public IReadOnlyList<LandingPaso> Pasos { get; init; } = [];
    /// <summary>Promesas que se muestran debajo de los planes (ej. "Sin permanencia").</summary>
    public IReadOnlyList<LandingFeature> Garantias { get; init; } = [];
    public IReadOnlyList<LandingPregunta> Preguntas { get; init; } = [];
    /// <summary>Texto que llega escrito al abrir el WhatsApp de ventas desde esta landing.</summary>
    public string MensajeWhatsApp { get; init; } = string.Empty;
    /// <summary>El módulo no se contrata registrándose: los botones llevan a pedirlo por WhatsApp.</summary>
    public bool AltaPorPedido { get; init; }
    /// <summary>La landing no se muestra hasta que el módulo tenga un plan activo y visible en el catálogo.</summary>
    public bool PublicarSoloConPlanes { get; init; }
}

public sealed record LandingFeature(string Icono, string Titulo, string Texto);

public sealed record LandingDestacado(string Icono, string Titulo, string Texto, IReadOnlyList<string> Puntos);

public sealed record LandingPaso(string Titulo, string Texto);

public sealed record LandingPregunta(string Pregunta, string Respuesta);

public sealed record LandingTestimonio(string Texto);

/// <summary>Una captura real de la aplicación para la galería de la landing — ruta bajo wwwroot (ej. "/img/landing/conversaciones/inbox-ia.png").</summary>
public sealed record LandingCaptura(string Ruta, string Titulo);

/// <summary>Estado administrable (activa/suspendida) de una landing — cruza <see cref="LandingContenidoCatalogo"/> con dbo.LandingModulos.</summary>
public sealed class LandingEstadoDto
{
    public string Slug { get; init; } = string.Empty;
    public bool Activo { get; init; } = true;
    public DateTime? ModificadoUtc { get; init; }
    public string? ModificadoPor { get; init; }
}

public static class LandingContenidoCatalogo
{
    public static readonly IReadOnlyList<LandingContenido> Todos =
    [
        new LandingContenido
        {
            Codigo = ConsultasIaClaves.CodigoModuloConector,
            Slug = "conector-ia",
            Nombre = "Conector IA",
            Icono = "bi-plug",
            Titular = "Preguntale a tu propia IA cómo va tu negocio",
            Tagline = "Tus datos de gestión, desde ChatGPT o Claude.",
            Descripcion = "Conectás tu cuenta de ChatGPT o de Claude con tu base y preguntás en lenguaje común por ventas, compras, clientes, proveedores, stock y contabilidad. Para clientes de Alfa Gestión y AlfaCore.",
            MetaDescripcion = "Consultá ventas, deudas, stock y más de tu sistema de gestión desde ChatGPT o Claude, con acceso de solo lectura.",
            MensajeWhatsApp = "Hola, quiero activar el Conector IA de AlfaCore.",
            AltaPorPedido = true,
            PublicarSoloConPlanes = true,
            Confianza =
            [
                new("bi-eye", "Solo lectura", "no modifica ni borra nada"),
                new("bi-envelope-check", "Ingreso por correo", "con código de un solo uso"),
                new("bi-person-workspace", "Activación incluida", "te ayudamos a conectarlo"),
            ],
            Features =
            [
                new("bi-graph-up", "Ventas", "Cuánto vendiste, qué artículos y qué clientes, y la comparación entre períodos."),
                new("bi-cash-stack", "Cuenta corriente", "Quién te debe, a quién le debés y qué está vencido."),
                new("bi-box-seam", "Stock", "Saldos, artículos críticos, sin movimiento y cuánto te dura lo que tenés."),
                new("bi-truck", "Compras", "Qué compraste, a quién y a qué precio."),
                new("bi-bank", "Cheques y contabilidad", "Cheques propios y de terceros, plan de cuentas, mayor y extractos."),
                new("bi-chat-dots", "Preguntás como hablás", "Sin armar reportes: hacés la pregunta y seguís preguntando sobre la respuesta."),
            ],
            Pasos =
            [
                new("Pedís la activación", "Nos decís qué correos van a tener acceso."),
                new("Conectás tu IA", "Agregás el conector en ChatGPT o Claude siguiendo la guía."),
                new("Preguntás", "Te identificás con el código que llega a tu correo y listo."),
            ],
            Preguntas =
            [
                new("¿Qué necesito?", "Usar Alfa Gestión o AlfaCore y tener una cuenta propia de ChatGPT o de Claude cuyo plan permita agregar conectores. Ese plan lo contratás vos y no está incluido."),
                new("¿Puede modificar mis datos?", "No. El acceso es de solo lectura."),
                new("¿Quién ve la información?", "Cada correo que autorices ve todos los datos disponibles en el conector, incluidos costos y márgenes. Vos decidís a quién se lo das."),
                new("¿Mis datos pasan por ChatGPT o Claude?", "Sí: lo que consultás lo procesa el servicio que hayas elegido, con las condiciones de tu cuenta."),
                new("¿Las respuestas son siempre correctas?", "La IA puede equivocarse. Verificá los datos importantes antes de decidir."),
            ]
        },
        new LandingContenido
        {
            Codigo = "CONVERSACIONES",
            Slug = "conversaciones",
            Nombre = "Conversaciones",
            Icono = "bi-chat-dots-fill",
            Tagline = "Todos tus canales, en una sola bandeja.",
            Descripcion = "WhatsApp, Instagram, Facebook y MercadoLibre en un único inbox. Tu equipo atiende todo desde un mismo lugar, sin saltar entre apps ni perder mensajes de clientes.",
            MetaDescripcion = "Bandeja unificada de WhatsApp, Instagram, Facebook y MercadoLibre. Probalo gratis 30 días.",
            Precio = 150,
            Capturas =
            [
                new("/img/landing/conversaciones/inbox-ia.png", "La IA sugiere la respuesta usando tu propia base de conocimiento, vos la revisás y la enviás en un clic."),
                new("/img/landing/conversaciones/estadisticas.png", "Métricas de todo el equipo en tiempo real: mensajes, tiempos de respuesta y tickets."),
                new("/img/landing/conversaciones/mercadolibre-ia.png", "La misma IA responde también las consultas de tus publicaciones en MercadoLibre."),
            ],
            Features =
            [
                new("bi-inboxes", "Bandeja multicanal", "WhatsApp, Instagram, Facebook y MercadoLibre en una sola pantalla."),
                new("bi-people", "Asignación de agentes", "Repartí las conversaciones entre tu equipo y hacé seguimiento de quién atiende qué."),
                new("bi-clock-history", "Historial completo", "Todo lo que hablaste con un cliente, ordenado y accesible en segundos."),
                new("bi-journal-text", "Notas internas", "Dejá contexto para el resto del equipo sin que el cliente lo vea."),
                new("bi-bell", "Notificaciones push", "Enterate al instante cuando llega un mensaje nuevo, aunque no tengas la pestaña abierta."),
            ],
            // Ejemplos ilustrativos — reemplazar por testimonios reales de clientes antes de difundir la landing.
            Testimonios =
            [
                new("Antes perdíamos pedidos porque quedaban perdidos entre WhatsApp Web e Instagram. Ahora todo entra a un solo lugar y nadie se queda sin respuesta."),
                new("Repartir las conversaciones entre el equipo era un caos de capturas de pantalla. Con la asignación de agentes cada uno sabe qué le toca."),
                new("Lo que más noto es el historial: cuando un cliente vuelve después de meses, ya sé de qué hablamos la última vez sin preguntarle de nuevo."),
            ]
        },
        new LandingContenido
        {
            Codigo = "TICKETS",
            Slug = "tickets",
            Nombre = "Tickets",
            Icono = "bi-ticket-perforated-fill",
            Tagline = "De charla a solución, sin salir del chat.",
            Descripcion = "Convertí cualquier conversación en un ticket con seguimiento y estado, sin duplicar información entre sistemas distintos.",
            MetaDescripcion = "Convertí conversaciones en tickets con seguimiento, sin salir del chat. Probalo gratis 30 días.",
            Precio = 10,
            Dependencias = ["Conversaciones"],
            Features =
            [
                new("bi-cursor", "Un clic y listo", "Creá el ticket directo desde la conversación, sin cargar nada dos veces."),
                new("bi-kanban", "Estados personalizables", "Organizá el trabajo como mejor le sirva a tu equipo."),
                new("bi-clock", "Partes de horas incluidos", "Cada ticket puede generar su propio registro de horas trabajadas."),
                new("bi-graph-up", "Seguimiento de resolución", "Sabé cuánto tarda tu equipo en resolver cada caso."),
            ]
        },
        new LandingContenido
        {
            Codigo = "ALFAKNOWLEDGE",
            Slug = "alfaknowledge",
            Nombre = "AlfaKnowledge",
            Icono = "bi-stars",
            Tagline = "Un asistente con IA que ya sabe de tu negocio.",
            Descripcion = "Cargás tu propia base de conocimiento y la IA sugiere la respuesta ideal para cada conversación. Tu equipo revisa y envía — no escribe de cero.",
            MetaDescripcion = "Asistente con IA que sugiere respuestas usando tu propia base de conocimiento. Probalo gratis 30 días.",
            Precio = 10,
            Dependencias = ["Conversaciones"],
            Features =
            [
                new("bi-magic", "Respuestas sugeridas", "La IA propone la respuesta, tu equipo la aprueba o la ajusta antes de enviarla."),
                new("bi-book", "Base de conocimiento propia", "Cargás tus propios documentos y procedimientos — la IA responde con TU información."),
                new("bi-lightning-charge", "Menos tiempo de respuesta", "Tu equipo deja de escribir lo mismo una y otra vez."),
                new("bi-shield-check", "Siempre supervisado", "Nunca envía nada sola: propone, una persona decide."),
            ]
        },
        new LandingContenido
        {
            Codigo = "PARTES_HORAS",
            Slug = "partes-de-horas",
            Nombre = "Partes de horas",
            Icono = "bi-clock-history",
            Tagline = "Cada hora de trabajo, registrada y facturable.",
            Descripcion = "Registrá y controlá las horas que tu equipo dedica a cada cliente, con reportes listos para facturar a fin de mes.",
            MetaDescripcion = "Registro y control de horas trabajadas por cliente, listo para facturar. Probalo gratis 30 días.",
            Precio = 10,
            Dependencias = ["Conversaciones"],
            Features =
            [
                new("bi-stopwatch", "Registro rápido", "Se genera solo al resolver un ticket, o cargalo manualmente."),
                new("bi-bar-chart", "Reportes por cliente y técnico", "Sabé quién trabajó en qué y cuánto tiempo llevó."),
                new("bi-receipt", "Listo para facturar", "Separá horas facturables de las internas de un vistazo."),
            ]
        },
        new LandingContenido
        {
            Codigo = "AUTOMATIZACIONES",
            Slug = "automatizaciones",
            Nombre = "Automatizaciones",
            Icono = "bi-lightning-charge-fill",
            Tagline = "Nunca más un cliente sin respuesta.",
            Descripcion = "Respuestas automáticas fuera de horario y mensajes de bienvenida, para que ningún mensaje se quede sin una primera respuesta.",
            MetaDescripcion = "Respuestas automáticas fuera de horario y mensajes de bienvenida. Probalo gratis 30 días.",
            Precio = 10,
            Dependencias = ["Conversaciones"],
            Features =
            [
                new("bi-moon-stars", "Fuera de horario", "Un mensaje automático avisa cuándo vas a responder de verdad."),
                new("bi-hand-thumbs-up", "Bienvenida automática", "El primer contacto siempre recibe una respuesta inmediata."),
                new("bi-calendar-week", "Horarios configurables", "Definís días y horas de atención a tu medida."),
            ]
        },
        new LandingContenido
        {
            Codigo = "LOGISTICA",
            Slug = "logistica",
            Nombre = "Carga y control de Viajes",
            Icono = "bi-truck",
            Tagline = "Cada viaje, cada tarifa, bajo control.",
            Descripcion = "Carga y seguimiento de viajes, tarifas de clientes y fleteros, liquidaciones y reportes de rentabilidad en un solo módulo.",
            MetaDescripcion = "Carga de viajes, tarifas, liquidaciones a fleteros y reportes. Probalo gratis 30 días.",
            Precio = 10,
            Features =
            [
                new("bi-signpost-split", "Tarifas por destino y vehículo", "Definí precios por cliente, destino y tipo de vehículo, con ajustes automáticos."),
                new("bi-person-badge", "Liquidación de fleteros", "Calculá lo que le corresponde a cada chofer o fletero sin planillas aparte."),
                new("bi-graph-up-arrow", "Reportes de rentabilidad", "Vas a saber cuánto ganás por cliente, destino o chofer."),
                new("bi-file-earmark-excel", "Exportación a Excel", "Toda la información lista para compartir o analizar."),
            ]
        },
        new LandingContenido
        {
            Codigo = "POS - PUNTO DE VENTA",
            Slug = "punto-de-venta",
            Nombre = "Punto de Venta",
            Icono = "bi-shop",
            Titular = "Cobrá en segundos y cerrá la caja sin diferencias",
            // Captura real de la demo de bares (#4291, "CAFE LA ESQUINA"), con imágenes de producto.
            CapturaPortada = "/img/landing/punto-de-venta/mostrador.webp",
            Tagline = "Mostrador, salón y delivery, en un mismo sistema.",
            Descripcion = "El punto de venta para comercios, bares y restaurantes: lector de códigos, factura electrónica de ARCA, Mercado Pago Point, mesas con comandas a la cocina y el stock que baja solo. En la compu, en la tablet y en el celular.",
            MetaDescripcion = "Punto de venta con factura electrónica de ARCA, Mercado Pago Point, caja con arqueo, mesas y comandas a cocina. Probá la demo sin registrarte.",
            MensajeWhatsApp = "Hola, quiero información del Punto de Venta de AlfaCore.",
            Precio = 10,
            Confianza =
            [
                new("bi-whatsapp", "Soporte por WhatsApp", "con gente de verdad"),
                new("bi-person-workspace", "Puesta en marcha incluida", "te ayudamos a arrancar"),
                new("bi-award", "Más de 30 años", "haciendo sistemas"),
                new("bi-unlock", "Sin permanencia", "lo dejás cuando quieras"),
            ],
            FamiliasRubros = [VentaRubrosCatalogo.FamiliaBares, VentaRubrosCatalogo.FamiliaComercio],
            Features =
            [
                new("bi-upc-scan", "Venta rápida", "Pasás el producto por el lector o lo buscás por nombre, y cobrás. Botones por rubro para lo que más sale y artículos por peso."),
                new("bi-wallet2", "Varios medios en un cobro", "Efectivo, tarjeta, transferencia y Mercado Pago en la misma venta, con el vuelto calculado."),
                new("bi-receipt", "Factura electrónica de ARCA", "Facturas A, B y C con su CAE al cobrar. El ticket sale con QR y se lo mandás al cliente por mail."),
                new("bi-cash-stack", "Caja con arqueo", "Abrís el turno, hacés cortes X y cerrás contando los billetes: ves cuánto tendría que haber y la diferencia."),
                new("bi-grid-3x3-gap", "Salón y mesas", "Plano de mesas con su estado, pedidos por rondas, cambiar y unir mesas, precuenta y cobro."),
                new("bi-fire", "Comandas a cocina y barra", "Cada plato llega a la pantalla o a la comandera de su sector. Demoras por color y productos agotados."),
                new("bi-qr-code", "Carta QR en la mesa", "El cliente escanea, mira la carta, pide, llama al mozo y pide la cuenta desde su celular."),
                new("bi-bicycle", "Delivery y para llevar", "Pedidos para entregar o retirar en el local, y el comprobante se arma al cerrar el pedido."),
                new("bi-journal-check", "Señas y pedidos", "Tomás pedidos con seña y, cuando los entregás, la seña se descuenta sola al facturar."),
                new("bi-box-seam", "Stock al día", "Cada venta descuenta el stock y tenés los informes de movimientos y existencias."),
                new("bi-people", "Usuarios y permisos", "Cada cajero entra con su usuario y vos elegís qué puede hacer. Lo que hace cada uno queda registrado."),
                new("bi-phone", "En la compu y en la tablet", "Se usa desde el navegador, sin instalar nada, y se puede abrir como una app."),
            ],
            Destacados =
            [
                new("bi-credit-card-2-front", "Mercado Pago Point, conectado",
                    "Al cobrar, el importe viaja solo al posnet de Mercado Pago. El cliente paga con tarjeta o QR y la venta queda cobrada en el sistema, sin tipear nada dos veces.",
                    ["Sin errores de importe", "El cobro queda registrado en la caja", "Débito, crédito y QR"]),
                new("bi-cup-hot", "Del salón a la cocina, sin papelitos",
                    "El mozo carga la mesa desde la tablet o el cliente pide desde el QR. La cocina ve cada plato en su pantalla y avisa cuando está listo.",
                    ["Plano de mesas en vivo", "Pantalla o comandera por sector", "Carta QR para pedir y pedir la cuenta"]),
            ],
            Pasos =
            [
                new("Mirá la demo", "Elegís tu rubro y entrás a un negocio de ejemplo, sin registrarte. Tocá todo lo que quieras."),
                new("Creá tu cuenta", "Con tu mail, en un minuto. Arrancás con la prueba gratis, sin cargar ninguna tarjeta."),
                new("Arrancamos juntos", "Te ayudamos a cargar tus productos, conectar ARCA y capacitar a tu equipo. Está incluido."),
            ],
            Garantias =
            [
                new("bi-gift", "Prueba gratis", "sin tarjeta"),
                new("bi-unlock", "Sin permanencia", "lo dejás cuando quieras"),
                new("bi-person-workspace", "Puesta en marcha y capacitación", "incluidas en el abono"),
                new("bi-arrow-counterclockwise", "10 días para arrepentirte", "te devolvemos lo que pagaste"),
            ],
            Preguntas =
            [
                new("¿Puedo probarlo antes de pagar?",
                    "Sí, de dos formas. La demo se abre al toque con un negocio de ejemplo de tu rubro, sin registrarte. Y cuando creás tu cuenta tenés días de prueba gratis con tus propios datos, sin cargar ninguna tarjeta."),
                new("¿Sirve para mi rubro?",
                    "Si vendés productos en un mostrador o atendés mesas, sí: almacenes, kioscos, ferreterías, tiendas de ropa, cafeterías, bares, restaurantes, pizzerías, heladerías y más. Si tenés dudas, escribinos por WhatsApp y te decimos."),
                new("¿Hace factura electrónica?",
                    "Sí: facturas A, B y C de ARCA con su CAE, en el momento de cobrar. En la puesta en marcha te ayudamos a dejarlo conectado con ARCA."),
                new("¿Qué necesito para usarlo?",
                    "Una compu, notebook o tablet con internet y un navegador. Si querés, le sumás un lector de códigos, una impresora de tickets y el posnet Mercado Pago Point."),
                new("¿Funciona sin internet?",
                    "No: trabaja en la nube, así que necesita conexión. A cambio, si se rompe la compu no perdés nada: entrás desde otra y está todo. Recomendamos tener a mano los datos del celular como respaldo."),
                new("¿Cómo cargo mis productos?",
                    "Los podés cargar vos, con su código, precio y stock. Y como la puesta en marcha está incluida, te ayudamos a pasar los que ya tenés."),
                new("Ya uso Alfa Gestión, ¿se integra?",
                    "Sí. El punto de venta trabaja sobre los mismos datos de Alfa Gestión: clientes, artículos, precios, stock y caja. No hay que pasar nada de un sistema a otro."),
                new("¿Tengo que firmar un contrato?",
                    "No. Pagás mes a mes o por año, sin permanencia, y lo dejás cuando quieras."),
                new("¿Cómo lo doy de baja?",
                    "Con el botón de baja, abajo de todo en esta página, sin llamar a nadie: completás tus datos y te damos un código de trámite en el momento. No se te cobra el período siguiente."),
                new("¿Y si me arrepiento?",
                    "Tenés 10 días corridos desde que contratás para arrepentirte, sin dar explicaciones: con el botón de arrepentimiento te devolvemos lo que pagaste."),
            ],
        },
    ];
}
