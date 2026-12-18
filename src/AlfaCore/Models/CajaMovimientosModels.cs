namespace AlfaCore.Models;

/// <summary>
/// Las seis operaciones de «Movimientos de Caja y Banco» del Alfa Gestión (CyB.exe, FrmCyB). El tipo de comprobante de cada una sale de
/// TA_CONFIGURACION (EQU_CYB_*); todas se graban como un asiento en MV_ASIENTOS, dos renglones (debe y haber) por cada renglón cargado.
/// </summary>
public enum CajaOperacion
{
    /// <summary>«Débito Caja [E]»: entra plata a la caja (efectivo, tarjeta, documento o cheque de terceros) contra una imputación.</summary>
    IngresoCaja,
    /// <summary>«Crédito Caja [S]»: sale plata de la caja (efectivo… o un cheque de terceros de la cartera).</summary>
    EgresoCaja,
    /// <summary>«Depósito de Cheques»: cheques de terceros de la cartera al banco.</summary>
    DepositoCheques,
    /// <summary>«Débito Banco [E]»: entra plata a una cuenta bancaria.</summary>
    IngresoBanco,
    /// <summary>«Crédito Banco [S]»: sale plata de una cuenta bancaria (gastos, transferencias, débitos).</summary>
    EgresoBanco,
    /// <summary>«Emisión de Cheques»: cheque propio de una chequera.</summary>
    EmisionCheques
}

public sealed record CajaOperacionInfo(CajaOperacion Operacion, string Nombre, string ClaveConfiguracion, string Tc, string TcDescripcion, string Sucursal, string ProximoNumero, string Aviso)
{
    public bool Disponible => Aviso.Length == 0;
}

/// <summary>Cuenta del plan para la pantalla: medios de pago, bancos e imputaciones.</summary>
public sealed record CajaCuenta(string Codigo, string Descripcion, string MedioDePago, string TipoVista, string Moneda, bool CajaYBanco)
{
    public bool EsBancaria => TipoVista.Equals("BC", StringComparison.OrdinalIgnoreCase);
    /// <summary>Medio de pago de caja: efectivo, tarjeta, documento o cheques de terceros (no una cuenta bancaria).</summary>
    public bool EsMedioCaja => !EsBancaria && MedioDePago.ToUpperInvariant() is "EF" or "TJ" or "DC" or "CH";
    public bool EsChequesTerceros => !EsBancaria && MedioDePago.Equals("CH", StringComparison.OrdinalIgnoreCase);
    public bool EnMonedaExtranjera => Moneda.Trim() is not ("" or "1");
    public string Texto => $"{Codigo} · {Descripcion}";
}

public sealed record CajaChequera(int Id, string IdBanco, string Serie, long Desde, long Hasta, string CuentaBanco, string CuentaBancoDiferido);

public sealed record CajaOpcion(string Codigo, string Descripcion, string Unidad = "");

public sealed class CajaMovimientosContexto
{
    public IReadOnlyList<CajaOperacionInfo> Operaciones { get; set; } = [];
    public IReadOnlyList<CajaCuenta> Cuentas { get; set; } = [];
    /// <summary>Lista para el buscador de imputaciones (las cuentas que el usuario puede usar).</summary>
    public IReadOnlyList<AsientoCuenta> Imputaciones { get; set; } = [];
    public IReadOnlyList<ChequeraBanco> Bancos { get; set; } = [];
    public IReadOnlyList<CajaChequera> Chequeras { get; set; } = [];
    public IReadOnlyList<CajaOpcion> Unidades { get; set; } = [];
    public IReadOnlyList<CajaOpcion> Cajas { get; set; } = [];
    public IReadOnlyList<CompraCargaOpcion> Centros { get; set; } = [];
    public IReadOnlyList<AsientoCentroDefault> CentrosPorCuenta { get; set; } = [];
    public string Unidad { get; set; } = "";
    public string Caja { get; set; } = "";
    /// <summary>Administrador: puede cargar en otra unidad de negocio y otra caja (como FrmChange del legacy).</summary>
    public bool PuedeCambiarCaja { get; set; }
    public bool PuedeAnular { get; set; }
    public bool ChequesPorUnidad { get; set; }
    /// <summary>Cuentas título, para filtrar el listado por imputación (incluyen a sus cuentas hijas).</summary>
    public IReadOnlyList<AsientoCuenta> Titulos { get; set; } = [];
}

/// <summary>Archivo exportado del listado.</summary>
public sealed record CajaMovimientosArchivo(byte[] Contenido, string Nombre, string Tipo);

/// <summary>Datos de un cheque en un renglón.</summary>
public sealed class CajaCheque
{
    public string IdBanco { get; set; } = "";
    public string Serie { get; set; } = "";
    public string Numero { get; set; } = "";
    public DateTime? Vencimiento { get; set; }
    public int Clearing { get; set; } = 48;
    /// <summary>CUIT del librador (opcional, cheques que entran).</summary>
    public string Cuit { get; set; } = "";
    /// <summary>Cheque elegido de la cartera: número tal como está en la cartera («A-00123456»).</summary>
    public string NroCartera { get; set; } = "";
    /// <summary>Importe con que está en la cartera (se controla al grabar).</summary>
    public decimal ImporteCartera { get; set; }
    public string NroComprobante => NroCartera.Length > 0 ? NroCartera : $"{Serie.Trim().ToUpperInvariant()}-{Numero.Trim()}";
}

