using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas sin base de datos de la bandeja «Administrativo bancario».</summary>
internal static class ConciliacionBandejaReglas
{
    public sealed record Fila(long Id,string Cuenta,DateTime Fecha,decimal Importe,string Descripcion,string Categoria,string Regla,string ContraparteCuit="");

    /// <summary>Evidencia: hay prueba de que es un traspaso propio y se excluye. Posible: solo parece; queda como dudoso.</summary>
    public sealed record Traspaso(bool Evidencia,string Motivo);

    // Textos con los que el propio banco declara que el movimiento es entre cuentas del titular.
    private static readonly string[] TextosPropios=["BANKING PROPIA","CTAS PROPIAS","CUENTAS PROPIAS","CUENTA PROPIA","TRANSF PROPIA","INMED CP"];
    // Palabras que indican un movimiento de dinero entre cuentas (no un débito de impuestos que cita el CUIT del titular).
    private static readonly string[] TextosTransferencia=["TRANSF*","TRF*","DEBIN","CVU","CBU","DINERO RETIRADO","RETIRO*","COBERTURA","AHORRO"];

    public static bool PareceTransferencia(string descripcion)
    {
        var texto=ConciliacionGastosBancarios.Normalizar(descripcion);
        return TextosTransferencia.Any(p=>ConciliacionGastosBancarios.Coincide(texto,p));
    }

    /// <summary>CUIT/CUIL (11 dígitos) propios dentro del texto o de la contraparte.</summary>
    public static string? CuitPropio(Fila f,IReadOnlyCollection<string> propios)
    {
        var contraparte=new string(f.ContraparteCuit.Where(char.IsAsciiDigit).ToArray());
        if(propios.Contains(contraparte))return contraparte;
        return Regex.Matches(f.Descripcion,@"(?<!\d)\d{11}(?!\d)").Select(m=>m.Value).FirstOrDefault(propios.Contains);
    }

    /// <summary>
    /// Devuelve null si nada indica un traspaso. <paramref name="otros"/> son los movimientos de las demás cuentas propias,
    /// para buscar la contrapartida (mismo importe, sentido opuesto, hasta <paramref name="dias"/> días).
    /// </summary>
    public static Traspaso? Evaluar(Fila f,IReadOnlyCollection<Fila> otros,IReadOnlyCollection<string> cuitsPropios,int dias)
    {
        var marcado=f.Categoria=="TransferenciaInterna";
        if(marcado&&f.Regla=="MANUAL")return new(true,"Marcado a mano como transferencia entre cuentas propias.");
        var texto=ConciliacionGastosBancarios.Normalizar(f.Descripcion);
        if(TextosPropios.FirstOrDefault(p=>ConciliacionGastosBancarios.Coincide(texto,p)) is { } propio)
            return new(true,$"El banco lo describe como movimiento entre cuentas propias («{propio.ToLowerInvariant()}»).");
        var transferencia=marcado||PareceTransferencia(f.Descripcion);
        if(!transferencia)return null;
        if(CuitPropio(f,cuitsPropios) is { } cuit)return new(true,$"La contraparte es un CUIT propio ({cuit}).");
        var espejos=otros.Where(o=>o.Cuenta!=f.Cuenta&&o.Importe==-f.Importe&&Math.Abs((o.Fecha.Date-f.Fecha.Date).TotalDays)<=dias
            &&(o.Categoria=="TransferenciaInterna"||PareceTransferencia(o.Descripcion))).ToList();
        if(espejos.Count>0&&(marcado||CuitPropio(espejos[0],cuitsPropios) is not null))
            return new(true,$"Tiene la contrapartida en otra cuenta propia: movimiento #{espejos[0].Id} del {espejos[0].Fecha:dd/MM/yyyy} por el mismo importe.");
        if(espejos.Count>0)
            return new(false,$"Posible traspaso: en otra cuenta propia hay un movimiento opuesto del mismo importe (#{espejos[0].Id}, {espejos[0].Fecha:dd/MM/yyyy}).");
        return marcado ? new(false,"Una regla lo clasificó como transferencia interna, pero no hay CUIT propio ni contrapartida en otra cuenta: puede ser un pago o un cobro.") : null;
    }

    /// <summary>Concepto de gasto o impuesto bancario, o null. Una transferencia cuyo motivo dice «gastos» no es un gasto del banco.</summary>
    public static string? Concepto(Fila f,ConciliacionGastosConfig config)
    {
        // Un ingreso que es cobranza o traspaso nunca es una devolución de gastos.
        if(f.Importe==0||(f.Importe>0&&f.Categoria is "Cobranza" or "TransferenciaInterna"))return null;
        var clave=ConciliacionGastosBancarios.Clasificar(f.Descripcion,config);
        if(clave==ConciliacionGastosBancarios.Gastos&&PareceTransferencia(f.Descripcion)
            &&ConciliacionGastosBancarios.Normalizar(f.Descripcion).StartsWith("TRANSF",StringComparison.Ordinal))return null;
        return clave;
    }
}
