namespace AlfaCore.Services;

/// <summary>Reglas puras de los sectores de producción.</summary>
public static class ProduccionSectorCalculo
{
    public const int LargoMaximo = 40;

    /// <summary>Lista de sectores escrita con punto y coma, coma o un sector por renglón. Sin repetidos ni vacíos.</summary>
    public static List<string> Parse(string? texto)
        => (texto ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Length > LargoMaximo ? x[..LargoMaximo].TrimEnd() : x)
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>El sector propio del artículo manda; si no tiene, vale el de su rubro.</summary>
    public static string Efectivo(string? propio, string? delRubro)
        => string.IsNullOrWhiteSpace(propio) ? (delRubro ?? "").Trim() : propio.Trim();
}
