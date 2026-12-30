namespace AlfaCore.Models;

/// <summary>Claves de menú y permiso del Asistente IA (script 2026-12-03-071).</summary>
public static class ConsultasIaClaves
{
    public const string Modulo = "D-WEB-CONSULTAS-IA";
    public const string Configurar = "D-WEB-CONSULTAS-IA-CONFIG";
    /// <summary>Función de ALFA_CENTRAL.IA_USO para el consumo de esta pantalla.</summary>
    public const string FuncionIaUso = "CONSULTAS_DATOS";
    /// <summary>
    /// Código del módulo en ALFA_CENTRAL.Modulos. Se vende aparte, con planes y días de prueba, y requiere activación
    /// explícita también para los clientes legacy. Mientras no exista en Modulos, Asistente IA no se bloquea.
    /// </summary>
    public const string CodigoModuloCentral = "CONSULTAS_IA";
    /// <summary>Conector para ChatGPT / Claude (servidor MCP). Repetido en AlfaCore.Mcp (SqlAccesoStore.ModuloConector).</summary>
    public const string CodigoModuloConector = "CONECTOR_IA";

    /// <summary>TA_CONFIGURACION de la base: cuándo y quién pidió la prueba ("aaaa-MM-dd HH:mm|usuario").</summary>
    public const string PedidoPrueba = "CONSULTAS_IA_PEDIDO_PRUEBA";

    /// <summary>A dónde llegan los pedidos de prueba si el servidor no configura ConsultasIa:EmailPedidos.</summary>
    public const string EmailPedidosPorDefecto = "administracion@alfagestion.com.ar";

    /// <summary>Un pedido de prueba no se repite durante estos días (no se manda otro mail).</summary>
    public const int DiasEntrePedidos = 7;
}

/// <summary>Estado del módulo Asistente IA para el cliente de la base activa (contrato, prueba sin cargo, solicitud).</summary>
public sealed class ConsultasIaModuloDto
{
    public int IdModulo { get; init; }
    public string IdCliente { get; init; } = string.Empty;
    public string Estado { get; init; } = string.Empty;
    /// <summary>Contratado o en prueba vigente.</summary>
    public bool Habilitado { get; init; }
    public bool EnPrueba { get; init; }
    /// <summary>Último día de la prueba (hora local).</summary>
    public DateTime? PruebaVence { get; init; }
    public int DiasRestantes { get; init; }
    public bool Solicitado { get; init; }
    public bool PuedeSolicitar => !Habilitado && !Solicitado;
    public string? PlanNombre { get; init; }
    /// <summary>Por qué no se puede usar (null si está habilitado).</summary>
    public string? Motivo { get; init; }

    public static ConsultasIaModuloDto Desde(string idCliente, ClienteModuloDto m, DateTime ahoraUtc)
    {
        var estado = (m.Estado ?? string.Empty).Trim();
        var esPrueba = estado.Equals(ClienteModuloEstados.Prueba, StringComparison.OrdinalIgnoreCase);
        var enPrueba = m.EstaActivo && esPrueba && m.PruebaVenceUtc > ahoraUtc;
        var solicitado = estado.Equals(ClienteModuloEstados.Solicitado, StringComparison.OrdinalIgnoreCase);
        var vence = m.PruebaVenceUtc is DateTime v ? DateTime.SpecifyKind(v, DateTimeKind.Utc).ToLocalTime() : (DateTime?)null;
        string? motivo = null;
        if (!m.EstaActivo)
            motivo = solicitado ? "Ya está pedido el Asistente IA para tu empresa. ALFA NET se va a comunicar para activarlo."
                : vence is DateTime fin && (esPrueba || estado.Equals(ClienteModuloEstados.Suspendido, StringComparison.OrdinalIgnoreCase))
                    ? $"La prueba sin cargo del Asistente IA terminó el {fin:dd/MM/yyyy}. Para seguir usándolo, contratalo con ALFA NET."
                : estado.Equals(ClienteModuloEstados.Suspendido, StringComparison.OrdinalIgnoreCase)
                    ? "El Asistente IA está suspendido para tu empresa. Consultá con ALFA NET."
                : "El Asistente IA no está contratado para tu empresa. Podés pedir una prueba sin cargo.";
        return new ConsultasIaModuloDto
        {
            IdModulo = m.IdModulo, IdCliente = idCliente, Estado = estado, Habilitado = m.EstaActivo, EnPrueba = enPrueba,
            PruebaVence = vence, Solicitado = solicitado, PlanNombre = m.PlanNombre, Motivo = motivo,
            DiasRestantes = enPrueba ? Math.Max(1, (int)Math.Ceiling((m.PruebaVenceUtc!.Value - ahoraUtc).TotalDays)) : 0
        };
    }
}