public sealed class CajaMovimientoRenglon
{
    /// <summary>Cuenta del medio de pago (caja, cheques de terceros) o la cuenta bancaria en las operaciones de banco.</summary>
    public string Medio { get; set; } = "";
    /// <summary>Contrapartida (columna Imputación del legacy).</summary>
    public string Imputacion { get; set; } = "";
    /// <summary>Importe en pesos.</summary>
    public decimal Importe { get; set; }
    /// <summary>Moneda extranjera: cantidad en la moneda de la cuenta y cotización (importe = cantidad × cotización).</summary>
    public decimal Cantidad { get; set; }
    public decimal Cotizacion { get; set; }
    public CajaCheque? Cheque { get; set; }
    /// <summary>Concepto del renglón (opcional; si falta, va el concepto del movimiento).</summary>
    public string Concepto { get; set; } = "";
    /// <summary>Centros de costo de la imputación.</summary>
    public List<AsientoCentro> Centros { get; set; } = [];
}

public sealed class CajaMovimientoBorrador
{
    public CajaOperacion Operacion { get; set; } = CajaOperacion.IngresoCaja;
    public DateTime Fecha { get; set; } = DateTime.Today;
    public string Detalle { get; set; } = "";
    public string Unidad { get; set; } = "";
    public string Caja { get; set; } = "";
    public List<CajaMovimientoRenglon> Renglones { get; set; } = [];
}

/// <summary>Un renglón de MV_ASIENTOS tal como se va a grabar (o como está grabado).</summary>
public sealed class CajaAsientoLinea
{
    public string Cuenta { get; set; } = "";
    public string CuentaNombre { get; set; } = "";
    public string Dh { get; set; } = "D";
    public decimal Importe { get; set; }
    public string Moneda { get; set; } = "1";
    public decimal Cotizacion { get; set; } = 1m;
    public string Detalle { get; set; } = "";
    public DateTime? Vencimiento { get; set; }
    public string IdBanco { get; set; } = "";
    public string Banco { get; set; } = "";
    public string NroCheque { get; set; } = "";
    public int? Clearing { get; set; }
    public bool ChPropio { get; set; }
    public string CuentaOrigen { get; set; } = "";
    public string CuentaDestino { get; set; } = "";
    public string Cuit { get; set; } = "";
    /// <summary>Lleva datos bancarios (IdBanco, clearing, ChPropio, cuentas origen/destino), como el legacy.</summary>
    public bool ConDatosBanco { get; set; }
    public List<AsientoCentro> Centros { get; set; } = [];
}

public sealed class CajaMovimientoPlan
{
    public string Tc { get; set; } = "";
    public string Comprobante { get; set; } = "";
    public DateTime Fecha { get; set; }
    public decimal Total { get; set; }
    public List<CajaAsientoLinea> Lineas { get; set; } = [];
    public List<string> Avisos { get; set; } = [];
}

public sealed class CajaMovimientoResultado
{
    public string Tc { get; set; } = "";
    public string Comprobante { get; set; } = "";
    public string Asiento { get; set; } = "";
    public decimal Total { get; set; }
    public AsientoClave? Clave { get; set; }
}

public sealed class CajaMovimientoFiltro
{
    public DateTime? Desde { get; set; }
    public DateTime? Hasta { get; set; }
    public string Texto { get; set; } = "";
    public string Caja { get; set; } = "";
    public string Unidad { get; set; } = "";
    /// <summary>Grupos de medio de pago (<see cref="CajaMedioGrupo"/>); vacía = todos.</summary>
    public List<string> Medios { get; set; } = [];
    /// <summary>Cuentas de medios de pago (caja, bancos, cartera…); vacía = todas.</summary>
    public List<string> Cuentas { get; set; } = [];
    /// <summary>Cuentas de imputación (contrapartida); una cuenta título incluye a todas las que empiezan con su código. Vacía = sin filtro.</summary>
    public List<string> Imputaciones { get; set; } = [];
    /// <summary>Las retenciones cuentan como medio de pago (si no, quedan como imputación).</summary>
    public bool IncluirRetenciones { get; set; }
    /// <summary>Trae, debajo de cada comprobante, las cuentas de imputación.</summary>
    public bool MostrarImputacion { get; set; }
    /// <summary>true = solo lo cargado en Movimientos de caja y bancos (EQU_CYB_*); false = todos los comprobantes con medios de pago.</summary>
    public bool SoloCajaYBancos { get; set; }
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = 50;
}

/// <summary>Agrupación de las cuentas de medios de pago para el listado y las tarjetas (por MEDIODEPAGO / TipoVista de MA_CUENTAS).</summary>
public sealed record CajaMedioGrupo(string Clave, string Nombre, string Icono);

