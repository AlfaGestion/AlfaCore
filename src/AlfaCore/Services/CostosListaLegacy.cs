using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using ExcelDataReader;

namespace AlfaCore.Services;

// Rutinas puras del importador de listas de proveedores (port de Interface_Art.vbp, FrmSincronizar.frm).
// Se mantiene el formato de la "Sentencia" que ya guarda V_TA_INTERODBC, así una lista configurada en Alfa Gestión
// funciona igual acá:  Select [F1] as ART_CODIGOPROV, [F2] as ART_DESCRIPCION, 'LISTA' as ART_PRESENTACION, [F7] as ART_PRECIOPROV from [Hoja1$]

/// <summary>Columna de origen de un alias ART_*: posición (F1 = columna 1, A = columna 1) o nombre de encabezado.</summary>
public sealed record ListaColumna(int? Indice, string? Encabezado, string? Literal)
{
    public bool EsLiteral => Literal is not null;
}

/// <summary>Mapeo alias ART_* → columna, leído de la sentencia de la lista.</summary>
public sealed class ListaMapeo
{
    public string Hoja { get; init; } = string.Empty;
    public Dictionary<string, ListaColumna> Columnas { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Con la sentencia mínima del legacy: código de proveedor (o código interno o barra), y precio.</summary>
    public bool Utilizable =>
        Columnas.ContainsKey("ART_PRECIOPROV")
        && (Columnas.ContainsKey("ART_CODIGOPROV") || Columnas.ContainsKey("ART_CODIGO")
            || Columnas.ContainsKey("ART_CODIGODEBARRA") || Columnas.ContainsKey("ART_DESCRIPCION"));

    public bool Tiene(string alias) => Columnas.ContainsKey(alias);
}

public sealed class ListaFila
{
    public int Fila { get; init; }
    public string CodigoInterno { get; init; } = string.Empty;
    public string CodigoProveedor { get; init; } = string.Empty;
    public string CodigoBarra { get; init; } = string.Empty;
    public string Descripcion { get; init; } = string.Empty;
    public decimal? Precio { get; init; }
    public string PrecioOriginal { get; init; } = string.Empty;
}

public static class ListaSentencia
{
    private static readonly Regex Campo = new(
        @"(?<origen>\[[^\]]+\]|'[^']*'|""[^""]*""|[A-Za-z_][A-Za-z0-9_\.]*)\s+as\s+(?<alias>ART_[A-Za-z0-9_]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Origen = new(@"\bfrom\s+\[?(?<hoja>[^\]\r\n]+?)\]?\s*(where|order|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex ColumnaF = new(@"^F(?<n>\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Lee la sentencia de la lista. Devuelve null si no tiene el formato esperado.</summary>
    public static ListaMapeo? Parsear(string? sentencia)
    {
        if (string.IsNullOrWhiteSpace(sentencia)) return null;
        var texto = sentencia.Replace('\r', ' ').Replace('\n', ' ');
        var coincidencias = Campo.Matches(texto);
        if (coincidencias.Count == 0) return null;

        var mapeo = new ListaMapeo { Hoja = LeerHoja(texto) };
        foreach (Match m in coincidencias)
        {
            var alias = m.Groups["alias"].Value.ToUpperInvariant();
            var origen = m.Groups["origen"].Value.Trim();
            mapeo.Columnas[alias] = ConvertirOrigen(origen);
        }
        return mapeo.Utilizable ? mapeo : null;
    }

    private static string LeerHoja(string texto)
    {
        var m = Origen.Match(texto);
        return m.Success ? m.Groups["hoja"].Value.Trim().TrimEnd('$').Trim() : string.Empty;
    }

    private static ListaColumna ConvertirOrigen(string origen)
    {
        if (origen.StartsWith('\'') && origen.EndsWith('\'') && origen.Length >= 2)
            return new ListaColumna(null, null, origen[1..^1]);
        var nombre = origen.Trim('[', ']', '"').Trim();
        var f = ColumnaF.Match(nombre);
        if (f.Success && int.TryParse(f.Groups["n"].Value, out var n) && n >= 1)
            return new ListaColumna(n - 1, null, null);
        // Columna con letra de Excel (A, B, AA): como en la "Lista Default" del legacy.
        if (nombre.Length is >= 1 and <= 3 && nombre.All(char.IsLetter))
            return new ListaColumna(LetrasAIndice(nombre), null, null);
        return new ListaColumna(null, nombre, null);
    }

    private static int LetrasAIndice(string letras)
    {
        var n = 0;
        foreach (var c in letras.ToUpperInvariant()) n = n * 26 + (c - 'A' + 1);
        return n - 1;
    }

    /// <summary>
    /// Aplica el mapeo a la matriz del archivo. Las columnas por posición (F1..Fn) no tienen encabezado: se leen todas las filas.
    /// Las columnas por nombre buscan la fila de encabezado (la primera que contiene todos los nombres) y leen desde la siguiente.
    /// </summary>
    public static List<ListaFila> Extraer(ListaMapeo mapeo, IReadOnlyList<IReadOnlyList<string>> matriz, decimal descuentoLista = 0)
    {
        var porNombre = mapeo.Columnas.Values.Where(c => c.Encabezado is not null).Select(c => c.Encabezado!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var primera = 0;
        var indices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (porNombre.Count > 0)
        {
            var encontrada = false;
            for (var i = 0; i < Math.Min(matriz.Count, 40) && !encontrada; i++)
            {
                var fila = matriz[i];
                var tmp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var nombre in porNombre)
                {
                    var pos = Enumerable.Range(0, fila.Count).FirstOrDefault(c => Normalizar(fila[c]) == Normalizar(nombre), -1);
                    if (pos >= 0) tmp[nombre] = pos;
                }
                if (tmp.Count == porNombre.Count) { indices = tmp; primera = i + 1; encontrada = true; }
            }
            if (!encontrada) return [];
        }

        int? Col(string alias)
        {
            if (!mapeo.Columnas.TryGetValue(alias, out var c) || c.EsLiteral) return null;
            if (c.Indice is not null) return c.Indice;
            return c.Encabezado is not null && indices.TryGetValue(c.Encabezado, out var p) ? p : null;
        }

        string Texto(IReadOnlyList<string> fila, string alias)
        {
            if (mapeo.Columnas.TryGetValue(alias, out var c) && c.EsLiteral) return c.Literal!;
            var col = Col(alias);
            return col is not null && col < fila.Count ? (fila[col.Value] ?? string.Empty).Trim() : string.Empty;
        }

        var resultado = new List<ListaFila>();
        for (var i = primera; i < matriz.Count; i++)
        {
            var fila = matriz[i];
            if (fila.All(string.IsNullOrWhiteSpace)) continue;
            var precioTxt = Texto(fila, "ART_PRECIOPROV");
            var precio = ParsearImporte(precioTxt);
            // Igual que el legacy: una fila sin precio numérico no actualiza nada.
            if (precio is null) continue;
            if (descuentoLista > 0 && precio > 0)
                precio -= precio * descuentoLista / 100m;
            var codigoProv = LimpiarCodigoProveedor(Texto(fila, "ART_CODIGOPROV"));
            var interno = Texto(fila, "ART_CODIGO");
            var barra = Texto(fila, "ART_CODIGODEBARRA");
            if (codigoProv.Length == 0 && interno.Length == 0 && barra.Length == 0 && Texto(fila, "ART_DESCRIPCION").Length == 0) continue;
            resultado.Add(new ListaFila
            {
                Fila = i + 1,
                CodigoInterno = interno,
                CodigoProveedor = codigoProv,
                CodigoBarra = barra,
                Descripcion = Texto(fila, "ART_DESCRIPCION"),
                Precio = precio,
                PrecioOriginal = precioTxt
            });
        }
        return resultado;
    }

    /// <summary>Código de artículo del proveedor como lo deja el legacy: sin comillas, la coma pasa a punto y máximo 25 caracteres.</summary>
    public static string LimpiarCodigoProveedor(string? valor)
    {
        var s = (valor ?? string.Empty).Trim().Replace("'", " ").Replace(',', '.');
        // Excel guarda 1915 como "1915.0" o "1915,00": se queda con el entero.
        if (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n == Math.Truncate(n) && n >= 0 && s.Contains('.'))
            s = ((long)n).ToString(CultureInfo.InvariantCulture);
        s = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return s.Length > 25 ? s[..25] : s;
    }

    private static string Normalizar(string? s)
        => string.Join(' ', (s ?? string.Empty).Trim().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Importe de una celda: acepta 1.234,56 / 1,234.56 / $ 12,5 / 12.5.</summary>
    public static decimal? ParsearImporte(string? texto)
    {
        var s = (texto ?? string.Empty).Trim().Replace("$", "").Replace(" ", "").Replace("\u00a0", "");
        if (s.Length == 0) return null;
        var coma = s.LastIndexOf(',');
        var punto = s.LastIndexOf('.');
        if (coma >= 0 && punto >= 0) s = coma > punto ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (coma >= 0) s = s.Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}

/// <summary>Lee un archivo de lista como matriz de texto conservando la posición de cada columna (la sentencia usa F1, F2...).</summary>
public static class ListaArchivo
{
    public static readonly string[] Extensiones = [".xlsx", ".xls", ".csv", ".txt"];

    public static List<IReadOnlyList<string>> LeerMatriz(string ruta, string hoja)
    {
        using var fs = File.OpenRead(ruta);
        return LeerMatriz(fs, Path.GetExtension(ruta), hoja);
    }

    public static List<IReadOnlyList<string>> LeerMatriz(Stream contenido, string extension, string hoja)
    {
        var ext = extension.ToLowerInvariant();
        if (ext == ".xlsx") return LeerXlsx(contenido, hoja);
        if (ext is ".xls" or ".csv" or ".txt") return LeerConLector(contenido, ext, hoja);
        throw new InvalidOperationException("Formato no soportado: usá .xlsx, .xls, .csv o .txt.");
    }

    private static List<IReadOnlyList<string>> LeerXlsx(Stream contenido, string hoja)
    {
        using var ms = new MemoryStream();
        contenido.CopyTo(ms);
        ms.Position = 0;
        using var libro = new XLWorkbook(ms);
        var ws = ElegirHoja(libro.Worksheets.ToList(), w => w.Name, hoja);
        var resultado = new List<IReadOnlyList<string>>();
        if (ws is null) return resultado;
        var rango = ws.RangeUsed();
        if (rango is null) return resultado;
        var ultimaFila = rango.LastRow().RowNumber();
        var ultimaCol = rango.LastColumn().ColumnNumber();
        for (var f = 1; f <= ultimaFila; f++)
        {
            var fila = new string[ultimaCol];
            for (var c = 1; c <= ultimaCol; c++)
                fila[c - 1] = ws.Cell(f, c).GetFormattedString();
            resultado.Add(fila);
        }
        return resultado;
    }

    private static List<IReadOnlyList<string>> LeerConLector(Stream contenido, string ext, string hoja)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var config = new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(1252), AutodetectSeparators = [';', ',', '\t', '|'] };
        using var copia = new MemoryStream();
        contenido.CopyTo(copia);
        var bytes = copia.ToArray();
        var resultado = new List<IReadOnlyList<string>>();
        if (ext != ".xls")
        {
            using var csv = ExcelReaderFactory.CreateCsvReader(new MemoryStream(bytes), config);
            Volcar(csv, resultado);
            return resultado;
        }
        var nombres = new List<string>();
        using (var sondeo = ExcelReaderFactory.CreateBinaryReader(new MemoryStream(bytes), config))
            do nombres.Add(sondeo.Name); while (sondeo.NextResult());
        var elegida = ElegirHoja(nombres, n => n, hoja);
        var idx = elegida is null ? 0 : nombres.IndexOf(elegida);
        using var lector = ExcelReaderFactory.CreateBinaryReader(new MemoryStream(bytes), config);
        for (var i = 0; i < idx; i++) lector.NextResult();
        Volcar(lector, resultado);
        return resultado;
    }

    private static void Volcar(IExcelDataReader lector, List<IReadOnlyList<string>> destino)
    {
        while (lector.Read())
        {
            var fila = new string[lector.FieldCount];
            for (var c = 0; c < fila.Length; c++)
            {
                var v = lector.GetValue(c);
                fila[c] = v switch
                {
                    null => string.Empty,
                    double d => d.ToString("0.############", CultureInfo.InvariantCulture),
                    DateTime dt => dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty
                };
            }
            destino.Add(fila);
        }
    }

    /// <summary>La hoja de la lista (sin el $ final y sin distinguir mayúsculas); si no está, la primera.</summary>
    private static T? ElegirHoja<T>(IReadOnlyList<T> hojas, Func<T, string> nombre, string buscada) where T : class
    {
        if (hojas.Count == 0) return null;
        var b = (buscada ?? string.Empty).Trim().TrimEnd('$').Trim();
        if (b.Length > 0)
        {
            var exacta = hojas.FirstOrDefault(h => string.Equals(nombre(h).Trim(), b, StringComparison.OrdinalIgnoreCase));
            if (exacta is not null) return exacta;
        }
        return hojas[0];
    }
}

/// <summary>Costo del artículo a partir del precio de lista del proveedor (CorrigeCosto del legacy, solo modo RETAIL).</summary>
public static class CostoListaProveedor
{
    public sealed class Datos
    {
        public decimal Impuestos { get; init; }
        public decimal PorcSeguro { get; init; }
        public decimal Precio2 { get; init; }
        public decimal Precio3 { get; init; }
        public decimal[] Dto { get; init; } = new decimal[9];
        public decimal[] Rec { get; init; } = new decimal[3];
        public DateTime? DtoDesde { get; init; }
        public DateTime? DtoHasta { get; init; }
    }

    /// <summary>
    /// El precio de lista menos impuestos internos, menos descuentos 1-9 (4 a 6 solo dentro del rango de oferta), más recargos 1-3.
    /// Seguro = PorcSeguro % del neto (si el artículo no tiene seguro conserva su PRECIO3). Costo = neto + PRECIO2 + PRECIO3.
    /// </summary>
    public static (decimal Costo, decimal Precio3) Calcular(decimal precioLista, Datos a, DateTime hoy)
    {
        var oferta = EnRangoOferta(a.DtoDesde, a.DtoHasta, hoy);
        var neto = precioLista - a.Impuestos;
        for (var i = 0; i < 9; i++)
        {
            if (i is >= 3 and <= 5 && !oferta) continue;
            if (a.Dto[i] > 0) neto -= neto * a.Dto[i] / 100m;
        }
        for (var i = 0; i < 3; i++)
            if (a.Rec[i] > 0) neto += neto * a.Rec[i] / 100m;
        var p3 = a.PorcSeguro != 0 ? Math.Round(neto * a.PorcSeguro / 100m, 2, MidpointRounding.AwayFromZero) : a.Precio3;
        return (Math.Round(neto + a.Precio2 + p3, 2, MidpointRounding.AwayFromZero), p3);
    }

    /// <summary>Sin fechas: vale siempre. Con rango: hoy debe estar dentro (como el legacy).</summary>
    public static bool EnRangoOferta(DateTime? desde, DateTime? hasta, DateTime hoy)
    {
        if (desde is null && hasta is null) return true;
        if (desde is not { } d || hasta is not { } h) return false;
        return d.Date <= h.Date && d.Date <= hoy.Date && h.Date >= hoy.Date;
    }
}
