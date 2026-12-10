namespace AlfaCore.Models;

/// <summary>Cuentas y reglas del asiento mensual de gastos e impuestos bancarios. Se guarda en TA_CONFIGURACION (CONCILIACION-GASTOS-BANCARIOS), separada de Alfa Gestión.</summary>
public sealed class ConciliacionGastosConfig
{
    /// <summary>Cuenta contable por concepto (claves de <c>ConciliacionGastosBancarios.Claves</c>).</summary>
    public Dictionary<string,string> Cuentas { get; set; }=[];
    public decimal AlicuotaIva { get; set; }=21m;
    public string Detalle { get; set; }="GASTOS E IMPUESTOS BANCARIOS";
    /// <summary>Textos propios de la base que identifican cada concepto en la descripción del extracto; se suman a los valores iniciales del sistema.</summary>
    public Dictionary<string,List<string>> Patrones { get; set; }=[];
    public string Cuenta(string clave)=>Cuentas.TryGetValue(clave,out var c) ? c.Trim() : "";
}
public sealed record ConciliacionGastosConcepto(string Clave,string Titulo,int Cantidad,decimal Importe);
public sealed record ConciliacionGastosMovimiento(long Id,string Huella,string Clave,decimal Importe);
public sealed record ConciliacionGastosCalculo(IReadOnlyList<ConciliacionGastosConcepto> Conceptos,decimal Total,
    IReadOnlyList<ConciliacionGastosMovimiento> Movimientos,IReadOnlyList<string> Errores,IReadOnlyList<string> Avisos,string Huella)
{
    public decimal Importe(string clave)=>Conceptos.FirstOrDefault(c=>c.Clave==clave)?.Importe ?? 0m;
}
public sealed record ConciliacionGastosPreparacion(long ImportacionId,string CuentaBanco,string CuentaBancoNombre,string CuitBanco,string CondIvaBanco,
    DateTime Desde,DateTime Hasta,DateTime FechaSugerida,ConciliacionGastosCalculo Calculo,ConciliacionGastosConfig Config,
    bool ConfigDesdeModelo,ConciliacionAsientoCatalogo Catalogo,string Tc="CC",bool ConfigDesdePlan=false);
/// <summary>Texto propuesto para reconocer un concepto del asiento de gastos. Origen: Reglas (sin IA) o IA. Cantidad/Importe/Ejemplos: lo que tomaría en este extracto.</summary>
public sealed record ConciliacionGastosPropuesta(string Origen,string Clave,string Titulo,string Patron,string Confianza,string Motivo,int Cantidad,decimal Importe,IReadOnlyList<string> Ejemplos);
/// <summary>Resultado de "Revisar con IA": propuestas validadas y los errores que quedarían si se aplican todas.</summary>
public sealed record ConciliacionGastosRevision(IReadOnlyList<ConciliacionGastosPropuesta> Propuestas,IReadOnlyList<string> ErroresConTodas,string Modelo,string Comentario);
/// <summary>Datos que se envían a la IA: los conceptos calculados, el error, los renglones reconocidos y los que no se reconocen.</summary>
public sealed record ConciliacionGastosIaContexto(decimal AlicuotaIva,IReadOnlyList<ConciliacionGastosConcepto> Conceptos,IReadOnlyList<string> Errores,
    IReadOnlyList<ConciliacionGastosIaFila> Reconocidos,IReadOnlyList<ConciliacionGastosIaFila> SinReconocer);
public sealed record ConciliacionGastosIaFila(DateTime Fecha,decimal Importe,string Detalle,string Concepto);
public sealed class ConciliacionGastosIaSalida
{
    public List<ConciliacionGastosIaPropuestaSalida?>? Propuestas { get; set; }
    public string? Comentario { get; set; }
}
public sealed class ConciliacionGastosIaPropuestaSalida
{
    public int Indice { get; set; }
    public string? Concepto { get; set; }
    public string? Patron { get; set; }
    public string? Confianza { get; set; }
    public string? Motivo { get; set; }
}
public sealed record ConciliacionGastosSolicitud(Guid Operacion,long ImportacionId,string Huella,DateTime Fecha,string Unidad,int Talonario,
    string Detalle,IReadOnlyDictionary<string,string> Cuentas,bool IncluirLibroIva=true);
