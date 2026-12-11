using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras del tablero de pedidos: qué estado se ve y qué cambios manuales se permiten.</summary>
public static class PedidosTableroCalculo
{
    /// <summary>
    /// Anulado y Entregado salen del legacy (ANULADA / FINALIZADA). Para el resto vale el estado guardado; si la fecha
    /// de entrega ya pasó y el pedido no está Listo se muestra Atrasado.
    /// </summary>
    public static PedidoEstado EstadoVisible(bool anulada, bool finalizada, PedidoEstado guardado, DateTime? fechaEntrega, DateTime ahora)
    {
        if (anulada) return PedidoEstado.Anulado;
        if (finalizada) return PedidoEstado.Entregado;
        var activo = guardado is PedidoEstado.Planificado or PedidoEstado.EnProduccion or PedidoEstado.Listo ? guardado : PedidoEstado.Nuevo;
        if (activo != PedidoEstado.Listo && fechaEntrega is { } f && f < ahora) return PedidoEstado.Atrasado;
        return activo;
    }

    /// <summary>
    /// Estados que se pueden fijar a mano. Entregado y Anulado los marca el circuito de facturación / anulación del legacy,
    /// y Atrasado se calcula: desde acá no se escriben.
    /// </summary>
    public static bool EsEstadoManual(PedidoEstado e) => e is PedidoEstado.Nuevo or PedidoEstado.Planificado or PedidoEstado.EnProduccion or PedidoEstado.Listo;

    public static string Texto(PedidoEstado e) => e switch
    {
        PedidoEstado.Nuevo => "Nuevo",
        PedidoEstado.Planificado => "Planificado",
        PedidoEstado.EnProduccion => "En producción",
        PedidoEstado.Listo => "Listo",
        PedidoEstado.Entregado => "Entregado",
        PedidoEstado.Atrasado => "Atrasado",
        _ => "Anulado"
    };

    /// <summary>Orden de las columnas del tablero.</summary>
    public static int Orden(PedidoEstado e) => e switch
    {
        PedidoEstado.Atrasado => 0,
        PedidoEstado.Nuevo => 1,
        PedidoEstado.Planificado => 2,
        PedidoEstado.EnProduccion => 3,
        PedidoEstado.Listo => 4,
        PedidoEstado.Entregado => 5,
        _ => 6
    };

    /// <summary>Tope de pedidos que trae el tablero por consulta.</summary>
    public const int MaxPedidos = 300;
}
