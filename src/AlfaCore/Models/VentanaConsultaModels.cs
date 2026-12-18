namespace AlfaCore.Models;

/// <summary>
/// Ventana de consulta configurable (2026-12-18), equivalente a Lib_FrmCons3 / Configuración de consultas de Alfa
/// Gestión: la misma ventana para artículos, clientes y proveedores, con columnas configurables y filtros que se suman.
/// No confundir con el Diseñador de Consultas (ConsultasModels / IConsultasService).
/// </summary>
public static class VentanaConsultaTipo
{
    public const string Articulos = "ARTICULOS";
    public const string Clientes = "CLIENTES";
    public const string Proveedores = "PROVEEDORES";

    public static readonly IReadOnlyList<string> Todos = [Articulos, Clientes, Proveedores];

    public static string Titulo(string tipo) => tipo switch
    {
        Articulos => "artículos",
        Clientes => "clientes",
        Proveedores => "proveedores",
        _ => tipo.ToLowerInvariant()
    };
}

/// <summary>Una columna de la consulta: el campo de la vista y su ancho en píxeles (0 = automático).</summary>
public sealed class VentanaConsultaColumna
{
    public string Campo { get; set; } = string.Empty;
    public int Ancho { get; set; }
}

/// <summary>Configuración de la consulta de un tipo para la base activa.</summary>
public sealed class VentanaConsultaConfig
{
    public string Tipo { get; set; } = string.Empty;
    public List<VentanaConsultaColumna> Columnas { get; set; } = [];

    /// <summary>Máximo de filas por consulta (TA_CONFIGURACION TopConsArt, como Alfa Gestión; 1000 si no hay).</summary>
    public int Tope { get; set; } = 1000;

    /// <summary>TA_CONFIGURACION UsaConsultaLIKE = SI: busca lo que contiene el texto (los espacios son comodín);
    /// si no, lo que empieza con el texto. Igual que Alfa Gestión.</summary>
    public bool Contiene { get; set; } = true;

    /// <summary>True si las columnas salen de la configuración por defecto (nadie la cambió en esta base).</summary>
    public bool PorDefecto { get; set; }
}

/// <summary>Un filtro aplicado. Campo vacío = búsqueda general (primera columna configurada y el código).</summary>
public sealed class VentanaConsultaFiltro
{
    public string Campo { get; set; } = string.Empty;
    public string Texto { get; set; } = string.Empty;
}

public sealed class VentanaConsultaPedido
{
    public string Tipo { get; set; } = string.Empty;
    public List<VentanaConsultaFiltro> Filtros { get; set; } = [];
}

public sealed class VentanaConsultaFila
{
    /// <summary>Código que devuelve la consulta (IDARTICULO o CODIGO).</summary>
    public string Clave { get; set; } = string.Empty;

    /// <summary>Texto para mostrar al elegir (descripción o razón social).</summary>
    public string Descripcion { get; set; } = string.Empty;

    /// <summary>Valores de las columnas configuradas, en el mismo orden, ya formateados.</summary>
    public List<string> Valores { get; set; } = [];

    /// <summary>Artículos: punto de pedido (para el color por stock, como Alfa Gestión).</summary>
    public decimal? PuntoPedido { get; set; }

    /// <summary>Clientes y proveedores: cuenta bloqueada (se muestra, pero no se puede elegir).</summary>
    public bool Bloqueado { get; set; }
}

public sealed class VentanaConsultaResultado
{
    public List<VentanaConsultaColumna> Columnas { get; set; } = [];
    public List<VentanaConsultaFila> Filas { get; set; } = [];

    /// <summary>Se alcanzó el tope de filas: puede haber más resultados.</summary>
    public bool Truncado { get; set; }

    public int Tope { get; set; }
    public bool Contiene { get; set; }
}
