namespace AlfaCore.Models;

/// <summary>
/// Rubro de negocio del catálogo central (ALFA_CENTRAL.RUBRO). Dos niveles: grupos (sin padre, ej. "Comercios") y rubros
/// (con padre, ej. "Kioscos y maxikioscos"). Solo los rubros se asignan a un cliente o a una base. Lo mantiene ALFA NET.
/// </summary>
public sealed class RubroDto
{
    public int IdRubro { get; set; }
    /// <summary>Clave estable (la misma que el slug de la página de venta cuando existe, ej. "corralones").</summary>
    public string Clave { get; set; } = string.Empty;
    /// <summary>Grupo al que pertenece; null = es un grupo.</summary>
    public int? IdPadre { get; set; }
    public string Nombre { get; set; } = string.Empty;
    /// <summary>Qué tiene que saber la IA de este tipo de negocio (unidades, qué importa). Va en las instrucciones de la IA.</summary>
    public string ContextoIa { get; set; } = string.Empty;
    /// <summary>Códigos de actividad de ARCA (o sus primeros dígitos) separados por coma, para proponer el rubro desde el padrón.</summary>
    public string ActividadesArca { get; set; } = string.Empty;
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    public List<RubroPreguntaDto> Preguntas { get; set; } = [];

    public bool EsGrupo => IdPadre is null;
}

/// <summary>Pregunta sugerida en Consultas con IA para un rubro (o para todos, si no tiene rubro).</summary>
public sealed class RubroPreguntaDto
{
    public int IdPregunta { get; set; }
    public string Texto { get; set; } = string.Empty;
    /// <summary>Habla de costos, márgenes o ganancia: no se sugiere a quien no tiene ese permiso.</summary>
    public bool RequiereCostos { get; set; }
    public int Orden { get; set; }
    public bool Activa { get; set; } = true;
}

/// <summary>Catálogo completo para la pantalla de administración.</summary>
public sealed class RubrosCatalogoDto
{
    public List<RubroDto> Rubros { get; set; } = [];
    /// <summary>Preguntas que se sugieren a todos los rubros (y a las bases sin rubro).</summary>
    public List<RubroPreguntaDto> Generales { get; set; } = [];
}

/// <summary>Rubros de un cliente o de una base: uno principal y los secundarios.</summary>
public sealed class RubroAsignacionDto
{
    public int? IdPrincipal { get; set; }
    public List<int> Secundarios { get; set; } = [];
    public bool Vacia => IdPrincipal is null && Secundarios.Count == 0;
}

/// <summary>Fila del listado de clientes en Administrar → Rubros.</summary>
public sealed class RubrosClienteFilaDto
{
    public string IdCliente { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Principal { get; set; } = string.Empty;
    public string Secundarios { get; set; } = string.Empty;
    public int Bases { get; set; }
    /// <summary>Bases con rubros propios (distintos de los del cliente).</summary>
    public int BasesPropias { get; set; }
}

/// <summary>Rubros de un cliente y de cada una de sus bases, para editarlos.</summary>
public sealed class RubrosClienteDto
{
    public string IdCliente { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public RubroAsignacionDto Cliente { get; set; } = new();
    public List<RubrosBaseDto> Bases { get; set; } = [];
}

public sealed class RubrosBaseDto
{
    public int IdBase { get; set; }
    public string Nombre { get; set; } = string.Empty;
    /// <summary>True: la base tiene sus propios rubros; false: usa los del cliente.</summary>
    public bool Propios { get; set; }
    public RubroAsignacionDto Asignacion { get; set; } = new();
}

/// <summary>Actividad declarada en ARCA (constancia de inscripción).</summary>
public sealed class ArcaActividadDto
{
    public string Codigo { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    /// <summary>1 = actividad principal.</summary>
    public int Orden { get; init; }
}

/// <summary>Rubros que propone AlfaCore según las actividades de ARCA del CUIT de la base (no se graban solos).</summary>
public sealed class RubroPropuestaDto
{
    public string Cuit { get; init; } = string.Empty;
    public string RazonSocial { get; init; } = string.Empty;
    public List<ArcaActividadDto> Actividades { get; init; } = [];
    public RubroAsignacionDto Asignacion { get; init; } = new();
    /// <summary>Qué pasó, para mostrar (ej. "Ninguna actividad coincide con el catálogo").</summary>
    public string Mensaje { get; init; } = string.Empty;
}
