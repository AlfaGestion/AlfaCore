using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Cálculo del asiento mensual de gastos e impuestos bancarios a partir de los movimientos importados del extracto.
/// Los totales coinciden con el resumen impositivo del banco (IVA, percepción, SIRCREB, impuesto a los débitos y créditos):
/// se suman los renglones del propio extracto, por lo que sirve para cualquier banco y formato de importación.
/// </summary>
internal static class ConciliacionGastosBancarios
{
    public const string Gastos="Gastos",IvaCredito="IvaCredito",IvaPercepcion="IvaPercepcion",Iibb="Iibb",Ganancias="Ganancias",Idc="Idc";
    /// <summary>Orden del asiento (Debe) y de la evaluación de patrones: lo más específico primero.</summary>
    public static readonly IReadOnlyList<string> Claves=[Gastos,IvaCredito,IvaPercepcion,Iibb,Ganancias,Idc];
    private static readonly string[] OrdenClasificacion=[IvaPercepcion,IvaCredito,Iibb,Ganancias,Idc,Gastos];
    public static readonly IReadOnlyDictionary<string,string> Titulos=new Dictionary<string,string>
    {
        [Gastos]="Comisiones y gastos bancarios",[IvaCredito]="IVA crédito fiscal",[IvaPercepcion]="IVA percepción",
        [Iibb]="Retención de Ingresos Brutos (SIRCREB)",[Ganancias]="Retención de Ganancias",[Idc]="Impuesto a los débitos y créditos"
    };
    /// <summary>Valores iniciales; un texto terminado en * coincide como prefijo de palabra.</summary>
    public static readonly IReadOnlyDictionary<string,string[]> PatronesIniciales=new Dictionary<string,string[]>
    {
        [IvaPercepcion]=["IVA PERCEPCION","PERCEPCION IVA","PERC IVA","PERCEP IVA","RG 2408"],
        [IvaCredito]=["IVA","I V A"],
        [Iibb]=["SIRCREB","RET IIBB","IIBB","ING BRUTOS","INGRESOS BRUTOS"],
        [Ganancias]=["RET GANANCIAS","RETENCION GANANCIAS","IMP GANANCIAS","RET GAN"],
        [Idc]=["IMP DB CR","DB CR BANCARIOS","25413","IMPUESTO AL CHEQUE","IMP DEBITOS Y CREDITOS","IMPUESTO DEBITOS Y CREDITOS","IMP CREDITOS Y DEBITOS","IMP CRED Y DEB"],
        // "COM MOV*" y "SOLICITUD ECHEQ*": Banco Patagonia abrevia la comisión por movimientos de caja y cobra la solicitud de eCheqs (con IVA).
        [Gastos]=["COMIS*","COM MOV*","MANTENIM*","EMISION ECHEQ","SOLICITUD ECHEQ*","GASTOS","GASTO"]
    };
    private static readonly HashSet<string> EstadosRegistrados=new(["Cobrado","Pagado","Registrado"],StringComparer.OrdinalIgnoreCase);

    public static string Normalizar(string texto)
    {
        var d=texto.Normalize(NormalizationForm.FormD);
        var sb=new StringBuilder(d.Length);
        var espacio=true;
        foreach(var ch in d)
        {
            if(CharUnicodeInfo.GetUnicodeCategory(ch)==UnicodeCategory.NonSpacingMark)continue;
            if(char.IsLetterOrDigit(ch)){sb.Append(char.ToUpperInvariant(ch));espacio=false;}
            else if(!espacio){sb.Append(' ');espacio=true;}
        }
        return sb.ToString().Trim();
    }

    internal static bool Coincide(string textoNormalizado,string patron)
    {
        var prefijo=patron.EndsWith('*');
        var nucleo=Normalizar(patron.TrimEnd('*'));
        if(nucleo.Length==0)return false;
        return (" "+textoNormalizado+" ").Contains(" "+nucleo+(prefijo ? "" : " "),StringComparison.Ordinal);
    }

    /// <summary>Concepto al que pertenece la descripción, o null si no es un gasto/impuesto bancario (transferencias, cheques, tarjetas).
    /// Los textos propios de la base se suman a los iniciales del sistema (no los reemplazan), para que las mejoras del sistema lleguen a todas las bases.</summary>
    public static string? Clasificar(string descripcion,ConciliacionGastosConfig config)
    {
        var texto=Normalizar(descripcion);
        foreach(var clave in OrdenClasificacion)
        {
            if(PatronesIniciales[clave].Any(p=>Coincide(texto,p)))return clave;
            if(config.Patrones.TryGetValue(clave,out var propios)&&propios.Any(p=>Coincide(texto,p)))return clave;
        }
        return null;
    }

