using System.Globalization;
using System.Text.Json;
using AlfaCore.Models;
using ClosedXML.Excel;

namespace AlfaCore.Services;

/// <summary>
/// Una percepción informada por quien la hizo, según Mis Retenciones (IVA) o ARBA (Ingresos Brutos). <c>Comprobante</c> son los
/// dígitos tal como vienen, sin ceros a la izquierda: cada agente rellena distinto el punto de venta y el número.
/// </summary>
public sealed record ArcaPercepcionInformada(string Cuit, string Clase, string Comprobante, DateTime? Fecha, decimal Importe);

/// <summary>Contenido de un archivo de percepciones. <c>Cuit</c> es el del contribuyente (ARBA lo trae; Mis Retenciones no).</summary>
public sealed record ArcaPercepcionesArchivo(bool Iibb, string Cuit, IReadOnlyList<ArcaPercepcionInformada> Percepciones);

/// <summary>Lo informado para un comprobante. Solo si <c>Completo</c> cubre todos sus otros tributos.</summary>
public sealed record ArcaPercepcionCruce(decimal Iva, decimal Iibb, bool Completo, string Nota);

/// <summary>
/// Separa «Otros tributos» de Mis Comprobantes cruzando cada comprobante con lo que los agentes informaron:
/// Mis Retenciones de ARCA (percepciones de IVA) y el archivo de percepciones de ARBA (Ingresos Brutos).
/// </summary>
public static class ControlArcaPercepciones
{
    /// <summary>Códigos de impuesto de ARCA que corresponden a IVA (SICORE).</summary>
    private static readonly string[] ImpuestosIva = ["216", "767"];
    private const decimal Tolerancia = 0.05m;
    private static readonly CultureInfo Argentina = CultureInfo.GetCultureInfo("es-AR");

