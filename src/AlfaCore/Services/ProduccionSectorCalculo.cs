using System.Globalization;

namespace AlfaCore.Services;

/// <summary>Reglas puras de los sectores de producción.</summary>
public static class ProduccionSectorCalculo
{
    public const int LargoMaximo = 40;
    public const int LargoCodigo = 4;

    /// <summary>Lista de sectores escrita con punto y coma, coma o un sector por renglón. Sin repetidos ni vacíos.</summary>
    public static List<string> Parse(string? texto)
        => (texto ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Length > LargoMaximo ? x[..LargoMaximo].TrimEnd() : x)
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// Sector que se llama igual que la familia del artículo (sin mirar mayúsculas ni tildes). Las familias son
    /// jerárquicas por prefijo de código: gana la más específica que tenga sector. Vacío si ninguna coincide.
    /// Misma regla que <see cref="ProduccionSectorService.SqlSectorPorDefecto"/>.
    /// </summary>
    public static string PorFamilia(string? codigoFamilia, IEnumerable<(string Codigo, string Descripcion)> familias, IReadOnlyList<string> sectores)
    {
        var codigo = (codigoFamilia ?? "").Trim();
        if (codigo.Length == 0) return "";
        var comparador = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions opciones = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return familias
            .Select(f => (Codigo: f.Codigo.Trim(), Descripcion: f.Descripcion.Trim()))
            .Where(f => f.Codigo.Length > 0 && codigo.StartsWith(f.Codigo, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Codigo.Length)
            .Select(f => sectores.FirstOrDefault(s => comparador.Compare(s.Trim(), f.Descripcion, opciones) == 0))
            .FirstOrDefault(s => s is not null) ?? "";
    }

    /// <summary>El sector propio del artículo manda; si no tiene, vale el de defecto (familia y, si no, rubro).</summary>
    public static string Efectivo(string? propio, string? delRubro)
        => string.IsNullOrWhiteSpace(propio) ? (delRubro ?? "").Trim() : propio.Trim();

    /// <summary>Código sin blancos ni mayúsculas distintas: dos códigos son el mismo si recortados son iguales sin importar el caso.</summary>
    public static string NormalizarCodigo(string? codigo) => (codigo ?? "").Trim().ToUpperInvariant();

    /// <summary>Errores del alta o cambio de un sector; vacío si está bien.</summary>
    public static List<string> Validar(string? codigo, string? descripcion)
    {
        var errores = new List<string>();
        var cod = (codigo ?? "").Trim();
        var desc = (descripcion ?? "").Trim();
        if (desc.Length == 0) errores.Add("La descripción es obligatoria.");
        if (desc.Length > LargoMaximo) errores.Add($"La descripción admite hasta {LargoMaximo} caracteres.");
        if (desc.Contains(';')) errores.Add("La descripción no puede llevar punto y coma.");
        if (cod.Length > LargoCodigo) errores.Add($"El código admite hasta {LargoCodigo} caracteres.");
        if (cod.Any(c => !char.IsLetterOrDigit(c))) errores.Add("El código lleva solo letras y números, sin espacios.");
        return errores;
    }

    /// <summary>Próximo código numérico libre (el mayor numérico + 1); null si no entra en el ancho del código.</summary>
    public static string? SiguienteCodigo(IEnumerable<string> existentes)
    {
        var mayor = 0;
        foreach (var c in existentes)
            if (int.TryParse(c.Trim(), out var n) && n > mayor) mayor = n;
        var siguiente = (mayor + 1).ToString();
        return siguiente.Length <= LargoCodigo ? siguiente : null;
    }

    /// <summary>Un código numérico se muestra alineado a la derecha; uno alfanumérico, a la izquierda.</summary>
    public static bool EsNumerico(string? codigo)
    {
        var c = (codigo ?? "").Trim();
        return c.Length > 0 && c.All(char.IsDigit);
    }
}