    /// <summary>Texto propuesto para reconocer una descripción: sus palabras hasta la primera con números (fechas, cuentas, comprobantes), como máximo cuatro.</summary>
    public static string? PatronDe(string descripcion)
    {
        var palabras=Normalizar(descripcion).Split(' ',StringSplitOptions.RemoveEmptyEntries).TakeWhile(p=>!p.Any(char.IsDigit)).Take(4).ToArray();
        var patron=string.Join(' ',palabras);
        return patron.Replace(" ","").Length>=4 ? patron : null;
    }

    /// <summary>Copia de la configuración con textos agregados (sin repetir los que ya reconoce).</summary>
    public static ConciliacionGastosConfig ConPatrones(ConciliacionGastosConfig config,IEnumerable<(string Clave,string Patron)> agregar)
    {
        var patrones=config.Patrones.ToDictionary(x=>x.Key,x=>x.Value.ToList());
        foreach(var (clave,patron) in agregar)
        {
            var texto=patron.Trim().ToUpperInvariant();
            if(!Claves.Contains(clave)||texto.Length==0)continue;
            if(!patrones.TryGetValue(clave,out var lista))patrones[clave]=lista=[];
            if(!lista.Contains(texto,StringComparer.Ordinal)&&!PatronesIniciales[clave].Contains(texto,StringComparer.Ordinal))lista.Add(texto);
        }
        return new(){Cuentas=new(config.Cuentas),AlicuotaIva=config.AlicuotaIva,Detalle=config.Detalle,Patrones=patrones};
    }

    /// <summary>
    /// Propuestas sin IA: los bancos debitan el IVA en el renglón siguiente al gasto que lo genera. Si un renglón de IVA crédito
    /// es la alícuota de un débito anterior del mismo día que no se reconoce como gasto, ese débito es un gasto bancario.
    /// </summary>
    public static IReadOnlyList<ConciliacionGastosPropuesta> ProponerPorIva(IReadOnlyList<ConciliacionFilaBanco> movimientos,ConciliacionGastosConfig config)
    {
        var orden=movimientos.OrderBy(m=>m.Id).ToList();
        var candidatos=new List<(ConciliacionFilaBanco Fila,string Patron)>();
        for(var i=0;i<orden.Count;i++)
        {
            var iva=orden[i];
            if(iva.Importe>=0||!Pendiente(iva)||Clasificar(iva.Detalle,config)!=IvaCredito)continue;
            for(var j=i-1;j>=0&&j>=i-3;j--)
            {
                var gasto=orden[j];
                if(gasto.Fecha.Date!=iva.Fecha.Date)break;
                if(gasto.Importe>=0||!Pendiente(gasto))continue;
                var clave=Clasificar(gasto.Detalle,config);
                if(clave==Gastos)break; // ese IVA ya tiene su gasto
                if(clave is not null)continue;
                if(Math.Abs(decimal.Round(-gasto.Importe*config.AlicuotaIva/100m,2,MidpointRounding.AwayFromZero)+iva.Importe)>0.05m)continue;
                if(PatronDe(gasto.Detalle) is { } patron&&!candidatos.Any(c=>c.Fila.Id==gasto.Id))candidatos.Add((gasto,patron));
                break;
            }
        }
        return candidatos.GroupBy(c=>c.Patron).Select(g=>Propuesta("Reglas",Gastos,g.Key,"Alta",
            $"Cada débito tiene a continuación un renglón de IVA del {config.AlicuotaIva:0.##}% de su importe.",movimientos,config)).ToList();
    }