    public static ArcaPercepcionesArchivo Leer(ConciliacionArchivo archivo, CancellationToken ct = default)
    {
        XLWorkbook wb;
        try { wb = ConciliacionArchivoTabular.Abrir(archivo, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { throw new InvalidOperationException($"No se pudo leer «{archivo.Nombre}». Subí el Excel tal como lo descargaste."); }
        using (wb)
        {
            var filas = wb.Worksheets.First().RowsUsed().ToList();
            var cuit = "";
            foreach (var (fila, indice) in filas.Take(15).Select((f, i) => (f, i)))
            {
                var primera = fila.Cell(1).GetString().Trim();
                if (primera.StartsWith("CUIT:", StringComparison.OrdinalIgnoreCase)) cuit = Digitos(primera);
                var columnas = fila.CellsUsed().GroupBy(c => Titulo(c.GetString())).ToDictionary(g => g.Key, g => g.First().Address.ColumnNumber);
                if (columnas.ContainsKey("cuit agente ret./perc.") && columnas.ContainsKey("impuesto"))
                    return new(false, cuit, MisRetenciones(filas.Skip(indice + 1), columnas));
                if (columnas.ContainsKey("cuit agente") && columnas.ContainsKey("importe percibido"))
                    return new(true, cuit, Arba(filas.Skip(indice + 1), columnas));
            }
            throw new InvalidOperationException($"«{archivo.Nombre}» no es un archivo reconocido. Se admiten Mis Retenciones de ARCA y el de percepciones (PerAgente) de ARBA.");
        }
    }

    private static List<ArcaPercepcionInformada> MisRetenciones(IEnumerable<IXLRow> filas, Dictionary<string, int> col)
    {
        var lista = new List<ArcaPercepcionInformada>();
        foreach (var f in filas)
        {
            if (!ImpuestosIva.Contains(Texto(f, col, "impuesto")) || !Titulo(Texto(f, col, "descripcion operacion")).StartsWith("percep", StringComparison.Ordinal))
                continue;
            Agregar(lista, Texto(f, col, "cuit agente ret./perc."), Clase(Texto(f, col, "descripcion comprobante")), Texto(f, col, "numero comprobante"),
                Fecha(f, col, "fecha comprobante"), Numero(f, col, "importe ret./perc."));
        }
        return lista;
    }

    private static List<ArcaPercepcionInformada> Arba(IEnumerable<IXLRow> filas, Dictionary<string, int> col)
    {
        var lista = new List<ArcaPercepcionInformada>();
        foreach (var f in filas)
            Agregar(lista, Texto(f, col, "cuit agente"), Clase(Texto(f, col, "tipo comprobante")), Texto(f, col, "nro. comprobante"),
                Fecha(f, col, "fecha percepcion"), Numero(f, col, "importe percibido"));
        return lista;
    }

    private static void Agregar(List<ArcaPercepcionInformada> lista, string cuit, string clase, string comprobante, DateTime? fecha, decimal importe)
    {
        var doc = Digitos(cuit);
        var digitos = Digitos(comprobante).TrimStart('0');
        if (doc.Length == 0 || digitos.Length == 0 || importe == 0) return;
        lista.Add(new(doc, clase, digitos, fecha, importe));
    }

    /// <summary>Punto de venta y número pegados con ceros en el medio; o solo el número, y entonces se exige la misma fecha.</summary>
    private static bool EsElComprobante(ArcaPercepcionInformada p, ArcaMisComprobante c)
    {
        var punto = c.PuntoVenta.ToString(CultureInfo.InvariantCulture);
        var numero = c.NumeroDesde.ToString(CultureInfo.InvariantCulture);
        if (p.Comprobante == numero) return p.Fecha?.Date == c.Fecha.Date;
        return p.Comprobante.Length >= punto.Length + numero.Length
            && p.Comprobante.StartsWith(punto, StringComparison.Ordinal) && p.Comprobante.EndsWith(numero, StringComparison.Ordinal)
            && p.Comprobante.AsSpan(punto.Length, p.Comprobante.Length - punto.Length - numero.Length).IndexOfAnyExcept('0') < 0;
    }

    public static ArcaPercepcionCruce Cruzar(ArcaMisComprobante comprobante,
        IReadOnlyList<ArcaPercepcionInformada> iva, IReadOnlyList<ArcaPercepcionInformada> iibb)
    {
        var doc = Digitos(comprobante.DocContraparte);
        // Los importes van con su signo (las anulaciones restan) y al final se toma el valor absoluto, como en las notas de crédito.
        decimal Sumar(IReadOnlyList<ArcaPercepcionInformada> lista) => Math.Abs(lista.Where(p => p.Cuit == doc
            && (p.Clase.Length == 0 || p.Clase == comprobante.Clase) && EsElComprobante(p, comprobante)).Sum(p => p.Importe));

        var enIva = Sumar(iva);
        var enIibb = Sumar(iibb);
        var total = enIva + enIibb;
        var otros = comprobante.OtrosTributos;
        if (total == 0) return new(0, 0, false, "No figura en los archivos.");
        if (total > otros + Tolerancia)
            return new(enIva, enIibb, false, $"Informan más que los otros tributos (IVA {N(enIva)} · IIBB {N(enIibb)}). Revisá la factura.");
        if (total < otros - Tolerancia)
            return new(enIva, enIibb, false, $"Informado: IVA {N(enIva)} · IIBB {N(enIibb)}. Faltan {N(otros - total)}.");
        // Diferencias de centavos: el reparto nunca puede superar los otros tributos.
        if (total > otros) { if (enIva >= enIibb) enIva -= total - otros; else enIibb -= total - otros; }
        return new(enIva, enIibb, true, "Completado con lo informado.");
    }

    // ── Guardado por CUIT y mes ─────────────────────────────────────────────────────────────────

    private static readonly SemaphoreSlim Escritura = new(1, 1);

    /// <summary>Junta lo de varias bajadas sin repetir: cada percepción queda las veces que más aparece en una misma fuente.</summary>
    public static List<ArcaPercepcionInformada> Unir(params IReadOnlyList<ArcaPercepcionInformada>[] fuentes)
        => fuentes.SelectMany(f => f.GroupBy(p => p).Select(g => (Percepcion: g.Key, Veces: g.Count())))
            .GroupBy(x => x.Percepcion).SelectMany(g => Enumerable.Repeat(g.Key, g.Max(x => x.Veces))).ToList();

    private static string Ruta(string carpeta, string cuit, bool iibb, DateTime mes)
        => LibroIvaArcaValidator.CuitValido(cuit) && cuit.All(char.IsAsciiDigit)
            ? Path.Combine(carpeta, $"PERC_{(iibb ? "IIBB" : "IVA")}_{cuit}_{mes.ToString("yyyyMM", CultureInfo.InvariantCulture)}.json")
            : throw new InvalidOperationException("El CUIT no es válido para guardar percepciones.");

    private static DateTime Mes(DateTime fecha) => new(fecha.Year, fecha.Month, 1);

    /// <summary>Meses de los comprobantes y sus vecinos: la percepción puede estar fechada unos días antes o después.</summary>
    private static IEnumerable<DateTime> Meses(IEnumerable<DateTime> fechas)
        => fechas.Select(Mes).SelectMany(m => new[] { m.AddMonths(-1), m, m.AddMonths(1) }).Distinct();

    private static async Task<List<ArcaPercepcionInformada>> LeerGuardadoAsync(string ruta, CancellationToken ct)
        => File.Exists(ruta) ? JsonSerializer.Deserialize<List<ArcaPercepcionInformada>>(await File.ReadAllTextAsync(ruta, ct)) ?? [] : [];

    /// <summary>Guarda cada percepción en el archivo de su mes, sumándola a lo que ya había de ese CUIT.</summary>
    public static async Task GuardarAsync(string carpeta, string cuit, ArcaPercepcionesArchivo archivo, CancellationToken ct = default)
    {
        var fechadas = archivo.Percepciones.Where(p => p.Fecha is not null).ToList();
        if (fechadas.Count == 0) return;
        // Las que no traen fecha van al mes principal del archivo.
        var principal = fechadas.GroupBy(p => Mes(p.Fecha!.Value)).OrderByDescending(g => g.Count()).First().Key;
        await Escritura.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(carpeta);
            foreach (var mes in archivo.Percepciones.GroupBy(p => p.Fecha is { } f ? Mes(f) : principal))
            {
                var ruta = Ruta(carpeta, cuit, archivo.Iibb, mes.Key);
                var temporal = ruta + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllTextAsync(temporal, JsonSerializer.Serialize(Unir(await LeerGuardadoAsync(ruta, ct), mes.ToList())), ct);
                    File.Move(temporal, ruta, true);
                }
                finally { if (File.Exists(temporal)) File.Delete(temporal); }
            }
        }
        finally { Escritura.Release(); }
    }

