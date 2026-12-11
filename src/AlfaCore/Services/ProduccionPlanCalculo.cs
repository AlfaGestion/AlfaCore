namespace AlfaCore.Services;

/// <summary>Reglas puras del plan de producción (docs/produccion/PLAN.md, sección 3).</summary>
public static class ProduccionPlanCalculo
{
    /// <summary>
    /// Necesidad = pedidos + venta esperada + mínimo − stock − OP pendientes. Un stock negativo no está ordenado:
    /// se toma como 0 para no pedir fabricar de más por un faltante contable.
    /// </summary>
    public static decimal Necesidad(decimal pedidos, decimal ventaEsperada, decimal minimo, decimal stock, decimal opPendientes)
    {
        var n = Math.Max(pedidos, 0m) + Math.Max(ventaEsperada, 0m) + Math.Max(minimo, 0m) - Math.Max(stock, 0m) - Math.Max(opPendientes, 0m);
        return n > 0m ? n : 0m;
    }

    /// <summary>Redondea hacia arriba a un múltiplo de la tanda (sin tanda, a la unidad entera).</summary>
    public static decimal AProducir(decimal necesidad, decimal tanda)
    {
        if (necesidad <= 0m) return 0m;
        if (tanda > 0m) return Math.Ceiling(necesidad / tanda) * tanda;
        return Math.Ceiling(necesidad);
    }

    /// <summary>Venta esperada: unidades de las últimas N semanas en el mismo día de la semana, sobre N.</summary>
    public static decimal VentaEsperada(decimal unidadesMismoDia, int semanas)
        => semanas > 0 ? Math.Round(Math.Max(unidadesMismoDia, 0m) / semanas, 2) : 0m;
}
