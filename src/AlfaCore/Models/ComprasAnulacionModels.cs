namespace AlfaCore.Models;

/// <summary>Un tipo de comprobante de compras que el usuario puede anular desde Anulación de comprobantes.</summary>
public sealed record ComprasAnulacionTipo(string Codigo, string Descripcion);

public sealed class ComprasAnulacionContexto
{
    public IReadOnlyList<ComprasAnulacionTipo> Tipos { get; init; } = [];
}

public sealed class ComprasAnulacionFiltro
{
    public string Tc { get; set; } = string.Empty;
    /// <summary>Proveedor (cuenta o nombre) o número del comprobante.</summary>
    public string Busqueda { get; set; } = string.Empty;
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    /// <summary>Solo aplica a los pagos: el resto de los comprobantes de compras se borra al anularlo.</summary>
    public bool IncluirAnulados { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class ComprasAnulacionFila
{
    /// <summary>ID de C_MV_CPTE (comprobantes) o de V_MV_CPTE (pagos).</summary>
    public int Id { get; set; }
    public string Tc { get; set; } = string.Empty;
    public string TcDescripcion { get; set; } = string.Empty;
    public string IdComprobante { get; set; } = string.Empty;
    public DateTime? Fecha { get; set; }
    public string Cuenta { get; set; } = string.Empty;
    public string Proveedor { get; set; } = string.Empty;
    public decimal Importe { get; set; }
    public bool Anulada { get; set; }
    public string UnidadNegocio { get; set; } = string.Empty;

    public string Numero => VentasAnulacionReglas.NumeroVisible(IdComprobante);
    public bool EsPago => ComprasAnulacionReglas.EsPago(Tc);
    /// <summary>Dos proveedores pueden tener el mismo número: la clave incluye la cuenta.</summary>
    public string Clave => $"{Tc}|{IdComprobante}|{Cuenta}";
}

public sealed class ComprasAnulacionResultado
{
    public IReadOnlyList<ComprasAnulacionFila> Items { get; init; } = [];
    public int Total { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 50;
    public int TotalPages => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

/// <summary>
/// Revisión previa a anular: lo que lo impide (Bloqueos), lo que hay que confirmar (Aplicados y, en un pago, el
/// comprobante Asociado que también se anula, como las preguntas del Alfa Gestión) y qué va a pasar (Pasos).
/// </summary>
public sealed class ComprasAnulacionRevision
{
    public string Tc { get; init; } = string.Empty;
    public string TcDescripcion { get; init; } = string.Empty;
    public string IdComprobante { get; init; } = string.Empty;
    public string Cuenta { get; init; } = string.Empty;
    public string Proveedor { get; init; } = string.Empty;
    public DateTime? Fecha { get; init; }
    public decimal Importe { get; init; }
    public IReadOnlyList<string> Bloqueos { get; init; } = [];
    public IReadOnlyList<string> Aplicados { get; init; } = [];
    /// <summary>Pago generado desde otro comprobante (TCORIGEN): el legacy pregunta y lo anula también.</summary>
    public string Asociado { get; init; } = string.Empty;
    public IReadOnlyList<string> Pasos { get; init; } = [];
    public string Huella { get; init; } = string.Empty;

    public string Numero => VentasAnulacionReglas.NumeroVisible(IdComprobante);
    public bool SePuedeAnular => Bloqueos.Count == 0;
    public bool PideConfirmacion => Aplicados.Count > 0 || Asociado.Length > 0;
}

public sealed record ComprasAnulacionPedido(string Tc, string IdComprobante, string Cuenta, string Huella, bool Confirma, Guid Operacion);

public sealed record ComprasAnulacionHecha(string Tc, string IdComprobante, string Cuenta, string Mensaje);
