namespace AlfaCore.Services;

/// <summary>Direcciones anteriores de las pantallas de producción y a dónde se mudaron (módulo Producción).</summary>
public static class ProduccionRutas
{
    private static readonly (string Vieja, string Nueva)[] Mapa =
    [
        ("/ventas/pedidos/tablero", "/produccion/pedidos"),
        ("/ventas/pedidos/sectores", "/produccion/comandas"),
        ("/ventas/pedidos", "/produccion/preparacion"),
        ("/stock/plan-produccion", "/produccion/plan"),
        ("/stock/ordenes-produccion", "/produccion/ordenes"),
        ("/stock/obrador", "/produccion/obrador")
    ];

    /// <summary>La dirección nueva para una ruta vieja (con o sin el prefijo /{idweb}/{idbase}); null si no es una de ellas.</summary>
    public static string? Nueva(string ruta)
    {
        var r = (ruta ?? "").TrimEnd('/');
        foreach (var (vieja, nueva) in Mapa)
            if (r.Equals(vieja, StringComparison.OrdinalIgnoreCase) || r.EndsWith(vieja, StringComparison.OrdinalIgnoreCase) && EsPrefijoDeBase(r[..^vieja.Length]))
                return nueva;
        return null;
    }

    private static bool EsPrefijoDeBase(string prefijo)
    {
        var partes = prefijo.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return partes.Length == 2 && int.TryParse(partes[1], out _);
    }
}
