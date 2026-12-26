namespace AlfaCore.Models;

/// <summary>Código y descripción para las listas de Logística.</summary>
public sealed record LogisticaOpcion(string Codigo, string Descripcion);

/// <summary>Chofer (MA_CHOFERES) para elegir en la guía.</summary>
public sealed class GuiaChofer
{
    public string Codigo { get; set; } = ""; public string Apellido { get; set; } = ""; public string Nombres { get; set; } = "";
    public bool Activo { get; set; }
    public string Nombre => Nombres.Length == 0 ? Apellido : $"{Apellido}, {Nombres}";
}

/// <summary>Vehículo (MA_VEHICULOS) para elegir en la guía, con su capacidad.</summary>
public sealed class GuiaVehiculo
{
    public string Patente { get; set; } = ""; public string Modelo { get; set; } = "";
    public decimal CapKilos { get; set; } public decimal CapM3 { get; set; }
    public string Nombre => Modelo.Length == 0 ? Patente : $"{Patente} · {Modelo}";
}

/// <summary>Datos que necesita la pantalla de guías de carga: listas y configuración de la base.</summary>
public sealed class GuiaContexto
{
    public string Unidad { get; set; } = "";
    /// <summary>TransporteCombustibles = SI: las guías llevan notas de pedido y se finalizan.</summary>
    public bool Combustibles { get; set; }
    /// <summary>UNIDADDEMEDIDA_BL vacía: los bultos son la cantidad de los comprobantes.</summary>
    public bool BultosPorCantidad { get; set; }
    public string ProximoNumero { get; set; } = "";
    public string Aviso { get; set; } = "";
    public IReadOnlyList<GuiaChofer> Choferes { get; set; } = [];
    public IReadOnlyList<GuiaVehiculo> Vehiculos { get; set; } = [];
    public IReadOnlyList<LogisticaOpcion> Unidades { get; set; } = [];
    public IReadOnlyList<LogisticaOpcion> Vendedores { get; set; } = [];
    /// <summary>Zonas de los clientes (MA_CUENTASADIC.ZONA), para «Mover a zona».</summary>
    public IReadOnlyList<string> Zonas { get; set; } = [];
}

/// <summary>Filtro de los comprobantes pendientes de reparto.</summary>
public sealed class GuiaFiltroPendientes
{
    public DateTime? Desde { get; set; } public DateTime? Hasta { get; set; }
    public string Chofer { get; set; } = "";
    /// <summary>Zona exacta o con comodín (* o %).</summary>
    public string Zona { get; set; } = "";
    public string Unidad { get; set; } = "";
    public string Texto { get; set; } = "";
    public List<string> Vendedores { get; set; } = [];
    /// <summary>Solo con TransporteCombustibles: notas de pedido en lugar de remitos y facturas.</summary>
    public bool NotasDePedido { get; set; }
}

/// <summary>Comprobante que se entrega con una guía: pendiente de reparto o ya aplicado.</summary>
public sealed class GuiaComprobante
{
    public string Tc { get; set; } = ""; public string Comprobante { get; set; } = ""; public int Complemento { get; set; }
    /// <summary>Es una entrega parcial (un complemento de stock) del comprobante.</summary>
    public bool Parcial { get; set; }
    /// <summary>El comprobante tiene entregas parciales pendientes: se eligen esas y no el comprobante entero.</summary>
    public bool TieneParciales { get; set; }
    public DateTime Fecha { get; set; } public DateTime? Entrega { get; set; }
    public string Cuenta { get; set; } = ""; public string Nombre { get; set; } = "";
    public string Domicilio { get; set; } = ""; public string Localidad { get; set; } = ""; public string Zona { get; set; } = "";
    public string Vendedor { get; set; } = ""; public string Deposito { get; set; } = ""; public string Destino { get; set; } = "";
    public string Condicion { get; set; } = "";
    public decimal Cantidad { get; set; } public decimal Kilos { get; set; } public decimal Bultos { get; set; } public decimal M3 { get; set; }
    public decimal Importe { get; set; }
    public decimal? Saldo { get; set; } public decimal? SaldoImporte { get; set; }
    /// <summary>Es un comprobante de compras (retiro de mercadería): no suma en los totales.</summary>
    public bool Compra { get; set; }
    /// <summary>Notas de pedido: los comprobantes (RM/FC) que ya la aplicaron.</summary>
    public string AplicadoEn { get; set; } = "";
    /// <summary>Guía abierta en la que ya está, al buscarlo para agregarlo.</summary>
    public string GuiaActual { get; set; } = "";
    /// <summary>Número de parada en el recorrido grabado de la guía; 0 si no tiene.</summary>
    public int Parada { get; set; }
    public GuiaComprobanteClave Clave => new(Tc, Comprobante, Complemento, Parcial);
}

