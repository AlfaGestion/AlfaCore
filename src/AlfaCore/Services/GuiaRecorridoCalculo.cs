using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AlfaCore.Models;

namespace AlfaCore.Services;

/// <summary>Reglas puras (sin base ni servicios) del recorrido de una guía: paradas, domicilios, distancias y enlaces a Google Maps.</summary>
public static class GuiaRecorridoCalculo
{
    /// <summary>Paradas por enlace en la pantalla: 9 intermedias más el destino, el máximo que documenta Google Maps.</summary>
    public const int ParadasPorEnlace = 10;
    /// <summary>Paradas por código QR: en el navegador de un celular Google Maps admite 3 intermedias más el destino.</summary>
    public const int ParadasPorQr = 4;

    /// <summary>Domicilio comparable: mayúsculas, sin acentos, signos ni espacios repetidos. Entra en ClaveDomicilio.</summary>
    public static string Clave(string? domicilio, string? localidad)
    {
        var v = $"{Normalizar(domicilio)}|{Normalizar(localidad)}";
        return v.Length <= 110 ? v : v[..110].TrimEnd();
    }

    internal static string Normalizar(string? texto)
    {
        var sb = new StringBuilder();
        foreach (var c in (texto ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : ' ');
        }
        return Regex.Replace(sb.ToString(), " +", " ").Trim();
    }

    /// <summary>Calle y número de la ficha del cliente; muchas fichas tienen todo en la calle y 0 en el número.</summary>
    public static string Domicilio(string? calle, string? numero)
    {
        var (c, n) = ((calle ?? "").Trim(), (numero ?? "").Trim());
        return n is "" or "0" || Regex.IsMatch(c, $@"\b{Regex.Escape(n)}\b") ? c : $"{c} {n}".Trim();
    }

    /// <summary>La localidad sin las aclaraciones del Alfa Gestión: "ITUZAINGO (I)" es ITUZAINGO y "(Boedo)", Boedo.</summary>
    public static string LocalidadLimpia(string? localidad)
    {
        var v = (localidad ?? "").Trim();
        var sin = Regex.Replace(v, @"\([^)]*\)", " ").Trim();
        return Regex.Replace(sin.Length > 0 ? sin : v.Trim('(', ')'), @"\s+", " ").Trim(' ', '.');
    }

    internal const string Caba = "Ciudad Autónoma de Buenos Aires";
    private static readonly Dictionary<string, string> Provincias = new[]
    {
        "Buenos Aires", "Catamarca", "Chaco", "Chubut", "Córdoba", "Corrientes", "Entre Ríos", "Formosa", "Jujuy", "La Pampa", "La Rioja", "Mendoza", "Misiones", "Neuquén",
        "Río Negro", "Salta", "San Juan", "San Luis", "Santa Cruz", "Santa Fe", "Santiago del Estero", "Tierra del Fuego", "Tucumán", Caba
    }.ToDictionary(p => Normalizar(p)).Concat(new Dictionary<string, string>
    {
        ["BS AS"] = "Buenos Aires", ["BSAS"] = "Buenos Aires", ["BA"] = "Buenos Aires", ["PBA"] = "Buenos Aires", ["GBA"] = "Buenos Aires", ["CBA"] = "Córdoba", ["SGO DEL ESTERO"] = "Santiago del Estero",
        ["CABA"] = Caba, ["C A B A"] = Caba, ["CAPITAL FEDERAL"] = Caba, ["CAP FED"] = Caba, ["CAP FEDERAL"] = Caba, ["CIUDAD DE BUENOS AIRES"] = Caba
    }).ToDictionary(p => p.Key, p => p.Value);
    private static string Provincia(string texto) => Provincias.GetValueOrDefault(Regex.Replace(Normalizar(texto), "^(PROVINCIA|PROV|PCIA)( DE)? ", "")) ?? "";

