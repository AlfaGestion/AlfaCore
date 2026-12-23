using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>
/// Descuento final de la carga de ventas (porcentaje o importe sobre el total con IVA), para bonificar o redondear.
/// Alfa Gestión lo pide en la ventana de totales (FrmMvVTotales: PorcentDescuento / ImpDescuento, permiso
/// V_Descuentos) y para el comprobante electrónico lo reparte en los renglones (BONIFICACION). Acá se hace
/// siempre así: el descuento se suma al de cada renglón, de modo que el IVA por alícuota, el libro, el asiento
/// y el CAE salen coherentes sin una cuenta de descuentos aparte.
/// </summary>
public static class CargaComprobantesDescuentoFinal
{
    public static bool Pide(CargaComprobantesDirecta draft)
        => draft.DescuentoFinalImporte is > 0 || draft.DescuentoFinalPorcentaje is > 0;

    /// <summary>
    /// Porcentaje que rige si nadie cargó un descuento: el del cliente (VT_CLIENTES.Descuento), como el legacy, que lo
    /// ofrece en la ventana de totales. Un 0 cargado a mano lo anula; un importe manda sobre todo.
    /// </summary>
    public static decimal PorcentajeDelCliente(CargaComprobantesDirecta draft, decimal descuentoCliente)
        => draft.DescuentoFinalImporte is > 0 || draft.DescuentoFinalPorcentaje is not null ? 0 : Math.Max(0, descuentoCliente);

    /// <summary>
    /// Aplica el descuento a los renglones de <paramref name="origen"/> (ya con precios y descuentos propios).
    /// Con importe, ajusta el porcentaje hasta que el total liquidado sea exactamente el total menos el importe.
    /// Sin descuento cargado se usa el del cliente (<see cref="CargaComprobantesOrigen.DescuentoCliente"/>), sin pedir permiso.
    /// </summary>
    public static void Aplicar(CargaComprobantesDirecta draft, CargaComprobantesOrigen origen, CargaComprobantesContexto contexto)
    {
        var delCliente = PorcentajeDelCliente(draft, origen.DescuentoCliente);
        if (!Pide(draft) && delCliente <= 0) return;
        if (Pide(draft) && !contexto.DescuentoFinalUsuario)
            throw new CargaComprobantesReglaException("Tu usuario no tiene permiso para dar descuentos (Autorización de tareas → Descuentos).");
        var lineas = origen.Lineas;
        if (lineas.Count == 0) return;
        var propios = lineas.Select(x => x.Descuento).ToList();
        var cantidades = lineas.Select(x => new CargaComprobantesCantidad { LineaId = x.Id, Cantidad = x.CantidadOriginal }).ToList();

        decimal Total(decimal porcentaje)
        {
            for (var i = 0; i < lineas.Count; i++) lineas[i].Descuento = Combinar(propios[i], porcentaje);
            return CargaComprobantesCalculador.Calcular(origen, contexto, cantidades).Total;
        }

        var sinDescuento = Total(0);
        if (sinDescuento <= 0) throw new CargaComprobantesReglaException("No hay importe sobre el que dar un descuento.");
        decimal porcentajeFinal;
        if (draft.DescuentoFinalImporte is > 0 and var importe)
        {
            if (importe >= sinDescuento)
                throw new CargaComprobantesReglaException($"El descuento ({importe:N2}) tiene que ser menor al total ({sinDescuento:N2}).");
            var objetivo = decimal.Round(sinDescuento - importe, contexto.Decimales, MidpointRounding.ToEven);
            porcentajeFinal = importe / sinDescuento * 100m;
            // El total no es perfectamente lineal por los redondeos de cada renglón: se corrige el porcentaje un par de veces.
            for (var intento = 0; intento < 4; intento++)
            {
                var total = Total(porcentajeFinal);
                var diferencia = total - objetivo;
                if (diferencia == 0) break;
                porcentajeFinal += diferencia / sinDescuento * 100m;
            }
        }
        else porcentajeFinal = delCliente > 0 ? delCliente : draft.DescuentoFinalPorcentaje!.Value;
        if (porcentajeFinal is <= 0 or >= 100)
            throw new CargaComprobantesReglaException("El descuento final tiene que ser mayor a 0 y menor a 100 por ciento.");
        Total(porcentajeFinal);
    }

    /// <summary>Descuento sucesivo: el del renglón y después el final (no se suman los porcentajes).</summary>
    public static decimal Combinar(decimal propio, decimal final)
        => final <= 0 ? propio : decimal.Round(100m - (100m - propio) * (100m - final) / 100m, 8, MidpointRounding.ToEven);
}
