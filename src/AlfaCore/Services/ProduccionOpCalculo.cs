using System.Security.Cryptography;
using System.Text;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras de la orden de producción.</summary>
public static class ProduccionOpCalculo
{
    public static bool PuedeIniciar(OpEstado e) => e == OpEstado.Planificada;
    public static bool PuedeConfirmar(OpEstado e) => e is OpEstado.Planificada or OpEstado.EnProduccion;
    public static bool PuedeAnular(OpEstado e) => e is OpEstado.Planificada or OpEstado.EnProduccion;
    public static bool EstaAbierta(OpEstado e) => e is OpEstado.Planificada or OpEstado.EnProduccion;

    /// <summary>
    /// Depósito del movimiento de una orden: el del comprobante; si no tiene, DepositoDefault cuando es de la unidad
    /// (es donde descuentan las ventas); después uno de la unidad y por último DepositoDefault si es compartido.
    /// </summary>
    public static string Deposito(IReadOnlyList<StockMovimientoDeposito> depositos, string unidad, string delComprobante, string porDefecto)
    {
        if (delComprobante.Length > 0) return delComprobante;
        var defecto = depositos.FirstOrDefault(d => d.Codigo.Length > 0 && string.Equals(d.Codigo, porDefecto, StringComparison.OrdinalIgnoreCase));
        if (defecto is not null && (defecto.UnidadNegocio.Length == 0 || defecto.UnidadNegocio == unidad)) return defecto.Codigo;
        var deUnidad = depositos.Where(d => d.UnidadNegocio == unidad).OrderBy(d => d.Empresa.Length == 0 ? 0 : 1).FirstOrDefault();
        return deUnidad?.Codigo ?? (defecto is { Compartido: true } ? defecto.Codigo : "");
    }

    public static string Texto(OpEstado e) => e switch
    {
        OpEstado.Planificada => "Planificada",
        OpEstado.EnProduccion => "En producción",
        OpEstado.Confirmada => "Confirmada",
        _ => "Anulada"
    };

    /// <summary>
    /// Identificador de operación del motor de Movimientos de stock: es siempre el mismo para la misma orden y movimiento
    /// (ingreso / salida), así un reintento tras un corte no graba dos veces.
    /// </summary>
    public static Guid Operacion(int idOp, string movimiento)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"PROD_OP|{idOp}|{movimiento.ToUpperInvariant()}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>Cantidad que se confirma de una línea: la real si se informó, si no la planificada. Nunca negativa.</summary>
    public static decimal CantidadAConfirmar(OpLinea l) => Math.Max(l.CantidadReal ?? l.CantidadPlan, 0m);

    /// <summary>Diferencia porcentual de lo real contra lo planificado (0 si no había nada planificado).</summary>
    public static decimal PorcentajeDiferencia(decimal planificado, decimal real)
        => planificado <= 0m ? 0m : Math.Round((real - planificado) / planificado * 100m, 1);

    /// <summary>Texto de los insumos faltantes para pegar en un pedido de compra o un mensaje.</summary>
    public static string TextoFaltantes(IEnumerable<ProduccionPlanInsumo> insumos)
        => string.Join(Environment.NewLine, insumos.Where(i => !i.SeElabora && i.Falta > 0).OrderBy(i => i.Descripcion)
            .Select(i => $"{i.Articulo}\t{i.Descripcion}\t{Math.Round(i.Falta, 3).ToString(System.Globalization.CultureInfo.GetCultureInfo("es-AR"))}\t{i.Unidad}"));

    /// <summary>Merma o diferencia contra lo planificado (negativa = se produjo menos).</summary>
    public static decimal Diferencia(OpLinea l) => (l.CantidadReal ?? l.CantidadPlan) - l.CantidadPlan;
}