    /// <summary>
    /// Localidad y provincia para buscar: "Marcos Paz, Bs. As." es Marcos Paz de Buenos Aires. Lo que sigue a la coma y no es una provincia se
    /// ignora. La provincia queda vacía si no está escrita, salvo en la Capital.
    /// </summary>
    public static (string Localidad, string Provincia) LugarBuscable(string? localidad)
    {
        var partes = Regex.Replace(LocalidadLimpia(localidad), @"(?<=\p{L}{3}[\s.]+)(?=bs\.?\s*as\.?$)", ",", RegexOptions.IgnoreCase)
            .Split([",", " - ", "/"], StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim(' ', '.', '-')).Where(p => p.Length > 0).ToList();
        if (partes.Count == 0) return ("", "");
        var provincia = partes.Skip(1).Select(Provincia).FirstOrDefault(p => p.Length > 0) ?? "";
        return (partes[0], provincia.Length > 0 ? provincia : Provincia(partes[0]) == Caba ? Caba : "");
    }

    /// <summary>
    /// Calle, localidad y provincia para buscar. Entiende la dirección escrita entera en la calle ("Pellegrini 344, Marcos Paz, Buenos Aires"):
    /// lo que sigue a la altura completa la localidad y la provincia que falten. Calle null si no tiene altura.
    /// </summary>
    public static (string? Calle, string Localidad, string Provincia) DireccionCompleta(string? domicilio, string? localidad)
    {
        var calle = DireccionBuscable(domicilio);
        var (lugar, provincia) = LugarBuscable(localidad);
        if (calle is null || Regex.Match(calle, @"^(?<calle>.*?\d\w*)\s*,\s*(?<resto>\D+)$") is not { Success: true } m) return (calle, lugar, provincia);
        calle = m.Groups["calle"].Value;
        var resto = m.Groups["resto"].Value;
        if (lugar.Length == 0) (lugar, provincia) = LugarBuscable(resto);
        else if (provincia.Length == 0) provincia = resto.Split(',').Select(Provincia).FirstOrDefault(p => p.Length > 0) ?? "";
        return (calle, lugar, provincia);
    }

    /// <summary>Lo que se puede buscar en Georef: sin piso ni departamento. Null si no hay calle con altura.</summary>
    public static string? DireccionBuscable(string? domicilio)
    {
        var v = Regex.Replace(domicilio ?? "", @"\b(dpto|depto|dto|piso|pb|local|loc|of|oficina|uf)\b.*$", "", RegexOptions.IgnoreCase);
        v = Regex.Replace(v, @"\s+", " ").Trim(' ', ',', '-', '.');
        return Regex.IsMatch(v, @"\p{L}{2,}") && Regex.IsMatch(v, @"\d") ? v : null;
    }

    public static bool Valida(double? lat, double? lng)
        => lat is { } a && lng is { } o && double.IsFinite(a) && double.IsFinite(o) && Math.Abs(a) <= 90 && Math.Abs(o) <= 180 && !(a == 0 && o == 0);
    public static GuiaPunto? Punto(double? lat, double? lng) => Valida(lat, lng) ? new(lat!.Value, lng!.Value) : null;

