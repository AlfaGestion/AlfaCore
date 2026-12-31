using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras de comandas y cierre por sector.</summary>
public static class PedidoSectorCalculo
{
    public const string PrefijoQr = "ALFACORE|NP|";
    public const int HoraCorteTurnoPorDefecto = 13;
    public const string TurnoManana = "Mañana", TurnoTarde = "Tarde", TurnoSinHora = "Sin hora";
    public const string SectorSinAsignar = "Sin sector";

    public static bool EsSectorSinAsignar(string? sector)
        => string.Equals(sector?.Trim(), SectorSinAsignar, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Texto del QR de una comanda: identifica pedido y sector. Se lee con cualquier lector que escriba como teclado.</summary>
    public static string TextoQr(string idComprobante, string sector) => $"{PrefijoQr}{idComprobante.Trim()}|{sector.Trim()}";

    /// <summary>
    /// Entiende lo que se escribe o se escanea: el texto del QR (pedido y sector) o solo el número del pedido (completo o sus
    /// últimos dígitos). Sector vacío si no venía en el texto.
    /// </summary>
    public static (string Comprobante, string Sector) LeerEntrada(string? texto)
    {
        var t = (texto ?? "").Trim();
        if (t.StartsWith(PrefijoQr, StringComparison.OrdinalIgnoreCase))
        {
            var partes = t[PrefijoQr.Length..].Split('|', 2);
            return (partes[0].Trim(), partes.Length > 1 ? partes[1].Trim() : "");
        }
        return (t, "");
    }

    /// <summary>Mañana hasta la hora de corte (sin incluirla), Tarde desde ahí; sin hora cargada no se asigna turno.</summary>
    public static string Turno(DateTime? entrega, int horaCorte)
        => entrega is not { } f || f.TimeOfDay == TimeSpan.Zero ? TurnoSinHora : f.Hour < horaCorte ? TurnoManana : TurnoTarde;

    /// <summary>Mensaje de error del cierre, o null si los datos sirven.</summary>
    public static string? ValidarCierre(int bultos, string? ubicacion, string? operario)
    {
        if (bultos < 1) return "Indicá al menos 1 bulto.";
        if (bultos > 999) return "La cantidad de bultos no parece correcta.";
        if (string.IsNullOrWhiteSpace(operario)) return "Indicá quién preparó el pedido.";
        if (string.IsNullOrWhiteSpace(ubicacion)) return "Indicá dónde quedaron los bultos (heladera, estante…).";
        return null;
    }

    /// <summary>Agrupa las líneas por sector. Un pack con componentes de varios sectores figura en cada uno.</summary>
    public static List<PedidoSectorParte> Partes(IEnumerable<PedidoLineaTablero> lineas, IReadOnlyList<string> ordenSectores)
    {
        var partes = new Dictionary<string, PedidoSectorParte>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var l in lineas)
        {
            var sectores = l.Sectores
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (sectores.Count == 0) sectores.Add(SectorSinAsignar);

            foreach (var s in sectores)
            {
                if (!partes.TryGetValue(s, out var p)) partes[s] = p = new PedidoSectorParte { Sector = s };
                p.Lineas.Add(new PedidoSectorLinea { Articulo = l.Articulo, Descripcion = l.Descripcion, Cantidad = l.Cantidad, Unidad = l.Unidad });
            }
        }
        int Posicion(string s) { var i = ordenSectores.ToList().FindIndex(x => string.Equals(x, s, StringComparison.CurrentCultureIgnoreCase)); return i < 0 ? int.MaxValue : i; }
        return partes.Values
            .OrderBy(p => EsSectorSinAsignar(p.Sector))
            .ThenBy(p => Posicion(p.Sector))
            .ThenBy(p => p.Sector, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Ordena las comandas por el primer sector de preparación y, dentro de él, por hora de retiro.</summary>
    public static IEnumerable<PedidoSectorPedido> OrdenarPedidos(IEnumerable<PedidoSectorPedido> pedidos)
        => pedidos
            .OrderBy(p => p.Partes.FirstOrDefault()?.Sector ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.FechaEntrega ?? DateTime.MaxValue)
            .ThenBy(p => p.IdComprobante, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Id);
}
