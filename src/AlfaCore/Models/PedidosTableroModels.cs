namespace AlfaCore.Models;

/// <summary>Estado visible de un pedido (nota de pedido) en el tablero de producción.</summary>
public enum PedidoEstado
{
    Nuevo = 0,
    Planificado = 1,
    EnProduccion = 2,
    Listo = 3,
    Entregado = 4,
    Atrasado = 5,
    Anulado = 6,
    Facturada = 7
}

public sealed class PedidoLineaTablero
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public decimal Cantidad { get; set; }
    public string Unidad { get; set; } = "";
    /// <summary>Sectores que producen este renglón (un combo puede tener varios).</summary>
    public IReadOnlyList<string> Sectores { get; set; } = [];
}

public sealed class PedidoTablero
{
    public int Id { get; set; }
    public string IdComprobante { get; set; } = "";
    public string Cuenta { get; set; } = "";
    public string Cliente { get; set; } = "";
    public string Telefono { get; set; } = "";
    public DateTime Fecha { get; set; }
    public DateTime? FechaEntrega { get; set; }
    public decimal Importe { get; set; }
    public decimal Anticipo { get; set; }
    public string Observaciones { get; set; } = "";
    public bool Finalizada { get; set; }
    public bool Anulada { get; set; }
    /// <summary>Último estado guardado en PROD_PEDIDO_ESTADO (Nuevo si no tiene historial).</summary>
    public PedidoEstado EstadoGuardado { get; set; } = PedidoEstado.Nuevo;
    /// <summary>Estado que se muestra: el guardado, o Entregado / Anulado / Atrasado según el caso.</summary>
    public PedidoEstado Estado { get; set; } = PedidoEstado.Nuevo;
    public List<PedidoLineaTablero> Lineas { get; set; } = [];
    /// <summary>Órdenes de producción que cubren el pedido.</summary>
    public IReadOnlyList<int> Ordenes { get; set; } = [];
    /// <summary>Porcentaje ya disponible (stock más órdenes confirmadas); null si el pedido no está vinculado.</summary>
    public int? Avance { get; set; }
    public decimal Saldo => Math.Max(Importe - Anticipo, 0m);
    public decimal Unidades => Lineas.Sum(x => x.Cantidad);
}

public sealed class PedidoEstadoHistorial
{
    public DateTime FechaHora { get; set; }
    public string Usuario { get; set; } = "";
    public PedidoEstado Estado { get; set; }
    public string Nota { get; set; } = "";
}

public sealed class PedidosTableroFiltro
{
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    public string Texto { get; set; } = "";
    /// <summary>Incluye los pedidos entregados y anulados de las fechas pedidas (por defecto solo los activos).</summary>
    public bool IncluirCerrados { get; set; }
}

public sealed class PedidosTablero
{
    public IReadOnlyList<PedidoTablero> Pedidos { get; set; } = [];
    /// <summary>true si había más pedidos que el tope y se mostraron solo los primeros.</summary>
    public bool Recortado { get; set; }
    /// <summary>El usuario tiene acceso al Plan de producción (para ofrecer el botón).</summary>
    public bool PuedePlanificar { get; set; }
    /// <summary>Sectores de producción definidos, para filtrar.</summary>
    public IReadOnlyList<string> Sectores { get; set; } = [];
}