/// <summary>Lo que puede hacer el usuario actual (CONSULTAS_IA_USUARIO, o los valores por defecto si no tiene fila).</summary>
public sealed record ConsultasIaPermisos(bool PuedeUsar, bool VeCreditos, bool VeCostos, int? TopeCreditosMes, bool EnviaEmails = false,
    bool HaceTareas = false)
{
    public static readonly ConsultasIaPermisos Ninguno = new(false, false, false, null);
    public static readonly ConsultasIaPermisos Todos = new(true, true, true, null, true, true);
}

/// <summary>
/// Cómo se mandan emails desde el Asistente IA en la base (TA_CONFIGURACION CONSULTAS_IA_EMAIL). Lo elige el cliente en la
/// configuración; además el usuario necesita el permiso "Envía emails".
/// </summary>
public static class ConsultasIaEmailModo
{
    public const string Clave = "CONSULTAS_IA_EMAIL";
    /// <summary>No se mandan emails.</summary>
    public const string No = "NO";
    /// <summary>Solo con el botón "Enviar por email" de cada tabla (el usuario escribe destinatario y mensaje).</summary>
    public const string Boton = "BOTON";
    /// <summary>El botón y, además, la IA puede preparar el email; sale recién cuando el usuario lo confirma.</summary>
    public const string Ia = "IA";

    /// <summary>Sin configurar: solo el botón.</summary>
    public const string PorDefecto = Boton;

    public static string Normalizar(string? valor) => (valor ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        No => No,
        Ia => Ia,
        Boton => Boton,
        _ => PorDefecto
    };
}

/// <summary>Estado de la pantalla al entrar: si se puede usar y, si no, por qué.</summary>
public sealed class ConsultasIaContextoDto
{
    public bool Disponible { get; init; }
    /// <summary>Motivo para el usuario cuando no está disponible (base no habilitada, sin permiso, etc.).</summary>
    public string? Motivo { get; init; }
    public ConsultasIaPermisos Permisos { get; init; } = ConsultasIaPermisos.Ninguno;
    public bool PuedeConfigurar { get; init; }
    public string Modelo { get; init; } = string.Empty;
    public ConsultasIaCreditosDto? Creditos { get; init; }
    /// <summary>Módulo contratado / en prueba (null: el módulo no está definido en la central o no se pudo leer).</summary>
    public ConsultasIaModuloDto? Modulo { get; init; }
    /// <summary>Entra aunque el módulo no esté habilitado, porque es de ALFA NET.</summary>
    public bool AccesoAlfaNet { get; init; }
    /// <summary>La empresa no lo tiene (sin contratar, prueba vencida o base sin habilitar): la pantalla ofrece pedir la prueba.</summary>
    public bool OfrecerPrueba { get; init; }
    /// <summary>Ya usó la prueba sin cargo: se ofrece contratarlo en lugar de probarlo.</summary>
    public bool PruebaUsada { get; init; }
    /// <summary>Último pedido de prueba hecho desde esta base (null si nunca o hace más de <see cref="ConsultasIaClaves.DiasEntrePedidos"/> días).</summary>
    public DateTime? PruebaPedida { get; init; }
    public string? PruebaPedidaPor { get; init; }
    /// <summary>Un administrador de la base puede activar él mismo la prueba sin cargo (sin esperar a ALFA NET).</summary>
    public bool PuedeActivarPrueba { get; init; }
    /// <summary>Días de la prueba sin cargo (los del plan del módulo).</summary>
    public int DiasPrueba { get; init; }
    /// <summary>Preguntas sugeridas según el rubro de la base (Administrar → Rubros). Vacía: las de siempre.</summary>
    public IReadOnlyList<string> Sugerencias { get; init; } = [];
    /// <summary>Modo de la base (<see cref="ConsultasIaEmailModo"/>).</summary>
    public string EmailModo { get; init; } = ConsultasIaEmailModo.PorDefecto;
    /// <summary>El usuario ve el botón "Enviar por email" (la base lo permite y tiene el permiso).</summary>
    public bool PuedeEnviarEmail => EmailModo != ConsultasIaEmailModo.No && Permisos.EnviaEmails;
}

