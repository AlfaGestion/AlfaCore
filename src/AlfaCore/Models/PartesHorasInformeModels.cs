namespace AlfaCore.Models;

/// <summary>Sobre qué se arma el informe de horas.</summary>
public enum ParteHoraInformeTipo
{
    /// <summary>Todas las horas de un cliente (detalle por técnico).</summary>
    Cliente,
    /// <summary>Todas las horas de un técnico / usuario (detalle por cliente).</summary>
    Tecnico
}

/// <summary>Cómo se agrupan los renglones del informe en el tiempo.</summary>
public enum ParteHoraInformeAgrupacion
{
    Dia,
    Semana,
    Mes,
    Anio
}

/// <summary>Qué partes entran según su estado. Los anulados nunca entran.</summary>
public enum ParteHoraInformeEstados
{
    /// <summary>Solo los aprobados (lo que se factura o se informa como firme).</summary>
    Aprobados,
    /// <summary>Todos menos los rechazados (incluye borradores y presentados).</summary>
    SinRechazados,
    Todos
}

public sealed class ParteHoraInformeRequest
{
    public ParteHoraInformeTipo Tipo { get; set; } = ParteHoraInformeTipo.Cliente;
    /// <summary>Código de cliente (Tipo = Cliente).</summary>
    public string ClienteCodigo { get; set; } = string.Empty;
    /// <summary>Código de técnico (Tipo = Tecnico).</summary>
    public string IdTecnico { get; set; } = string.Empty;
    public DateTime Desde { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime Hasta { get; set; } = DateTime.Today;
    public ParteHoraInformeAgrupacion Agrupacion { get; set; } = ParteHoraInformeAgrupacion.Semana;
    public ParteHoraInformeEstados Estados { get; set; } = ParteHoraInformeEstados.SinRechazados;
}

/// <summary>Un renglón de resumen (por período, por técnico o por cliente).</summary>
public sealed record ParteHoraInformeResumen(string Clave, string Etiqueta, int Partes, int Minutos, int MinutosFacturables, int MinutosExcedentes);

/// <summary>Un período del informe con sus partes (para el detalle agrupado).</summary>
public sealed record ParteHoraInformePeriodo(string Etiqueta, IReadOnlyList<ParteHoraGridItemDto> Partes, int Minutos, int MinutosFacturables, int MinutosExcedentes);

/// <summary>Informe ya calculado: lo consumen el Excel y el PDF.</summary>
public sealed class ParteHoraInforme
{
    public string Titulo { get; init; } = string.Empty;
    public string Sujeto { get; init; } = string.Empty;
    public string Periodo { get; init; } = string.Empty;
    public string EstadosTexto { get; init; } = string.Empty;
    public string AgrupacionTexto { get; init; } = string.Empty;
    public ParteHoraInformeTipo Tipo { get; init; }
    public IReadOnlyList<ParteHoraInformePeriodo> Periodos { get; init; } = [];
    /// <summary>Segundo resumen: por técnico (informe de cliente) o por cliente (informe de técnico).</summary>
    public string DesgloseTitulo { get; init; } = string.Empty;
    public IReadOnlyList<ParteHoraInformeResumen> Desglose { get; init; } = [];
    public int Partes { get; init; }
    public int Minutos { get; init; }
    public int MinutosFacturables { get; init; }
    public int MinutosExcedentes { get; init; }
    public bool Truncado { get; init; }
}

public sealed record ParteHoraArchivo(byte[] Contenido, string Nombre, string Tipo);
