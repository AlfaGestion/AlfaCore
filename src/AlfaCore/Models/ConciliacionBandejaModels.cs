namespace AlfaCore.Models;

/// <summary>Grupo de la bandeja «Administrativo bancario». El orden es el de presentación.</summary>
public enum BandejaGrupo { Vincular, CobranzaNueva, GastosImpuestos, Dudoso, Traspaso, Excluido }

/// <summary>Qué pidió corregir el usuario sobre un movimiento. Vive solo en la pantalla: la simulación no graba.</summary>
public enum BandejaAccion { Excluir, Traspaso, NoTraspaso, Gasto, Cobranza, Recibo }

public sealed record ConciliacionBandejaFiltro(DateTime Desde,DateTime Hasta,string Cuenta="");

public sealed record ConciliacionBandejaCorreccion(long MovimientoId,BandejaAccion Accion,string Concepto="",string Cliente="",
    IReadOnlyList<CobranzaAplicacion>? Aplicaciones=null,string Recibo="",string Motivo="");

/// <summary>Recibo ya registrado en Alfa que puede corresponder al movimiento. Clave: comprobante + asiento.</summary>
public sealed record ConciliacionBandejaRecibo(string Clave,string Tc,string Comprobante,DateTime Fecha,decimal Importe,string Cliente,string Nombre,
    bool EnCuentaBanco,ConciliacionAsientoClave Asiento)
{
    public string Display=>$"{Tc} {Comprobante} · {Fecha:dd/MM/yyyy} · {Importe.ToString("N2",System.Globalization.CultureInfo.GetCultureInfo("es-AR"))}";
}

public sealed record ConciliacionBandejaFactura(int FacturaId,string Display,string Unidad,decimal Saldo,decimal Aplicado);

public sealed record ConciliacionBandejaItem
{
    public long MovimientoId { get; init; }
    public string Huella { get; init; }="";
    public DateTime Fecha { get; init; }
    public string Cuenta { get; init; }="";
    public string CuentaNombre { get; init; }="";
    public string Descripcion { get; init; }="";
    public string Referencia { get; init; }="";
    public decimal Importe { get; init; }
    public BandejaGrupo Grupo { get; init; }
    public string Motivo { get; init; }="";
    public string Cliente { get; init; }="";
    public string ClienteNombre { get; init; }="";
    public string Unidad { get; init; }="";
    public string Concepto { get; init; }="";
    public IReadOnlyList<ConciliacionBandejaRecibo> Recibos { get; init; }=[];
    public IReadOnlyList<ConciliacionBandejaFactura> Facturas { get; init; }=[];
    /// <summary>Facturas pendientes del cliente, para corregir la propuesta.</summary>
    public IReadOnlyList<ConciliacionBandejaFactura> Pendientes { get; init; }=[];
    public bool Corregido { get; init; }
}

public sealed record ConciliacionBandejaRenglon(string Concepto,string Titulo,string Cuenta,string CuentaNombre,int Movimientos,decimal Importe);

/// <summary>Un asiento propuesto de gastos e impuestos: una cuenta bancaria en un mes.</summary>
public sealed record ConciliacionBandejaGastos(string Cuenta,string CuentaNombre,int Anio,int Mes,string Tc,decimal Total,
    IReadOnlyList<ConciliacionBandejaRenglon> Renglones,IReadOnlyList<long> Movimientos,IReadOnlyList<string> Errores,IReadOnlyList<string> Avisos);

public sealed record ConciliacionBandejaSimulacion(ConciliacionBandejaFiltro Filtro,IReadOnlyList<ConciliacionBandejaItem> Items,
    IReadOnlyList<ConciliacionBandejaGastos> Gastos,int YaRegistrados,IReadOnlyList<string> CuitsPropios,IReadOnlyList<string> Avisos,DateTime Generada)
{
    public int Cantidad(BandejaGrupo grupo)=>Items.Count(i=>i.Grupo==grupo);
    public decimal Importe(BandejaGrupo grupo)=>Items.Where(i=>i.Grupo==grupo).Sum(i=>i.Importe);
}