public sealed class ConsultasIaCreditosDto
{
    /// <summary>Créditos de IA del cliente usados en el mes (todas las funciones: bot, informes, consultas).</summary>
    public long UsadosCliente { get; init; }
    /// <summary>Tope mensual del cliente; null = sin tope.</summary>
    public int? TopeCliente { get; init; }
    public decimal UsadosUsuario { get; init; }
    public int? TopeUsuario { get; init; }
    public int Porcentaje => TopeCliente is > 0 ? (int)Math.Min(100, UsadosCliente * 100 / TopeCliente.Value) : 0;
}

public sealed class ConsultasIaProyectoDto
{
    public int IdProyecto { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public int Conversaciones { get; set; }
}

public sealed class ConsultasIaConversacionDto
{
    public int IdConversacion { get; set; }
    public int? IdProyecto { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public bool Fijada { get; set; }
    public DateTime FechaUltimo { get; set; }
}

public sealed class ConsultasIaMensajeDto
{
    public int IdMensaje { get; set; }
    public string Pregunta { get; set; } = string.Empty;
    public string? Respuesta { get; set; }
    public List<ConsultasIaLlamadaDto> Herramientas { get; set; } = [];
    public decimal? Creditos { get; set; }
    public int? DuracionMs { get; set; }
    public string? Error { get; set; }
    public DateTime FechaHora { get; set; }
    /// <summary>Email que preparó la IA en esta respuesta (se manda solo si el usuario lo confirma).</summary>
    public ConsultasIaEmailDto? Email { get; set; }
}

/// <summary>Email preparado por la IA, pendiente de que el usuario lo revise y lo confirme (CONSULTAS_IA_MENSAJE.EmailJson).</summary>
public sealed class ConsultasIaEmailDto
{
    public const string Pendiente = "PENDIENTE";
    public const string Enviado = "ENVIADO";
    public const string Descartado = "DESCARTADO";