    /// <summary>Propuesta con los movimientos pendientes y aún no reconocidos que tomaría el texto en este extracto.</summary>
    public static ConciliacionGastosPropuesta Propuesta(string origen,string clave,string patron,string confianza,string motivo,IEnumerable<ConciliacionFilaBanco> movimientos,ConciliacionGastosConfig config)
    {
        var tomados=movimientos.Where(m=>m.Importe!=0&&Pendiente(m)&&Clasificar(m.Detalle,config) is null&&Coincide(Normalizar(m.Detalle),patron)).ToList();
        return new(origen,clave,Titulos[clave],patron,confianza,motivo,tomados.Count,-tomados.Sum(m=>m.Importe),
            tomados.Select(m=>m.Detalle.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList());
    }

    /// <summary>Movimientos del extracto pendientes que ningún texto reconoce: lo que puede faltar en el asiento.</summary>
    public static IReadOnlyList<ConciliacionFilaBanco> SinClasificar(IEnumerable<ConciliacionFilaBanco> movimientos,ConciliacionGastosConfig config)
        =>movimientos.Where(m=>m.Importe!=0&&Pendiente(m)&&Clasificar(m.Detalle,config) is null).OrderBy(m=>m.Id).ToList();

    private static bool Pendiente(ConciliacionFilaBanco m)=>!m.ConciliacionId.HasValue&&!EstadosRegistrados.Contains(m.Registracion);

    /// <param name="forzados">Concepto elegido a mano por movimiento; prevalece sobre el reconocimiento por texto.</param>
    public static ConciliacionGastosCalculo Calcular(IEnumerable<ConciliacionFilaBanco> movimientos,ConciliacionGastosConfig config,decimal tolerancia,
        IReadOnlyDictionary<long,string>? forzados=null)
    {
        var errores=new List<string>();var avisos=new List<string>();var incluidos=new List<ConciliacionGastosMovimiento>();
        int conciliados=0,devoluciones=0;decimal devuelto=0;
        foreach(var m in movimientos.OrderBy(m=>m.Id))
        {
            var clave=forzados?.GetValueOrDefault(m.Id) ?? Clasificar(m.Detalle,config);
            if(clave is null)continue;
            if(m.ConciliacionId.HasValue||EstadosRegistrados.Contains(m.Registracion)){conciliados++;continue;}
            // Una devolución (crédito) descuenta del concepto: el importe neto es el que informa el resumen del banco.
            if(m.Importe>0){devoluciones++;devuelto+=m.Importe;}
            incluidos.Add(new(m.Id,m.Huella,clave,-m.Importe));
        }
        if(conciliados>0)avisos.Add($"{conciliados} movimientos de gastos ya estaban conciliados o registrados y no se incluyen.");
        if(devoluciones>0)avisos.Add($"{devoluciones} devoluciones por {Dinero(devuelto)} se descontaron de sus conceptos.");
        var conceptos=Claves.Select(c=>new ConciliacionGastosConcepto(c,Titulos[c],incluidos.Count(i=>i.Clave==c),incluidos.Where(i=>i.Clave==c).Sum(i=>i.Importe))).ToList();
        var total=conceptos.Sum(c=>c.Importe);
        var neto=conceptos.First(c=>c.Clave==Gastos).Importe;var iva=conceptos.First(c=>c.Clave==IvaCredito).Importe;
        if(total<=0)errores.Add("No hay gastos ni impuestos bancarios pendientes en este extracto.");
        else
        {
            var esperado=decimal.Round(neto*config.AlicuotaIva/100m,2,MidpointRounding.AwayFromZero);
            if(Math.Abs(iva-esperado)>tolerancia)
                errores.Add($"El IVA del extracto ({Dinero(iva)}) no corresponde al {config.AlicuotaIva:0.##}% de los gastos ({Dinero(neto)}; esperado {Dinero(esperado)}). Revisá qué movimientos se clasificaron como gasto.");
        }
        var huella=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",incluidos.Select(i=>$"{i.Id}:{i.Huella}:{i.Clave}"))))).ToLowerInvariant();
        return new(conceptos,total,incluidos,errores,avisos,huella);
    }

    /// <summary>Campos del Libro de IVA Compras que van en el renglón del banco, igual que el asiento de liquidación de Alfa Gestión.</summary>
    public sealed record LibroIva(decimal NetoGravado,decimal NetoNoGravado,decimal Alicuota,decimal Iva,decimal PercepcionIva,decimal PercepcionIibb,decimal PercepcionGanancias,decimal Total);

    /// <summary>Si el asiento tiene IVA crédito, percepciones o retenciones, va al Libro de IVA Compras por defecto (como en Asientos); si no, es opcional.</summary>
    public static bool UsaLibroIva(ConciliacionGastosCalculo c)=>c.Importe(IvaCredito)>0||c.Importe(IvaPercepcion)>0||c.Importe(Iibb)>0||c.Importe(Ganancias)>0;

    public static LibroIva ArmarLibroIva(ConciliacionGastosCalculo c,ConciliacionGastosConfig config)=>
        new(c.Importe(Gastos),c.Importe(Idc),c.Importe(IvaCredito)>0 ? config.AlicuotaIva : 0m,c.Importe(IvaCredito),
            c.Importe(IvaPercepcion),c.Importe(Iibb),c.Importe(Ganancias),c.Total);

    /// <summary>Renglones del Debe en orden contable; los conceptos sin importe no generan renglón.</summary>
    public static IReadOnlyList<ConciliacionAsientoLinea> LineasDebe(ConciliacionGastosCalculo c,IReadOnlyDictionary<string,string> cuentas)
    {
        var lineas=new List<ConciliacionAsientoLinea>();
        foreach(var clave in Claves)
        {
            var importe=c.Importe(clave);
            if(importe<=0)continue;
            if(!cuentas.TryGetValue(clave,out var cuenta)||string.IsNullOrWhiteSpace(cuenta))
                throw new InvalidOperationException($"Falta la cuenta contable de «{Titulos[clave]}».");
            lineas.Add(new(cuenta.Trim(),importe));
        }
        return lineas;
    }

    public sealed record ModeloFila(string Cuenta,string Descripcion,string DebeHaber,decimal Alicuota);

    /// <summary>Propone la cuenta de cada concepto a partir de las filas de un asiento modelo, por su descripción. Solo se usa la primera vez.</summary>
    public static Dictionary<string,string> SugerirCuentas(IEnumerable<ModeloFila> filas)
    {
        var resultado=new Dictionary<string,string>();
        foreach(var f in filas.Where(f=>f.DebeHaber.Trim()=="D"))
        {
            var d=Normalizar(f.Descripcion);var cuenta=f.Cuenta.Trim();
            var iva=Palabra(d,"IVA")||Palabra(d,"I V A");
            string? clave=null;
            if(iva&&(d.Contains("RETENC")||d.Contains("PERCEP")))clave=IvaPercepcion;
            else if(iva)clave=IvaCredito;
            else if(d.Contains("INGRESOS BRUTOS")||d.Contains("ING BRUTOS")||Palabra(d,"IIBB"))clave=Iibb;
            else if(d.Contains("GANANCIA"))clave=Ganancias;
            else if(Palabra(d,"IDC")||d.Contains("DEB CRED")||d.Contains("25413")||(d.Contains("DEBITO")&&d.Contains("CREDITO")))clave=Idc;
            else if(d.Contains("GASTO")||d.Contains("COMISION")||f.Alicuota>0)clave=Gastos;
            if(clave is not null&&!resultado.ContainsKey(clave))resultado[clave]=cuenta;
        }
        return resultado;
    }

    private static string Compacto(string? t)=>new string(Normalizar(t??"").Where(char.IsLetterOrDigit).ToArray());
    private static bool Activo(ConciliacionAsientoCuenta c)=>c.Codigo.TrimStart().StartsWith('1')||Compacto(c.Rubro).Contains("ACTIVO");

    /// <summary>
    /// Propone la cuenta de cada concepto buscando en el plan de cuentas: gastos y el impuesto a los débitos y créditos por nombre;
    /// IVA crédito fiscal, IVA percepción, IIBB y ganancias solo en cuentas del activo (son saldos a favor). Dentro de cada concepto, la primera por código.
    /// Si no hay una cuenta adecuada, el concepto queda sin proponer.
    /// </summary>
    public static Dictionary<string,string> SugerirCuentasDelPlan(IEnumerable<ConciliacionAsientoCuenta> cuentas)
    {
        var lista=cuentas.Select(c=>(Cuenta:c,N:Compacto(c.Descripcion))).OrderBy(x=>x.Cuenta.Codigo,StringComparer.Ordinal).ToList();
        string? Primera(Func<(ConciliacionAsientoCuenta Cuenta,string N),bool> f)=>lista.Where(f).Select(x=>x.Cuenta.Codigo).FirstOrDefault();
        var r=new Dictionary<string,string>();
        void Poner(string clave,string? cuenta){ if(!string.IsNullOrEmpty(cuenta)) r[clave]=cuenta; }
        Poner(Gastos,Primera(x=>x.N.Contains("GASTOSBANCARIOS")||x.N.Contains("COMISIONESBANCARIAS")));
        Poner(IvaCredito,ConciliacionBancariaService.SugerirCuentaIvaCredito(lista.Select(x=>x.Cuenta)));
        Poner(IvaPercepcion,Primera(x=>Activo(x.Cuenta)&&x.N.Contains("IVA")&&(x.N.Contains("RETENCION")||x.N.Contains("PERCEPCION"))&&!x.N.Contains("DEBITO")));
        Poner(Iibb,Primera(x=>Activo(x.Cuenta)&&(x.N.Contains("INGRESOSBRUTOS")||x.N.Contains("IIBB")||x.N.Contains("SIRCREB"))));
        Poner(Ganancias,Primera(x=>Activo(x.Cuenta)&&x.N.Contains("GANANCIA")&&(x.N.Contains("RETENCION")||x.N.Contains("PERCEPCION"))));
        Poner(Idc,Primera(x=>x.N.Contains("DEBITOCREDITO")||x.N.Contains("25413")||x.N.StartsWith("IDC")));
        return r;
    }

    private static bool Palabra(string normalizado,string palabra)=>(" "+normalizado+" ").Contains(" "+palabra+" ",StringComparison.Ordinal);

    private static string Dinero(decimal v)=>v.ToString("N2",CultureInfo.GetCultureInfo("es-AR"));
}
