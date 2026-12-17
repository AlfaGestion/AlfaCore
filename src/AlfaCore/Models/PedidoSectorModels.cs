namespace AlfaCore.Models;

/// <summary>Cierre de un sector en un pedido: cuántos bultos dejó y dónde (PROD_PEDIDO_SECTOR).</summary>
public sealed class PedidoSectorCierre
{
    public int Bultos { get; set; }
    public string Ubicacion { get; set; } = "";
    public string Operario { get; set; } = "";
    public DateTime FechaHora { get; set; }
    public bool Reunido { get; set; }
    public DateTime? FechaReunion { get; set; }
}

public sealed class PedidoSectorLinea
{
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public decimal Cantidad { get; set; }
    public string Unidad { get; set; } = "";
}

/// <summary>Lo que un sector tiene que preparar de un pedido, y si ya lo cerró.</summary>
public sealed class PedidoSectorParte
{
    public string Sector { get; set; } = "";
    public List<PedidoSectorLinea> Lineas { get; set; } = [];
    public PedidoSectorCierre? Cierre { get; set; }
    public bool Terminado => Cierre is not null;
    public bool Reunido => Cierre?.Reunido == true;
}

/// <summary>Un pedido (NP) abierto con sus partes por sector. Las líneas sin sector (bebidas, por ejemplo) no se preparan y no aparecen.</summary>
public sealed class PedidoSectorPedido
{
    public int Id { get; set; }
    public string IdComprobante { get; set; } = "";
    public string Cliente { get; set; } = "";
    public string Telefono { get; set; } = "";
    public DateTime? FechaEntrega { get; set; }
    public string Turno { get; set; } = "";
    public PedidoEstado Estado { get; set; }
    public PedidoEstado EstadoGuardado { get; set; }
    public bool Cerrado { get; set; }
    public string Observaciones { get; set; } = "";
    public List<PedidoSectorParte> Partes { get; set; } = [];
    /// <summary>Transferencias entre sectores que necesita este pedido.</summary>
    public List<PedidoInternoLinea> Internos { get; set; } = [];
    /// <summary>Lo que otros sectores le tienen que pasar a este sector.</summary>
    public IEnumerable<PedidoInternoLinea> Entrantes(string sector) => Internos.Where(x => string.Equals(x.Destino, sector, StringComparison.CurrentCultureIgnoreCase));
    /// <summary>Lo que este sector tiene que preparar para otros sectores.</summary>
    public IEnumerable<PedidoInternoLinea> Salientes(string sector) => Internos.Where(x => string.Equals(x.Origen, sector, StringComparison.CurrentCultureIgnoreCase));
    public bool TodosTerminados => Partes.Count > 0 && Partes.All(x => x.Terminado);
    public bool TodosReunidos => Partes.Count > 0 && Partes.All(x => x.Reunido);
    public int Bultos => Partes.Sum(x => x.Cierre?.Bultos ?? 0);
}

/// <summary>Resultado de buscar un pedido por número o por el QR de una comanda.</summary>
public sealed record PedidoSectorBusqueda(PedidoSectorPedido? Pedido, string Sector, string Aviso);

public enum PedidoInternoEstado { Pendiente = 0, Enviado = 1, Recibido = 2 }

public enum PedidoInternoAccion { Enviar, Recibir }

/// <summary>
/// Lo que un sector le prepara a otro para un pedido (los triples que Sandwichería le pasa a Cafetería para el tostado).
/// La necesidad sale de las fórmulas del pedido; el estado se guarda en PROD_PEDIDO_INTERNO.
/// </summary>
public sealed class PedidoInternoLinea
{
    public int IdCpte { get; set; }
    public string IdComprobante { get; set; } = "";
    public string Cliente { get; set; } = "";
    public DateTime? FechaEntrega { get; set; }
    public string Turno { get; set; } = "";
    /// <summary>Sector que lo prepara.</summary>
    public string Origen { get; set; } = "";
    /// <summary>Sector que lo necesita para su propio producto.</summary>
    public string Destino { get; set; } = "";
    public string Articulo { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Unidad { get; set; } = "";
    public decimal Cantidad { get; set; }
    public PedidoInternoEstado Estado { get; set; }
    public DateTime? FechaEnvio { get; set; }
    public string UsuarioEnvio { get; set; } = "";
    public DateTime? FechaRecepcion { get; set; }
    public string UsuarioRecepcion { get; set; } = "";
}

/// <summary>Todo lo que un sector pasa a otro, para imprimir como un solo pedido interno.</summary>
public sealed class PedidoInternoRuta
{
    public string Origen { get; set; } = "";
    public string Destino { get; set; } = "";
    public List<PedidoInternoLinea> Lineas { get; set; } = [];
    public bool Completa => Lineas.All(x => x.Estado == PedidoInternoEstado.Recibido);
}

public sealed record PedidoInternoClave(string IdComprobante, string Origen, string Destino, string Articulo);