    public string Para { get; set; } = string.Empty;
    public string Asunto { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
    /// <summary>Adjuntar en Excel las tablas de la respuesta (o, si no tiene, las de la respuesta anterior).</summary>
    public bool AdjuntarTablas { get; set; }
    /// <summary>Mensaje cuyas tablas se adjuntan; null = las de este mismo mensaje.</summary>
    public int? AdjuntoDeMensaje { get; set; }
    /// <summary>Nombres de los archivos que se adjuntan (para mostrarlos antes de enviar).</summary>
    public List<string> Adjuntos { get; set; } = [];
    public string Estado { get; set; } = Pendiente;
    /// <summary>Resultado del último intento ("Enviado a ...", o el motivo del error).</summary>
    public string? Resultado { get; set; }
    public DateTime? FechaEnvio { get; set; }
}

/// <summary>Lo que el usuario confirma o escribe para mandar un email (botón o email preparado por la IA).</summary>
public sealed class ConsultasIaEnvioEmailDto
{
    public string Para { get; set; } = string.Empty;
    public string Asunto { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
}

/// <summary>Resultado de un envío: nunca lanza por un problema de correo, lo informa acá.</summary>
public sealed record ConsultasIaEmailResultado(bool Enviado, string Mensaje);

/// <summary>Una herramienta ejecutada: qué se pidió y qué devolvió (se muestra como tabla).</summary>
public sealed class ConsultasIaLlamadaDto
{
    public string Herramienta { get; set; } = string.Empty;
    public string Titulo { get; set; } = string.Empty;
    /// <summary>Argumentos tal como los mandó el modelo (JSON).</summary>
    public string ArgumentosJson { get; set; } = "{}";
    public int DuracionMs { get; set; }
    public string? Criterio { get; set; }
    public List<string> Columnas { get; set; } = [];
    public List<List<object?>> Filas { get; set; } = [];
    public Dictionary<string, object?>? Totales { get; set; }
    public bool Truncado { get; set; }
    public List<string> Advertencias { get; set; } = [];
    public string? Error { get; set; }
    /// <summary>Presupuesto que preparó la IA (preparar_presupuesto): se abre en Carga directa para revisarlo y grabarlo.</summary>
    public ConsultasIaPresupuestoDto? Presupuesto { get; set; }
    /// <summary>Tarea que preparó el Asistente IA (cambio de precios, alta de artículos): se hace recién cuando el usuario la confirma.</summary>
    public ConsultasIaTareaDto? Tarea { get; set; }
    /// <summary>Búsquedas intermedias (buscar_*): no se muestran como resultado si hubo otra herramienta.</summary>
    /// <summary>Paso intermedio (buscar un código o ver qué vistas hay): no se repite en una frecuente ni se adjunta.</summary>
    public bool EsBusqueda => Herramienta.StartsWith("buscar_", StringComparison.Ordinal) || Herramienta == "describir_esquema";
}

/// <summary>Presupuesto (PR) armado por la IA a partir de un pedido en lenguaje natural (2026-12-05). No se graba:
/// se abre en Carga directa con estos datos y el usuario lo revisa y lo graba ahí.</summary>
public sealed class ConsultasIaPresupuestoDto
{
    public string Tc { get; set; } = "PR";
    public string Cliente { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public string Observaciones { get; set; } = string.Empty;
    public List<ConsultasIaPresupuestoLineaDto> Lineas { get; set; } = [];
}

public sealed class ConsultasIaPresupuestoLineaDto
{
    /// <summary>Vacío en un renglón de "otros conceptos" (texto libre con precio).</summary>
    public string Articulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public decimal Cantidad { get; set; } = 1;
    /// <summary>Precio unitario neto pedido por el usuario; null = el de la lista del cliente.</summary>
    public decimal? PrecioNeto { get; set; }
    /// <summary>Precio de lista del artículo al prepararlo (para mostrarlo hasta que la pantalla lo recalcule).</summary>
    public decimal PrecioListaNeto { get; set; }
    public decimal TasaIva { get; set; }
}

public sealed class ConsultasIaFrecuenteDto
{
    public int IdFrecuente { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public DateTime? UltimaEjecucion { get; set; }
}

public sealed class ConsultasIaFrecuenteResultadoDto
{
    public int IdFrecuente { get; init; }
    public string Nombre { get; init; } = string.Empty;
    public DateTime? Ejecutada { get; init; }
    public List<ConsultasIaLlamadaDto> Herramientas { get; init; } = [];
}

// ---- Configuración ------------------------------------------------------------------------------------------------

public sealed record ConsultasIaModeloOpcion(string Modelo, string Nombre);

public sealed class ConsultasIaConfigDto
{
    public bool BaseHabilitada { get; set; }
    public string? MotivoBase { get; set; }
    /// <summary>Solo ALFA NET (administrador central) cambia el modelo.</summary>
    public bool PuedeCambiarModelo { get; set; }
    public IReadOnlyList<ConsultasIaModeloOpcion> Modelos { get; set; } = [];
    /// <summary>Modelo del cliente (todas sus bases); vacío = el estándar.</summary>
    public string ModeloCliente { get; set; } = string.Empty;
    /// <summary>Modelo propio de esta base; vacío = usar el del cliente.</summary>
    public string ModeloBase { get; set; } = string.Empty;
    /// <summary>Envío de emails en esta base (<see cref="ConsultasIaEmailModo"/>); lo decide el cliente.</summary>
    public string EmailModo { get; set; } = ConsultasIaEmailModo.PorDefecto;
    public string? Plan { get; set; }
    public long CreditosIncluidos { get; set; }
    public long CreditosUsadosCliente { get; set; }
    public int? TopeCliente { get; set; }
    public List<ConsultasIaUsuarioConfigDto> Usuarios { get; set; } = [];
}

public sealed class ConsultasIaUsuarioConfigDto
{
    public string Usuario { get; set; } = string.Empty;
    public bool Administrador { get; set; }
    public bool PuedeUsar { get; set; }
    public bool VeCreditos { get; set; }
    public bool VeCostos { get; set; }
    public bool EnviaEmails { get; set; }
    /// <summary>Asistente IA: puede pedirle tareas que cambian datos (precios, alta de artículos). Siempre las confirma.</summary>
    public bool HaceTareas { get; set; }
    public int? TopeCreditosMes { get; set; }
    public decimal UsadoMes { get; set; }
}

/// <summary>Resultado de una pregunta: la conversación (nueva o la misma) y el mensaje grabado.</summary>
public sealed record ConsultasIaRespuestaDto(int IdConversacion, ConsultasIaMensajeDto Mensaje);

/// <summary>Qué se puede hacer con un archivo adjunto en el Asistente IA (2026-12-05). Cada acción reutiliza una
/// pantalla existente y solo se ofrece si el usuario puede entrar a esa pantalla (permiso + módulo contratado).</summary>
public static class ConsultasIaAccionesDocumento
{
    public const string CargarCompra = "COMPRA";
    public const string ExtractoBancario = "EXTRACTO";
    public const string LiquidacionTarjeta = "TARJETA";
    public const string ListaCostos = "COSTOS";
    public const string AltaCliente = "CLIENTE";
    public const string AltaProveedor = "PROVEEDOR";
}

public sealed record ConsultasIaAccionDocumentoDto(string Clave, string Titulo, string Descripcion, string Icono, string Acepta);

/// <summary>Un comprobante leído y listo para revisar en su pantalla: la IA no graba nada sola.</summary>
public sealed class ConsultasIaDocumentoResultadoDto
{
    public string Accion { get; init; } = string.Empty;
    public string Archivos { get; init; } = string.Empty;
    public bool Leido { get; init; }
    public string Mensaje { get; init; } = string.Empty;
    public long? IdDocumento { get; init; }
    public string Titulo { get; init; } = string.Empty;
    public List<(string Etiqueta, string Valor)> Datos { get; init; } = [];
    public List<string> Avisos { get; init; } = [];
    /// <summary>Ruta relativa (sin tenant) de la pantalla donde se revisa y graba.</summary>
    public string Ruta { get; init; } = string.Empty;
    public string TextoAbrir { get; init; } = string.Empty;
}

/// <summary>Archivo que Asistente IA ya leyó y pasa a su pantalla (extracto bancario, liquidación de tarjeta).</summary>
/// <summary>Datos leídos de un documento para el alta de un cliente o proveedor (Asistente IA → ficha nueva, ?altaIa=).</summary>
public sealed record ConsultasIaAltaCuentaTraspaso(string Documento, string RazonSocial, string Mail, string Telefono);

public sealed record ConsultasIaArchivoTraspaso(string Nombre, byte[] Contenido);

/// <summary>
/// Tarea preparada por el Asistente IA (2026-12-09). La IA solo la arma: queda en la respuesta como pendiente con la vista
/// previa (columnas y filas de la llamada) y se ejecuta recién cuando el usuario toca Confirmar, con las mismas rutinas
/// y validaciones que la pantalla correspondiente.
/// </summary>
public sealed class ConsultasIaTareaDto
{
    public const string Pendiente = "PENDIENTE";
    public const string EnCurso = "EN_CURSO";
    public const string Hecha = "HECHA";
    public const string Descartada = "DESCARTADA";
    public const string Fallida = "FALLIDA";
    /// <summary>Se hizo y después el usuario la volvió atrás (2026-12-30).</summary>
    public const string Deshecha = "DESHECHA";