public sealed record GuiaComprobanteClave(string Tc, string Comprobante, int Complemento, bool Parcial);

public sealed record GuiaZonaPendiente(string Zona, int Cantidad);
public sealed record GuiaPendientes(IReadOnlyList<GuiaComprobante> Filas, IReadOnlyList<GuiaZonaPendiente> Zonas, bool Truncado);
public sealed record GuiaTotales(int Comprobantes, decimal Kilos, decimal Bultos, decimal M3, decimal Importe);

public sealed class GuiaBorrador
{
    public DateTime Fecha { get; set; } = DateTime.Today;
    public string Chofer { get; set; } = ""; public string Vehiculo { get; set; } = "";
    public string Precinto { get; set; } = ""; public string Observaciones { get; set; } = "";
    public List<GuiaComprobanteClave> Comprobantes { get; set; } = [];
    /// <summary>El usuario aceptó sacar de otra guía abierta los comprobantes que agregó a mano.</summary>
    public bool MoverDeOtraGuia { get; set; }
}

public sealed record GuiaResultado(string Comprobante, int Cantidad);

public sealed class GuiaFiltro
{
    public DateTime? Desde { get; set; } public DateTime? Hasta { get; set; }
    /// <summary>abiertas, finalizadas, anuladas o vacío (todas).</summary>
    public string Estado { get; set; } = "abiertas";
    public string Chofer { get; set; } = ""; public string Vehiculo { get; set; } = ""; public string Texto { get; set; } = "";
    public int Pagina { get; set; } = 1; public int TamanoPagina { get; set; } = 50;
}

public class GuiaResumen
{
    public string Comprobante { get; set; } = ""; public DateTime Fecha { get; set; }
    public string Chofer { get; set; } = ""; public string NombreChofer { get; set; } = ""; public string Vehiculo { get; set; } = "";
    public string Precinto { get; set; } = ""; public string Observaciones { get; set; } = "";
    public DateTime? Finalizacion { get; set; } public bool Anulada { get; set; }
    public decimal Kilos { get; set; } public decimal Bultos { get; set; } public decimal M3 { get; set; }
    public int Cantidad { get; set; } public decimal Importe { get; set; }
    /// <summary>Cómo va el reparto ("En reparto · 3 de 8"), en la lista; vacío si el chofer no salió.</summary>
    public string Reparto { get; set; } = "";
    public string Estado => Anulada ? "Anulada" : Finalizacion is not null ? "Finalizada" : "Abierta";
    public bool Editable => !Anulada && Finalizacion is null;
}

public sealed record GuiaPagina(IReadOnlyList<GuiaResumen> Filas, int Total, int Pagina, int TotalPaginas);

public sealed class GuiaDetalle : GuiaResumen
{
    public decimal CapKilos { get; set; } public decimal CapM3 { get; set; }
    /// <summary>En orden de entrega si la guía tiene un recorrido grabado.</summary>
    public IReadOnlyList<GuiaComprobante> Comprobantes { get; set; } = [];
    public bool TieneRecorrido { get; set; }
}

// ── Recorrido ───────────────────────────────────────────────────────────────────────────────────

