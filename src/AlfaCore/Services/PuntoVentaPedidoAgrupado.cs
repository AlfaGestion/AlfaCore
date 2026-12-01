using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Utilidades para presentar las líneas ya cargadas de un pedido (mesa de Salón, Delivery).</summary>
public static class PuntoVentaPedidoAgrupado
{
    /// <summary>
    /// Une las rondas de un pedido: mismo artículo, precio, IVA y observación quedan en una sola línea.
    /// Las líneas con adicionales se conservan sueltas (cada una con su combinación) para no mezclar opciones.
    /// </summary>
    public static List<PuntoVentaPedidoItemDto> AgruparRondas(IEnumerable<PuntoVentaPedidoItemDto> items)
        => items
            .GroupBy(i => new
            {
                IdArticulo = i.IdArticulo.Trim(),
                i.Precio,
                i.TasaIva,
                i.Exento,
                i.Observaciones,
                IdLinea = i.Adicionales.Count > 0 ? i.Id : 0,
                Combinacion = PuntoVentaAdicionalesService.ClaveCombinacion(i.Adicionales)
            })
            .Select(g => new PuntoVentaPedidoItemDto
            {
                Id = g.Key.IdLinea,
                IdArticulo = g.Key.IdArticulo,
                Descripcion = g.First().Descripcion,
                Presentacion = g.First().Presentacion,
                Precio = g.Key.Precio,
                Cantidad = g.Sum(x => x.Cantidad),
                TasaIva = g.Key.TasaIva,
                Exento = g.Key.Exento,
                Familia = g.First().Familia,
                Observaciones = g.Key.Observaciones,
                Adicionales = g.First().Adicionales
            })
            .ToList();
}