    public const string TipoPrecios = "PRECIOS";
    public const string TipoAltaArticulos = "ALTA_ARTICULOS";
    public const string TipoAltaClientes = "ALTA_CLIENTES";
    /// <summary>Alta de proveedores: usa la misma lista <see cref="Clientes"/> (la ficha es la misma).</summary>
    public const string TipoAltaProveedores = "ALTA_PROVEEDORES";
    /// <summary>Alta de oportunidades en el CRM (2026-12-16).</summary>
    public const string TipoAltaOportunidades = "ALTA_OPORTUNIDADES";
    /// <summary>Acción genérica de Alfi (etapa 2, 2026-12-17): <see cref="Accion"/> con <see cref="ArgumentosAccion"/>.</summary>
    public const string TipoAccion = "ACCION";

    public string Tipo { get; set; } = string.Empty;
    public string Estado { get; set; } = Pendiente;
    /// <summary>Qué se va a hacer, en una frase para el usuario ("Aumentar 8 % los precios de 34 artículos del rubro LACTEOS").</summary>
    public string Resumen { get; set; } = string.Empty;
    /// <summary>Cambio de precios: la misma acción por lote de Artículos, con los códigos exactos que se mostraron.</summary>
    public ArticuloLoteRequest? Precios { get; set; }
    /// <summary>Alta de artículos: lo que se va a crear, tal como se mostró.</summary>
    public List<ConsultasIaAltaArticuloDto>? Altas { get; set; }
    /// <summary>Alta de clientes (planilla): lo que se va a crear, tal como se mostró. El código se asigna al grabar.</summary>
    public List<ConsultasIaAltaClienteDto>? Clientes { get; set; }
    /// <summary>Alta de oportunidades del CRM: lo que se va a crear, tal como se mostró.</summary>
    public List<ConsultasIaAltaOportunidadDto>? Oportunidades { get; set; }
    /// <summary>Acción genérica: nombre de la acción (AlfiAcciones) y sus argumentos JSON, tal como se mostraron.</summary>
    public string? Accion { get; set; }
    public string? ArgumentosAccion { get; set; }
    /// <summary>Qué pasó al confirmar (o por qué falló).</summary>
    public string? Resultado { get; set; }
    public DateTime? FechaHecha { get; set; }
    public string? HechaPor { get; set; }
    /// <summary>Lo necesario para volverla atrás; null si no se puede.</summary>
    public ConsultasIaDeshacerDto? Deshacer { get; set; }