public sealed record GuiaPunto(double Lat, double Lng);
/// <summary>Un enlace a Google Maps con parte del recorrido.</summary>
public sealed record GuiaTramo(string Texto, string Url);
/// <summary>Un horario en que recibe un domicilio. Día 1 = lunes … 7 = domingo; horas en minutos desde la medianoche.</summary>
public sealed record GuiaHorario(int Dia, int Desde, int Hasta);
/// <summary>Hora estimada de una parada (null si no se puede calcular), minutos que espera a que abra y si queda fuera de horario.</summary>
public sealed record GuiaLlegada(int? Hora, int Espera, bool Fuera, string Motivo);
/// <summary>Estimación del recorrido: una llegada por parada, hora en que termina y kilómetros por calle.</summary>
public sealed record GuiaPlan(IReadOnlyList<GuiaLlegada> Llegadas, int Termina, double Km);

/// <summary>Una entrega del recorrido: un domicilio de un cliente, con todos sus comprobantes.</summary>
public sealed class GuiaParada
{
    public string Cuenta { get; set; } = ""; public string ClaveDomicilio { get; set; } = "";
    public string Nombre { get; set; } = ""; public string Domicilio { get; set; } = ""; public string Localidad { get; set; } = "";
    /// <summary>Lugar de entrega escrito en la ficha del cliente.</summary>
    public string LugarEntrega { get; set; } = "";
    public GuiaPunto? Punto { get; set; }
    /// <summary>La ubicación la confirmó una persona; si no, es aproximada.</summary>
    public bool Confirmada { get; set; }
    /// <summary>Es el domicilio de la ficha del cliente: al confirmarlo se graba también ahí.</summary>
    public bool Principal { get; set; }
    /// <summary>Se agregó a la guía después de grabar el recorrido.</summary>
    public bool Nueva { get; set; }
    /// <summary>La ubicación cambió y falta grabarla.</summary>
    public bool Modificada { get; set; }
    /// <summary>Conserva su posición al armar el recorrido.</summary>
    public bool Fija { get; set; }
    /// <summary>Minutos de descarga; null usa el valor general.</summary>
    public int? Minutos { get; set; }
    public string Indicaciones { get; set; } = "";
    /// <summary>Horarios en que recibe; vacío, a cualquier hora.</summary>
    public IReadOnlyList<GuiaHorario> Horarios { get; set; } = [];
    /// <summary>Cambiaron los horarios, los minutos o las indicaciones y falta grabarlos.</summary>
    public bool EntregaModificada { get; set; }
    /// <summary>Teléfono de la ficha del cliente, como está escrito.</summary>
    public string Telefono { get; set; } = "";
    /// <summary>Lo que marcó el chofer; null si todavía no pasó.</summary>
    public GuiaEntrega? Entrega { get; set; }
    public IReadOnlyList<GuiaComprobante> Comprobantes { get; set; } = [];
    public string Clave => $"{Cuenta}|{ClaveDomicilio}";
}

public sealed class GuiaSalida
{
    public string Domicilio { get; set; } = ""; public string Localidad { get; set; } = "";
    public GuiaPunto? Punto { get; set; }
    /// <summary>El vehículo vuelve al punto de salida.</summary>
    public bool Vuelve { get; set; } = true;
    /// <summary>Hora de salida, en minutos desde la medianoche.</summary>
    public int Hora { get; set; } = 480;
}

public sealed class GuiaRecorrido
{
    public GuiaDetalle Guia { get; set; } = new();
    public GuiaSalida Salida { get; set; } = new();
    public List<GuiaParada> Paradas { get; set; } = [];
    public bool Grabado { get; set; }
    /// <summary>Hay una salida habitual para proponer en las guías nuevas.</summary>
    public bool TieneSalidaHabitual { get; set; }
    /// <summary>Minutos de descarga por parada y km/h promedio, si no se dice otra cosa.</summary>
    public int MinutosParada { get; set; } = 10; public int Velocidad { get; set; } = 30;
    /// <summary>El chofer no puede marcar una entrega sin decir quién recibió.</summary>
    public bool RecibioObligatorio { get; set; }
    public bool BultosPorCantidad { get; set; }
    /// <summary>Clave de Google Maps cargada en esta base; vacía si usa la general.</summary>
    public string ClaveMapaPropia { get; set; } = "";
    /// <summary>Clave de Google Maps del servidor, para todas las bases.</summary>
    public string ClaveMapaGeneral { get; set; } = "";
    /// <summary>La que se usa para mostrar el mapa; vacía si no hay ninguna.</summary>
    public string ClaveMapa => ClaveMapaPropia.Length > 0 ? ClaveMapaPropia : ClaveMapaGeneral;
    /// <summary>Cómo va el reparto; null si no se compartió con el chofer.</summary>
    public GuiaSeguimiento? Seguimiento { get; set; }
    /// <summary>Celular del chofer, como está escrito en su ficha.</summary>
    public string CelularChofer { get; set; } = "";
}