/// <summary>Ingresos (debe) y egresos (haber) de un grupo de medios en el período filtrado.</summary>
public sealed class CajaMedioResumen
{
    public string Clave { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Icono { get; set; } = "";
    public decimal Ingresos { get; set; }
    public decimal Egresos { get; set; }
    public int Comprobantes { get; set; }
    public decimal Neto => Ingresos - Egresos;
}

public sealed class CajaMovimientoResumen
{
    public string Periodo { get; set; } = "";
    public int Mes { get; set; }
    public int Numero { get; set; }
    public string TipoReg { get; set; } = "";
    public DateTime Fecha { get; set; }
    public string Tc { get; set; } = "";
    public string Sucursal { get; set; } = "";
    public string NumeroCpte { get; set; } = "";
    public string Letra { get; set; } = "";
    public string Detalle { get; set; } = "";
    public decimal Total { get; set; }
    /// <summary>Entradas a cuentas de medios de pago (del medio filtrado, si hay filtro).</summary>
    public decimal Ingresos { get; set; }
    /// <summary>Salidas de cuentas de medios de pago (del medio filtrado, si hay filtro).</summary>
    public decimal Egresos { get; set; }
    /// <summary>Claves de los grupos de medios que mueve el comprobante, separadas por espacio.</summary>
    public string MediosClaves { get; set; } = "";
    public string Caja { get; set; } = "";
    public string Unidad { get; set; } = "";
    public string Usuario { get; set; } = "";
    /// <summary>Cuentas de imputación del comprobante (solo con <see cref="CajaMovimientoFiltro.MostrarImputacion"/>).</summary>
    public List<CajaImputacionLinea> Imputacion { get; set; } = [];
    public string Comprobante => $"{Sucursal}-{NumeroCpte} {Letra}".Trim();
    internal string ClaveTexto => $"{Periodo}|{Mes}|{Numero}|{TipoReg}|{Tc}|{Sucursal}|{NumeroCpte}|{Letra}";
    public AsientoClave Clave => new(Periodo, Mes, Numero, TipoReg, Tc, Sucursal, NumeroCpte, Letra);
}

/// <summary>Cuenta de imputación (contrapartida) de un comprobante: lo que no es medio de pago.</summary>
public sealed class CajaImputacionLinea
{
    public string Cuenta { get; set; } = "";
    public string Nombre { get; set; } = "";
    public decimal Debe { get; set; }
    public decimal Haber { get; set; }
}

public sealed class CajaMovimientoPagina
{
    public IReadOnlyList<CajaMovimientoResumen> Filas { get; set; } = [];
    /// <summary>Totales de todo lo filtrado (todas las páginas).</summary>
    public decimal TotalIngresos { get; set; }
    public decimal TotalEgresos { get; set; }
    /// <summary>Con filtro de imputación: debe menos haber de las cuentas de imputación filtradas.</summary>
    public decimal TotalImputado { get; set; }
    /// <summary>Totales por grupo de medio del período (con los filtros de período, unidad, caja y origen; sin el de medio ni el texto).</summary>
    public IReadOnlyList<CajaMedioResumen> Medios { get; set; } = [];
    public int Total { get; set; }
    public int Pagina { get; set; } = 1;
    public int TamanoPagina { get; set; } = 50;
    public int TotalPaginas => Math.Max(1, (Total + TamanoPagina - 1) / Math.Max(1, TamanoPagina));
}

public sealed class CajaMovimientoDetalle
{
    public AsientoClave Clave { get; set; } = new("", 0, 0, "");
    public DateTime Fecha { get; set; }
    public string Tc { get; set; } = "";
    public string Comprobante { get; set; } = "";
    public string Detalle { get; set; } = "";
    public string Caja { get; set; } = "";
    public string Unidad { get; set; } = "";
    public string Usuario { get; set; } = "";
    public DateTime? Grabado { get; set; }
    public decimal Total { get; set; }
    public List<CajaAsientoLinea> Lineas { get; set; } = [];
    public bool Anulable { get; set; }
    public string MotivoNoAnulable { get; set; } = "";
    public string Huella { get; set; } = "";
}

/// <summary>Cheque de terceros en cartera, para elegir en egresos y depósitos.</summary>
public sealed class CajaChequeCartera
{
    public string Cuenta { get; set; } = "";
    public string NroComprobante { get; set; } = "";
    public string IdBanco { get; set; } = "";
    public string Banco { get; set; } = "";
    public decimal Importe { get; set; }
    public DateTime? Vencimiento { get; set; }
    public int Clearing { get; set; }
    public DateTime Fecha { get; set; }
    public string Origen { get; set; } = "";
    public string CuentaOrigen { get; set; } = "";
    public string Detalle { get; set; } = "";
    public string Clave => $"{Cuenta}|{IdBanco}|{NroComprobante}|{Importe:0.00}";
}

/// <summary>Próximo cheque propio sugerido de una chequera.</summary>
public sealed record CajaProximoCheque(string IdBanco, string Serie, string Numero, string Aviso);