    public static async Task<(IReadOnlyList<ArcaPercepcionInformada> Iva, IReadOnlyList<ArcaPercepcionInformada> Iibb)> CargarAsync(
        string carpeta, string cuit, IEnumerable<DateTime> fechas, CancellationToken ct = default)
    {
        List<ArcaPercepcionInformada> iva = [], iibb = [];
        foreach (var mes in Meses(fechas))
        {
            iva.AddRange(await LeerGuardadoAsync(Ruta(carpeta, cuit, false, mes), ct));
            iibb.AddRange(await LeerGuardadoAsync(Ruta(carpeta, cuit, true, mes), ct));
        }
        return (iva, iibb);
    }

    /// <summary>Borra lo guardado de ese CUIT en los mismos meses que se cargan (por si se subió el archivo de otro).</summary>
    public static void Quitar(string carpeta, string cuit, IEnumerable<DateTime> fechas)
    {
        foreach (var mes in Meses(fechas))
            foreach (var iibb in new[] { false, true })
                if (File.Exists(Ruta(carpeta, cuit, iibb, mes))) File.Delete(Ruta(carpeta, cuit, iibb, mes));
    }

    private static string N(decimal v) => v.ToString("N2", Argentina);
    private static string Digitos(string v) => new(v.Where(char.IsAsciiDigit).ToArray());

    private static string Titulo(string v) => new string(v.Trim().ToLowerInvariant()
        .Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    private static string Clase(string texto)
    {
        var t = Titulo(texto);
        if (t == "f" || t.StartsWith("factura", StringComparison.Ordinal)) return "FC";
        if (t == "c" || t.Contains("credito", StringComparison.Ordinal)) return "NC";
        if (t == "d" || t.Contains("debito", StringComparison.Ordinal)) return "ND";
        return "";
    }

    private static string Texto(IXLRow f, Dictionary<string, int> col, string nombre)
        => col.TryGetValue(nombre, out var c) ? f.Cell(c).Value.ToString(CultureInfo.InvariantCulture).Trim() : "";

    private static decimal Numero(IXLRow f, Dictionary<string, int> col, string nombre)
    {
        if (!col.TryGetValue(nombre, out var c)) return 0;
        var celda = f.Cell(c);
        if (celda.DataType == XLDataType.Number) return Math.Round((decimal)celda.GetDouble(), 2);
        var texto = celda.GetString().Trim();
        var cultura = texto.Contains(',') ? Argentina : CultureInfo.InvariantCulture;
        return decimal.TryParse(texto, NumberStyles.Number, cultura, out var v) ? Math.Round(v, 2) : 0;
    }

    private static DateTime? Fecha(IXLRow f, Dictionary<string, int> col, string nombre)
    {
        if (!col.TryGetValue(nombre, out var c)) return null;
        var celda = f.Cell(c);
        if (celda.DataType == XLDataType.DateTime) return celda.GetDateTime().Date;
        return DateTime.TryParseExact(celda.GetString().Trim(), ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }
}
