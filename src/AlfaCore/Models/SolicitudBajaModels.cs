namespace AlfaCore.Models;

/// <summary>Botón de baja / botón de arrepentimiento de la web pública (ver SolicitudBajaService).</summary>
public static class SolicitudBajaTipo
{
    public const string Baja = "BAJA";
    public const string Arrepentimiento = "ARREPENTIMIENTO";

    public static bool EsValido(string? tipo) => tipo is Baja or Arrepentimiento;
}

/// <summary>Lo que completa el cliente en /baja o /arrepentimiento.</summary>
public sealed class SolicitudBajaRequest
{
    public string Tipo { get; set; } = SolicitudBajaTipo.Baja;
    public string Nombre { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Cuit { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Servicio { get; set; } = string.Empty;
    public string Motivo { get; set; } = string.Empty;
    /// <summary>Campo oculto: si un robot lo completa, el pedido se descarta en silencio.</summary>
    public string Trampa { get; set; } = string.Empty;
}

public static class SolicitudBajaEstado
{
    public const string Pendiente = "PENDIENTE";
    public const string Procesada = "PROCESADA";
    public const string Rechazada = "RECHAZADA";

    public static bool EsValido(string? estado) => estado is Pendiente or Procesada or Rechazada;
}

/// <summary>Fila de ALFA_CENTRAL.dbo.SOLICITUD_BAJA_WEB para Administrar → Bajas.</summary>
public sealed class SolicitudBajaDto
{
    public string Codigo { get; init; } = string.Empty;
    public string Tipo { get; init; } = string.Empty;
    public string Nombre { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string? Cuit { get; init; }
    public string? Telefono { get; init; }
    public string? Servicio { get; init; }
    public string? Motivo { get; init; }
    public string Estado { get; init; } = SolicitudBajaEstado.Pendiente;
    public bool AvisoEnviado { get; init; }
    public DateTime FechaUtc { get; init; }
    public string? ProcesadaPor { get; init; }
    public DateTime? FechaProceso { get; init; }
    public string? Observaciones { get; init; }
}

public sealed class SolicitudBajaResultado
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    /// <summary>Código de trámite que se le informa al cliente.</summary>
    public string Codigo { get; init; } = string.Empty;
    public bool EmailEnviado { get; init; }
    public string IncidentId { get; init; } = string.Empty;
}
