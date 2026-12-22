namespace AlfaCore.Models;

/// <summary>Un tipo de comprobante de ventas que el usuario puede anular desde Anulación de comprobantes.</summary>
public sealed record VentasAnulacionTipo(string Codigo, string Descripcion);

/// <summary>Lo que necesita la pantalla al abrir: tipos permitidos y cómo se anula el asiento en esta base.</summary>
public sealed class VentasAnulacionContexto
{
    public IReadOnlyList<VentasAnulacionTipo> Tipos { get; init; } = [];

    /// <summary>ComprobanteCNAnulaciones de TA_CONFIGURACION: vacío = el asiento queda en cero (no hay contraasiento).</summary>
    public string ComprobanteContraasiento { get; init; } = string.Empty;
}

public sealed class VentasAnulacionFiltro
{
    public string Tc { get; set; } = string.Empty;
    public string Busqueda { get; set; } = string.Empty;
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public bool IncluirAnulados { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class VentasAnulacionFila
{
    public int Id { get; set; }
    public string Tc { get; set; } = string.Empty;
    public string TcDescripcion { get; set; } = string.Empty;
    public string IdComprobante { get; set; } = string.Empty;
    public int IdComplemento { get; set; }
    public DateTime? Fecha { get; set; }
    public string Cuenta { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public bool Anulada { get; set; }
    public string Cae { get; set; } = string.Empty;
    public string UnidadNegocio { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;

    /// <summary>0001-00000123 A, como en el resto de AlfaCore.</summary>
    public string Numero => VentasAnulacionReglas.NumeroVisible(IdComprobante);
    public bool Electronico => Cae.Length > 0;
}

public sealed class VentasAnulacionResultado
{
    public IReadOnlyList<VentasAnulacionFila> Items { get; init; } = [];
    public int Total { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

/// <summary>
/// Revisión previa a anular: lo que lo impide (Bloqueos), lo que el usuario tiene que aceptar (Aplicados, como el
/// "¿Está seguro?" del Alfa Gestión) y qué va a hacer la anulación (Pasos).
/// </summary>
public sealed class VentasAnulacionRevision
{
    public string Tc { get; init; } = string.Empty;
    public string TcDescripcion { get; init; } = string.Empty;
    public string IdComprobante { get; init; } = string.Empty;
    public DateTime? Fecha { get; init; }
    public string Cuenta { get; init; } = string.Empty;
    public string Cliente { get; init; } = string.Empty;
    public decimal Importe { get; init; }
    public IReadOnlyList<string> Bloqueos { get; init; } = [];
    public IReadOnlyList<string> Aplicados { get; init; } = [];
    public IReadOnlyList<string> Pasos { get; init; } = [];
    public string Huella { get; init; } = string.Empty;

    public string Numero => VentasAnulacionReglas.NumeroVisible(IdComprobante);
    public bool SePuedeAnular => Bloqueos.Count == 0;
}

public sealed record VentasAnulacionPedido(string Tc, string IdComprobante, string Huella, bool AceptaAplicados, Guid Operacion);

public sealed record VentasAnulacionHecha(string Tc, string IdComprobante, string Mensaje);