    public bool EstaPendiente => Estado == Pendiente;
    /// <summary>Hasta cuándo se ofrece deshacer: más tarde los datos ya se usaron.</summary>
    public static readonly TimeSpan PlazoDeshacer = TimeSpan.FromHours(24);
    public bool SePuedeDeshacer => Estado == Hecha && Deshacer is not null && FechaHecha is DateTime f && DateTime.Now - f < PlazoDeshacer;
}

/// <summary>Cómo volver atrás una tarea hecha por Alfi (2026-12-30): según el tipo se completa una de las formas.</summary>
public sealed class ConsultasIaDeshacerDto
{
    /// <summary>Alta de artículos: los códigos que se crearon y los rubros nuevos que se crearon con ellos.</summary>
    public List<string> Articulos { get; set; } = [];
    public List<string> Rubros { get; set; } = [];
    /// <summary>Precios: cómo estaban y cómo quedaron (si alguien los cambió después, no se tocan).</summary>
    public List<ArticuloPreciosFoto> PreciosAntes { get; set; } = [];
    public List<ArticuloPreciosFoto> PreciosDespues { get; set; } = [];
    /// <summary>Acción de Alfi: la acción contraria con sus argumentos (volver el ticket al estado que tenía).</summary>
    public string? Accion { get; set; }
    public string? ArgumentosAccion { get; set; }
}

/// <summary>Una oportunidad del CRM propuesta por el Asistente IA (2026-12-16).</summary>
public sealed class ConsultasIaAltaOportunidadDto
{
    public string Titulo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    /// <summary>Código del cliente si ya está cargado; vacío si no (su nombre queda en la descripción).</summary>
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public DateTime? FechaCierre { get; set; }
    public int? IdEtapa { get; set; }
    public string EtapaNombre { get; set; } = string.Empty;
}

/// <summary>Un artículo nuevo propuesto por el Asistente IA.</summary>
public sealed class ConsultasIaAltaArticuloDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string CodigoBarra { get; set; } = string.Empty;
    public string RubroCodigo { get; set; } = string.Empty;
    public string RubroDescripcion { get; set; } = string.Empty;
    public string UnidadCodigo { get; set; } = string.Empty;
    public string UnidadDescripcion { get; set; } = string.Empty;
    public decimal Costo { get; set; }
    /// <summary>Precio de venta (lista principal); 0 = se calcula desde el costo y la utilidad, o queda sin precio.</summary>
    public decimal Precio { get; set; }
    public decimal Utilidad { get; set; }
    /// <summary>Rubro o unidad que no existen y se crean al grabar (se avisa en la vista previa).</summary>
    public bool RubroNuevo { get; set; }
    public bool UnidadNueva { get; set; }
    /// <summary>El código lo propuso el sistema (no lo pidió el usuario): si al confirmar ya se usó, se toma el siguiente.</summary>
    public bool CodigoPropuesto { get; set; }
}

/// <summary>Un cliente nuevo propuesto por el Asistente IA desde una planilla (2026-12-15). Ya validado con las reglas de la ficha.</summary>
public sealed class ConsultasIaAltaClienteDto
{
    public string RazonSocial { get; set; } = string.Empty;
    public string DocumentoTipoCodigo { get; set; } = string.Empty;
    public string NumeroDocumento { get; set; } = string.Empty;
    public string Calle { get; set; } = string.Empty;
    public string Numero { get; set; } = string.Empty;
    public string Localidad { get; set; } = string.Empty;
    public string CodigoPostal { get; set; } = string.Empty;
    public string ProvinciaCodigo { get; set; } = string.Empty;
    public string ProvinciaDescripcion { get; set; } = string.Empty;
    public string IvaCodigo { get; set; } = string.Empty;
    public string IvaDescripcion { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Mail { get; set; } = string.Empty;
    public string Contacto { get; set; } = string.Empty;
    /// <summary>La dirección o la condición de IVA se completaron con el padrón de ARCA.</summary>
    public bool DesdeArca { get; set; }
}