    /// <summary>Coordenadas pegadas de Google Maps ("-34.7834, -58.8357") o de un enlace que las lleve. Null si no se entienden.</summary>
    public static GuiaPunto? LeerCoordenadas(string? texto)
    {
        const string n = @"(-?\d{1,3}\.\d+)";
        var v = Uri.UnescapeDataString((texto ?? "").Trim());
        var m = Regex.Match(v, $@"^\(?{n}\s*[,; ]\s*{n}\)?$");
        // En un enlace, el lugar elegido (!3d…!4d…) manda sobre el centro del mapa (@…).
        if (!m.Success) m = Regex.Match(v, $"!3d{n}!4d{n}");
        if (!m.Success) m = Regex.Match(v, $@"[?&](?:q|query|destination|ll)={n},\s*{n}");
        if (!m.Success) m = Regex.Match(v, $"@{n},{n}");
        return m.Success ? Punto(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : null;
    }

    /// <summary>Una parada por cliente y domicilio, con todos sus comprobantes. Los retiros (compras) no son paradas de entrega.</summary>
    public static List<GuiaParada> Paradas(IEnumerable<GuiaComprobante> comprobantes)
        => comprobantes.Where(c => !c.Compra).GroupBy(c => (c.Cuenta, Clave: Clave(c.Domicilio, c.Localidad))).Select(g => new GuiaParada
        {
            Cuenta = g.Key.Cuenta, ClaveDomicilio = g.Key.Clave, Nombre = g.First().Nombre, Domicilio = g.First().Domicilio, Localidad = g.First().Localidad, Comprobantes = g.ToList()
        }).ToList();

    /// <summary>Pone el orden grabado; lo que se agregó a la guía después queda al final, marcado como nuevo.</summary>
    public static List<GuiaParada> Ordenar(IEnumerable<GuiaParada> paradas, IReadOnlyDictionary<string, int> orden)
    {
        var lista = paradas.ToList();
        foreach (var p in lista) p.Nueva = orden.Count > 0 && !orden.ContainsKey(p.Clave);
        return lista.OrderBy(p => orden.GetValueOrDefault(p.Clave, int.MaxValue)).ToList();
    }

    /// <summary>Kilómetros en línea recta entre dos puntos.</summary>
    public static double Km(GuiaPunto a, GuiaPunto b)
    {
        static double Rad(double g) => g * Math.PI / 180;
        var h = Math.Pow(Math.Sin(Rad(b.Lat - a.Lat) / 2), 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Pow(Math.Sin(Rad(b.Lng - a.Lng) / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    // ── Google Maps (enlaces sin clave, los mismos que usa la app de pedidos) ─────────────────────

    /// <summary>Cómo se le nombra un lugar a Google Maps: por coordenadas si las hay y, si no, por la dirección.</summary>
    public static string Lugar(GuiaPunto? punto, string domicilio, string localidad)
        => punto is not null ? string.Create(CultureInfo.InvariantCulture, $"{punto.Lat:0.######},{punto.Lng:0.######}")
            : string.Join(", ", new[] { domicilio.Trim(), LocalidadLimpia(localidad) }.Where(x => x.Length > 0)) is { Length: > 0 } d ? $"{d}, Argentina" : "";

    /// <summary>Navegar hasta una parada desde donde está el teléfono. Vacío si no hay ni coordenadas ni dirección.</summary>
    public static string EnlaceNavegar(GuiaParada p)
        => Lugar(p.Punto, p.Domicilio, p.Localidad) is { Length: > 0 } l ? $"https://www.google.com/maps/dir/?api=1&travelmode=driving&dir_action=navigate&destination={Uri.EscapeDataString(l)}" : "";
    public static string EnlacePunto(GuiaPunto p) => $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(Lugar(p, "", ""))}";
    public static string EnlaceBuscar(string domicilio, string localidad)
        => $"https://www.google.com/maps/search/?api=1&query={Uri.EscapeDataString(Lugar(null, domicilio, localidad))}";

    /// <summary>
    /// El recorrido en enlaces de hasta <paramref name="porTramo"/> lugares. Cada tramo sale de donde terminó el anterior; con
    /// <paramref name="desdeElTelefono"/> no lleva origen y Google Maps arranca de la ubicación del chofer.
    /// </summary>
    public static List<GuiaTramo> Tramos(string salida, IReadOnlyList<GuiaParada> paradas, bool vuelve, int porTramo, bool desdeElTelefono = false)
    {
        var lugares = paradas.Select((p, i) => (Numero: i + 1, Lugar: Lugar(p.Punto, p.Domicilio, p.Localidad))).Where(x => x.Lugar.Length > 0).ToList();
        if (vuelve && salida.Length > 0 && lugares.Count > 0) lugares.Add((0, salida));
        var tramos = new List<GuiaTramo>(); var origen = salida;
        foreach (var t in lugares.Chunk(porTramo))
        {
            var url = new StringBuilder("https://www.google.com/maps/dir/?api=1&travelmode=driving");
            if (origen.Length > 0 && !desdeElTelefono) url.Append("&origin=").Append(Uri.EscapeDataString(origen));
            url.Append("&destination=").Append(Uri.EscapeDataString(t[^1].Lugar));
            if (t.Length > 1) url.Append("&waypoints=").Append(string.Join("%7C", t[..^1].Select(x => Uri.EscapeDataString(x.Lugar))));
            var numeros = t.Where(x => x.Numero > 0).Select(x => x.Numero).ToList();
            var texto = numeros.Count == 0 ? "Vuelta" : (numeros.Count == 1 ? $"Parada {numeros[0]}" : $"Paradas {numeros[0]} a {numeros[^1]}") + (t[^1].Numero == 0 ? " y vuelta" : "");
            tramos.Add(new(texto, url.ToString()));
            origen = t[^1].Lugar;
        }
        return tramos;
    }
}