/// <summary>Cómo le fue al chofer en una parada.</summary>
public sealed class GuiaEntrega
{
    public const string Si = "E", Parcial = "P", No = "N";
    public string Estado { get; set; } = "";
    /// <summary>Por qué no se entregó.</summary>
    public string Motivo { get; set; } = "";
    public string Recibio { get; set; } = ""; public string Observacion { get; set; } = "";
    public DateTime FechaHora { get; set; }
    /// <summary>Dónde estaba el teléfono al marcarla y con qué precisión, en metros.</summary>
    public GuiaPunto? Punto { get; set; } public int? Precision { get; set; }
    public string Texto => Estado switch { Si => "Entregada", Parcial => "Entregada en parte", No => "No entregada", _ => "" };
}

/// <summary>El reparto de una guía compartida con el chofer: cuándo salió, cuándo terminó y su última posición.</summary>
public sealed class GuiaSeguimiento
{
    public DateTime? Inicio { get; set; } public DateTime? Fin { get; set; }
    public GuiaPunto? Punto { get; set; } public DateTime? PosicionFecha { get; set; }
    /// <summary>Hora del servidor de datos al leerlo, para decir hace cuánto.</summary>
    public DateTime Ahora { get; set; }
    public bool EnCurso => Inicio is not null && Fin is null;
}

// ── Página del chofer (/{empresa}/reparto/{clave}) ──────────────────────────────────────────────

/// <summary>Un aviso del teléfono del chofer. Hace son los milisegundos que pasaron desde que ocurrió: pudo quedar esperando señal.</summary>
public sealed class RepartoEvento
{
    public const string Inicio = "inicio", Fin = "fin", Entrega = "entrega", Posicion = "posicion";
    public string Tipo { get; set; } = ""; public string Clave { get; set; } = ""; public string Estado { get; set; } = "";
    public string? Motivo { get; set; } public string? Recibio { get; set; } public string? Observacion { get; set; }
    public long Hace { get; set; }
    public double? Lat { get; set; } public double? Lng { get; set; } public double? Precision { get; set; }
}
public sealed class RepartoEnvio { public List<RepartoEvento>? Eventos { get; set; } }

public sealed class RepartoDatos
{
    public string Empresa { get; set; } = ""; public string Guia { get; set; } = ""; public string Fecha { get; set; } = ""; public string Chofer { get; set; } = ""; public string Vehiculo { get; set; } = "";
    public string Salida { get; set; } = "";
    /// <summary>Se puede marcar: la guía no está finalizada en la oficina.</summary>
    public bool Abierta { get; set; }
    public bool Iniciado { get; set; } public bool Terminado { get; set; }
    public bool RecibioObligatorio { get; set; }
    public IReadOnlyList<RepartoParada> Paradas { get; set; } = [];
}
public sealed class RepartoParada
{
    public string Clave { get; set; } = ""; public string Nombre { get; set; } = ""; public string Domicilio { get; set; } = ""; public string Lugar { get; set; } = "";
    public string Llega { get; set; } = ""; public string Recibe { get; set; } = ""; public string Indicaciones { get; set; } = "";
    public string Telefono { get; set; } = ""; public string Navegar { get; set; } = "";
    public string Comprobantes { get; set; } = ""; public decimal Bultos { get; set; } public decimal Kilos { get; set; }
    public string Estado { get; set; } = ""; public string Motivo { get; set; } = ""; public string Recibio { get; set; } = ""; public string Observacion { get; set; } = ""; public string Hora { get; set; } = "";
}

/// <summary>Reportes de la guía: los tres de FrmImpresion y la hoja de recorrido.</summary>
[Flags]
public enum GuiaReporte { Guia = 1, Consolidado = 2, CuentaCorriente = 4, Recorrido = 8 }

