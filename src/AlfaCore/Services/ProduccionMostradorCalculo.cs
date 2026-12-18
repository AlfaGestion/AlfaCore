using AlfaCore.Models;

namespace AlfaCore.Services;

public enum MetodoMostrador
{
    /// <summary>Venta de mostrador (sin encargos) del mismo evento del año anterior.</summary>
    EventoMostrador = 0,
    /// <summary>Promedio de los últimos días equivalentes, sin encargos.</summary>
    Promedio = 1,
    /// <summary>Venta total del mismo evento (incluye encargos): el mostrador es lo que falta para llegar al objetivo.</summary>
    ObjetivoTotal = 2
}

/// <summary>Reglas puras de la planificación de mostrador (pantalla «Planificar mostrador» del plan de producción).</summary>
public static class ProduccionMostradorCalculo
{
    public static decimal Referencia(ProduccionMostradorFila f, MetodoMostrador metodo) => metodo switch
    {
        MetodoMostrador.Promedio => f.BasePromedio,
        MetodoMostrador.ObjetivoTotal => f.BaseTotalEvento,
        _ => f.BaseEvento
    };

    /// <summary>Mostrador previsto: la referencia por el nivel de venta (%); con objetivo total, lo que falta después de los encargos.</summary>
    public static decimal Previsto(ProduccionMostradorFila f, MetodoMostrador metodo, decimal nivelPorCiento)
    {
        var objetivo = Math.Round(Math.Max(Referencia(f, metodo), 0m) * Math.Max(nivelPorCiento, 0m) / 100m, MidpointRounding.AwayFromZero);
        return metodo == MetodoMostrador.ObjetivoTotal ? ProduccionPlanCalculo.MostradorHastaObjetivo(objetivo, f.Encargos) : objetivo;
    }

    /// <summary>Fabricar = encargos + mostrador previsto − stock aplicable (mínimo cero), redondeado hacia arriba a la tanda.</summary>
    public static decimal Fabricar(ProduccionMostradorFila f, MetodoMostrador metodo, decimal nivelPorCiento)
        => ProduccionPlanCalculo.AProducir(
            Math.Max(Math.Max(f.Encargos, 0m) + Previsto(f, metodo, nivelPorCiento) - Math.Max(f.Stock, 0m), 0m), f.Tanda);
}
