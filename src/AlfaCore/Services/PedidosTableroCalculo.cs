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
        var activo = guardado == PedidoEstado.Facturada
            ? PedidoEstado.Listo
            : guardado is PedidoEstado.Planificado or PedidoEstado.EnProduccion or PedidoEstado.Listo ? guardado : PedidoEstado.Nuevo;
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
        PedidoEstado.EnProduccion => "En preparación",
        PedidoEstado.Listo => "Listo",
        PedidoEstado.Entregado => "Entregado",
        PedidoEstado.Atrasado => "Atrasado",
        PedidoEstado.Facturada => "Facturada",
        _ => "Anulado"
    };

    /// <summary>
    /// Columna del tablero donde va el pedido. Atrasado no es una columna sino una marca en la tarjeta, para que un
    /// pedido vencido se pueda seguir moviendo de Nuevo a Planificado, En preparación o Listo.
    /// Los anulados comparten columna con los entregados.
    /// </summary>
    public static PedidoEstado Columna(PedidoTablero p)
    {
        if (p.Anulada || p.Finalizada) return PedidoEstado.Entregado;
        if (p.EstadoGuardado == PedidoEstado.Facturada) return PedidoEstado.Listo;
        return EsEstadoManual(p.EstadoGuardado) ? p.EstadoGuardado : PedidoEstado.Nuevo;
    }

    /// <summary>Número corto para la tarjeta: "1007-0007" a partir de sucursal(4) + número(8) + letra.</summary>
    public static string NumeroCorto(string idComprobante)
    {
        var id = (idComprobante ?? "").Trim();
        return id.Length == 13 && long.TryParse(id.AsSpan(4, 8), out var numero) ? $"{id[..4]}-{numero:0000}" : id;
    }

    /// <summary>Unidad a mostrar junto a la cantidad: se omiten los códigos numéricos y la unidad suelta.</summary>
    public static string UnidadVisible(string unidad)
    {
        var u = (unidad ?? "").Trim();
        return u.Length == 0 || u.All(char.IsDigit) || u.Equals("u", StringComparison.OrdinalIgnoreCase) || u.Equals("un", StringComparison.OrdinalIgnoreCase) ? "" : u;
    }

    /// <summary>Renglones que produce el sector elegido; sin sector elegido, todos.</summary>
    public static IEnumerable<PedidoLineaTablero> LineasDeSector(PedidoTablero p, string sector)
        => sector.Length == 0 ? p.Lineas : p.Lineas.Where(l => l.Sectores.Contains(sector, StringComparer.CurrentCultureIgnoreCase));

    /// <summary>"OP 4", "OP 4 y 6" u "OP 3 · 60 %"; vacío si no tiene órdenes.</summary>
    public static string TextoOrdenes(IReadOnlyList<int> ordenes, int? avance)
    {
        if (ordenes.Count == 0) return "";
        var numeros = ordenes.Count == 1 ? ordenes[0].ToString() : string.Join(", ", ordenes.Take(ordenes.Count - 1)) + " y " + ordenes[^1];
        return avance is > 0 and < 100 ? $"OP {numeros} · {avance} %" : $"OP {numeros}";
    }

    /// <summary>Tope de pedidos que trae el tablero por consulta.</summary>
    public const int MaxPedidos = 300;
}