public sealed record GuiaArchivo(byte[] Contenido, string Nombre, string Tipo);

public sealed class GuiaArticulo
{
    public string Tc { get; set; } = ""; public string Comprobante { get; set; } = ""; public int Complemento { get; set; }
    public string Articulo { get; set; } = ""; public string Descripcion { get; set; } = ""; public string Unidad { get; set; } = "";
    public decimal Cantidad { get; set; } public decimal Bultos { get; set; } public decimal Kilos { get; set; } public decimal M3 { get; set; }
}

public sealed class GuiaCuentaCorriente
{
    public string Cuenta { get; set; } = ""; public string Nombre { get; set; } = "";
    public DateTime Fecha { get; set; } public DateTime? Vencimiento { get; set; }
    public string Tc { get; set; } = ""; public string Comprobante { get; set; } = "";
    public decimal Importe { get; set; } public decimal Saldo { get; set; }
}

// ── Maestros ────────────────────────────────────────────────────────────────────────────────────

/// <summary>Chofer (MA_CHOFERES), con los datos de MA_CHOF.frm.</summary>
public sealed class ChoferDatos
{
    public string Codigo { get; set; } = ""; public string Apellido { get; set; } = ""; public string Nombres { get; set; } = "";
    public string TipoDocumento { get; set; } = ""; public string Documento { get; set; } = "";
    public string LibretaSanitaria { get; set; } = "";
    public string Registro { get; set; } = ""; public DateTime? VencimientoRegistro { get; set; }
    public string Seguro { get; set; } = ""; public DateTime? VencimientoSeguro { get; set; }
    public string Domicilio { get; set; } = ""; public string Localidad { get; set; } = "";
    public string Vehiculo { get; set; } = "";
    public string CuentaProveedor { get; set; } = ""; public string ProveedorNombre { get; set; } = "";
    public string TelParticular { get; set; } = ""; public string TelCelular { get; set; } = "";
    public string Skycop { get; set; } = ""; public string Sap { get; set; } = ""; public string Movilink { get; set; } = "";
    public bool Activo { get; set; } = true; public bool Disponible { get; set; } = true;
}

/// <summary>Vehículo (MA_VEHICULOS), con los datos de MA_VEHIC.frm.</summary>
public sealed class VehiculoDatos
{
    public string Patente { get; set; } = ""; public string TipoVehiculo { get; set; } = ""; public string Marca { get; set; } = "";
    public string TipoNombre { get; set; } = ""; public string MarcaNombre { get; set; } = "";
    public string Modelo { get; set; } = ""; public int? Anio { get; set; }
    public string Vtv { get; set; } = ""; public DateTime? VencimientoVtv { get; set; }
    public string CedulaVerde { get; set; } = ""; public DateTime? VencimientoCedulaVerde { get; set; }
    public string Seguro { get; set; } = ""; public DateTime? VencimientoSeguro { get; set; }
    public string HabilitacionAlimentos { get; set; } = "";
    /// <summary>T tractor, S semi, C camión.</summary>
    public string Tipo { get; set; } = "C";
    public string SemiAsociado { get; set; } = "";
    public string CuentaProveedor { get; set; } = ""; public string ProveedorNombre { get; set; } = "";
    public bool CargaLateral { get; set; } public bool CargaFrontal { get; set; }
    public decimal? CapKilos { get; set; } public decimal? CapM3 { get; set; } public decimal? CapPallets { get; set; }
    public bool Disponible { get; set; } = true; public bool FlotaBase { get; set; } = true; public bool Publicidad { get; set; }
}

public sealed class LogisticaListas
{
    public IReadOnlyList<LogisticaOpcion> TiposDocumento { get; set; } = [];
    public IReadOnlyList<LogisticaOpcion> TiposVehiculo { get; set; } = [];
    public IReadOnlyList<LogisticaOpcion> Marcas { get; set; } = [];
    public IReadOnlyList<LogisticaOpcion> Vehiculos { get; set; } = [];
    public IReadOnlyList<LogisticaOpcion> Semis { get; set; } = [];
    public string ProximoChofer { get; set; } = "";
}
