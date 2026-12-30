using System.Globalization;
using System.Text;
using ExcelDataReader;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Planilla adjunta al Asistente IA (2026-12-15): "dame de alta todos estos artículos" con un Excel. Se lee entera en el
/// servidor; a la IA le llegan solo los títulos y unas filas de muestra para que diga qué columna es cada dato, y la
/// tarea se arma con todas las filas. Queda en memoria mientras sigue la charla (2026-12-30: si la IA preguntaba qué columna era
/// cada dato, al contestar ya no la tenía); lo que queda en el historial es la tarea con la vista previa.
/// </summary>
public sealed class ConsultasIaPlanilla
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxFilas = 5000;
    /// <summary>Planillas y, desde 2026-12-16, también PDF, fotos y texto: la IA los lee y pasa los datos por las herramientas del chat.</summary>
    public const string Acepta = ".xlsx,.xls,.csv,.pdf,.png,.jpg,.jpeg,.webp,.txt";
    /// <summary>Hasta dónde se lee un texto largo, adjunto o pegado en el chat.</summary>
    public const int MaxTexto = 20000;
    private const int FilasMuestra = 8;
    private const int MaxColumnas = 60;

    public string Nombre { get; init; } = string.Empty;
    public string Hoja { get; init; } = string.Empty;
    public IReadOnlyList<string> Columnas { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<string>> Filas { get; init; } = [];
    /// <summary>La planilla tenía más filas que <see cref="MaxFilas"/>: se toman las primeras.</summary>
    public bool Recortada { get; init; }
    /// <summary>PDF o foto adjunta: va entera a la IA para que la lea (no es una planilla).</summary>
    public byte[]? Archivo { get; init; }
    public string? Mime { get; init; }
    /// <summary>Archivo de texto adjunto.</summary>
    public string? TextoLibre { get; init; }
    /// <summary>Es una planilla con filas (no un documento para leer).</summary>
    public bool EsTabla => Archivo is null && TextoLibre is null;
    /// <summary>Para el historial: "120 filas", "PDF", "imagen" o "texto".</summary>
    public string Descripcion => EsTabla ? $"{Filas.Count:N0} filas" : Mime == "application/pdf" ? "PDF" : Archivo is not null ? "imagen" : "texto";

    /// <summary>Lee la primera hoja con datos. La fila de títulos es la primera con dos o más celdas completas.</summary>
    public static ConsultasIaPlanilla Leer(string nombre, byte[] contenido)
    {
        if (contenido.Length == 0) throw new InvalidOperationException("La planilla está vacía.");
        if (contenido.Length > MaxBytes) throw new InvalidOperationException("La planilla es muy grande (máximo 10 MB).");
        var ext = Path.GetExtension(nombre).ToLowerInvariant();
        var mime = ext switch { ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => null };
        if (mime is not null) return new ConsultasIaPlanilla { Nombre = Path.GetFileName(nombre), Archivo = contenido, Mime = mime };
        if (ext == ".txt")
        {
            string texto;
            try { texto = new UTF8Encoding(false, true).GetString(contenido); }
            catch (DecoderFallbackException) { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); texto = Encoding.GetEncoding(1252).GetString(contenido); }
            texto = texto.Trim();
            if (texto.Length == 0) throw new InvalidOperationException("El archivo de texto está vacío.");
            return new ConsultasIaPlanilla { Nombre = Path.GetFileName(nombre), TextoLibre = texto.Length > MaxTexto ? texto[..MaxTexto] : texto };
        }
        if (ext is not (".xlsx" or ".xls" or ".csv"))
            throw new InvalidOperationException("Adjuntá una planilla de Excel (.xlsx, .xls o .csv), un PDF, una foto o un archivo de texto.");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var config = new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(1252), AutodetectSeparators = [';', ',', '\t', '|'] };
        var hojas = new List<(string Nombre, List<List<string>> Filas)>();
        try
        {
            using var stream = new MemoryStream(contenido, false);
            using var reader = ext == ".csv" ? ExcelReaderFactory.CreateCsvReader(stream, config) : ExcelReaderFactory.CreateReader(stream, config);
            do
            {
                var filas = new List<List<string>>();
                while (reader.Read() && filas.Count <= MaxFilas + 50)
                {
                    var f = new List<string>();
                    for (var c = 0; c < Math.Min(reader.FieldCount, MaxColumnas); c++) f.Add(Texto(reader.GetValue(c)));
                    filas.Add(f);
                }
                hojas.Add((reader.Name ?? string.Empty, filas));
            } while (reader.NextResult());
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            throw new InvalidOperationException("No pude abrir la planilla. Guardala de nuevo desde Excel como .xlsx y probá otra vez.");
        }

        foreach (var (hoja, filas) in hojas)
        {
            if (Armar(Path.GetFileName(nombre), hoja, filas) is { } planilla) return planilla;
        }
        throw new InvalidOperationException("La planilla no tiene datos: tiene que tener una fila de títulos y debajo una fila por cada registro.");
    }

    /// <summary>
    /// Filas copiadas de Excel y pegadas en el chat (vienen separadas con tabulaciones): se tratan como una planilla adjunta.
    /// Devuelve lo que el usuario escribió alrededor y la planilla, o null si el texto no es una tabla.
    /// </summary>
    public static (string Texto, ConsultasIaPlanilla Planilla)? DesdeTextoPegado(string? texto)
    {
        var lineas = (texto ?? string.Empty).ReplaceLineEndings("\n").Split('\n');
        if (lineas.Count(l => l.Contains('\t')) < 2) return null;
        var filas = lineas.Where(l => l.Contains('\t')).Select(l => l.Split('\t').Take(MaxColumnas).Select(c => c.Trim().Trim('"').Trim()).ToList()).ToList();
        var resto = string.Join("\n", lineas.Where(l => !l.Contains('\t'))).Trim();
        return Armar("lista pegada", string.Empty, filas) is { } p ? (resto, p) : null;
    }

    /// <summary>Un texto largo pegado en el chat que no es una tabla: la IA lo lee como un archivo de texto adjunto.</summary>
    public static ConsultasIaPlanilla DeTexto(string texto) => new() { Nombre = "texto pegado", TextoLibre = texto.Length > MaxTexto ? texto[..MaxTexto] : texto };

    /// <summary>
    /// La fila de títulos es la primera con dos o más celdas, salvo que más abajo haya una con el doble de celdas y todas de
    /// texto (arriba suele ir el nombre del proveedor o la fecha). Si esa fila ya trae números en la misma columna que la
    /// siguiente, el archivo no tiene títulos: es el primer renglón y no se puede perder.
    /// </summary>
    private static ConsultasIaPlanilla? Armar(string nombre, string hoja, List<List<string>> filas)
    {
        static int Llenas(List<string> f) => f.Count(c => c.Length > 0);
        var inicio = filas.FindIndex(f => Llenas(f) >= 2);
        if (inicio < 0) return null;
        for (var i = inicio + 1; i < Math.Min(filas.Count - 1, inicio + 15); i++)
            if (Llenas(filas[i]) >= Llenas(filas[inicio]) * 2 && !filas[i].Any(EsNumero)) { inicio = i; break; }
        if (inicio + 1 < filas.Count && filas[inicio].Where((c, i) => EsNumero(c) && i < filas[inicio + 1].Count && EsNumero(filas[inicio + 1][i])).Any())
            filas.Insert(inicio, []);
        var encabezado = filas[inicio];
        var ancho = filas.Skip(inicio).Max(f => f.Count);
        var usadas = Enumerable.Range(0, ancho)
            .Where(i => (i < encabezado.Count && encabezado[i].Length > 0) || filas.Skip(inicio + 1).Any(f => i < f.Count && f[i].Length > 0)).ToList();
        var columnas = new List<string>();
        foreach (var i in usadas)
        {
            var titulo = i < encabezado.Count && encabezado[i].Length > 0 ? encabezado[i] : $"Columna {Letra(i)}";
            var n = 2;
            var unico = titulo;
            while (columnas.Contains(unico, StringComparer.OrdinalIgnoreCase)) unico = $"{titulo} ({n++})";
            columnas.Add(unico);
        }
        var datos = filas.Skip(inicio + 1)
            .Select(f => (IReadOnlyList<string>)usadas.Select(i => i < f.Count ? f[i] : string.Empty).ToList())
            .Where(f => f.Any(c => c.Length > 0)).ToList();
        if (datos.Count == 0) return null;
        return new ConsultasIaPlanilla
        {
            Nombre = nombre, Hoja = hoja, Columnas = columnas,
            Filas = datos.Take(MaxFilas).ToList(), Recortada = datos.Count > MaxFilas
        };
    }

    private static bool EsNumero(string celda) => celda.Any(char.IsDigit) && celda.All(c => char.IsDigit(c) || c is '.' or ',' or '$' or ' ' or '-' or '%');

    /// <summary>Lo que ve la IA: títulos y algunas filas de muestra, nunca la planilla entera.</summary>
    /// <param name="yaEstaba">La adjuntó en un mensaje anterior de la misma charla.</param>
    public string ParaLaIa(bool yaEstaba = false)
    {
        var sb = new StringBuilder();
        if (yaEstaba) sb.AppendLine("[Esto lo adjuntó en un mensaje anterior de la charla y lo seguís teniendo. Usalo solo si el último mensaje se refiere a eso; no se lo pidas de nuevo.]");
        if (!EsTabla)
        {
            sb.Append($"[El usuario adjuntó el archivo \"{Nombre}\" ({Descripcion}). ");
            sb.Append(TextoLibre is not null ? "Su contenido está abajo. " : "Va adjunto: leelo. ");
            sb.Append("No es una planilla: si pide cargar lo que tiene, usá las herramientas de alta por chat con los datos que leas, sin inventar nada. " +
                      "Si algo no se lee bien, decilo.]");
            if (TextoLibre is not null) sb.Append("\n\n").Append(TextoLibre);
            return sb.ToString();
        }
        sb.AppendLine($"[El usuario adjuntó la planilla \"{Nombre}\" ({Filas.Count} filas de datos{(Recortada ? $", se toman las primeras {MaxFilas}" : "")}).");
        sb.AppendLine("Columnas: " + string.Join(" | ", Columnas));
        sb.AppendLine("Primeras filas:");
        foreach (var f in Filas.Take(FilasMuestra))
            sb.AppendLine(string.Join(" | ", f.Select(c => c.Length > 60 ? c[..60] : c)));
        sb.Append("Para cargar estas filas usá la herramienta de planilla e indicá qué columna tiene cada dato; se procesan todas las filas.]");
        return sb.ToString();
    }

    /// <summary>Índice de la columna con ese título (sin distinguir mayúsculas), o -1.</summary>
    public int Indice(string? columna)
    {
        if (string.IsNullOrWhiteSpace(columna)) return -1;
        var c = columna.Trim();
        for (var i = 0; i < Columnas.Count; i++)
            if (string.Equals(Columnas[i], c, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public static string Valor(IReadOnlyList<string> fila, int indice) => indice >= 0 && indice < fila.Count ? fila[indice] : string.Empty;

    /// <summary>Número escrito a la argentina o a la inglesa ("$ 1.234,50", "1234.5", "1,234.50"). 0 si no es un número.</summary>
    public static decimal Numero(string? texto)
    {
        var t = new string((texto ?? string.Empty).Where(c => char.IsDigit(c) || c is ',' or '.' or '-').ToArray());
        if (t.Length == 0) return 0;
        var coma = t.LastIndexOf(',');
        var punto = t.LastIndexOf('.');
        if (coma >= 0 && punto >= 0)
            t = coma > punto ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        else if (coma >= 0)
            t = t.Count(c => c == ',') == 1 && t.Length - coma - 1 != 3 ? t.Replace(',', '.') : t.Replace(",", "");
        else if (punto >= 0 && (t.Count(c => c == '.') > 1 || t.Length - punto - 1 == 3))
            t = t.Replace(".", ""); // "1.500" escrito a mano es mil quinientos (las celdas numéricas nunca llegan así: ver Texto)
        return decimal.TryParse(t, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static string Texto(object? v) => v switch
    {
        null or DBNull => string.Empty,
        double d when d == Math.Truncate(d) && Math.Abs(d) < 1e15 => ((long)d).ToString(CultureInfo.InvariantCulture),
        // Con tres decimales justos se agrega un cero ("2.1250"): así no se confunde con un "2.125" escrito a mano (dos mil).
        double d => d.ToString("0.############", CultureInfo.InvariantCulture) is var x && x.IndexOf('.') is var i && i >= 0 && x.Length - i - 1 == 3 ? x + "0" : x,
        DateTime f => f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        _ => (Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty).Trim()
    };

    private static string Letra(int i) => i < 26 ? ((char)('A' + i)).ToString() : Letra(i / 26 - 1) + (char)('A' + i % 26);
}
