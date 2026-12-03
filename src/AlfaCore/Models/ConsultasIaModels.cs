namespace AlfaCore.Models;

/// <summary>Claves de menú y permiso de Consultas con IA (script 2026-12-03-071).</summary>
public static class ConsultasIaClaves
{
    public const string Modulo = "D-WEB-CONSULTAS-IA";
    public const string Configurar = "D-WEB-CONSULTAS-IA-CONFIG";
    /// <summary>Función de ALFA_CENTRAL.IA_USO para el consumo de esta pantalla.</summary>
    public const string FuncionIaUso = "CONSULTAS_DATOS";
}

/// <summary>Lo que puede hacer el usuario actual (CONSULTAS_IA_USUARIO, o los valores por defecto si no tiene fila).</summary>
public sealed record ConsultasIaPermisos(bool PuedeUsar, bool VeCreditos, bool VeCostos, int? TopeCreditosMes)
{
    public static readonly ConsultasIaPermisos Ninguno = new(false, false, false, null);
    public static readonly ConsultasIaPermisos Todos = new(true, true, true, null);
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
}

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
    /// <summary>Búsquedas intermedias (buscar_*): no se muestran como resultado si hubo otra herramienta.</summary>
    public bool EsBusqueda => Herramienta.StartsWith("buscar_", StringComparison.Ordinal);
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
    public int? TopeCreditosMes { get; set; }
    public decimal UsadoMes { get; set; }
}

/// <summary>Resultado de una pregunta: la conversación (nueva o la misma) y el mensaje grabado.</summary>
public sealed record ConsultasIaRespuestaDto(int IdConversacion, ConsultasIaMensajeDto Mensaje);
