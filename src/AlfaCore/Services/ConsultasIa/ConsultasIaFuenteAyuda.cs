using System.Text.RegularExpressions;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Marca que deja la IA del Asistente al final de una respuesta sacada del manual de AlfaCore: [[fuente:ventas/cobrar]].
/// No se muestra; con ella la burbuja ofrece "Guiame" (la guía en pantalla de ese artículo), igual que con la ayuda.
/// </summary>
public static partial class ConsultasIaFuenteAyuda
{
    public const string Ejemplo = "[[fuente:ID]]";
    /// <summary>Prefijo de la pregunta guardada cuando vino con una planilla adjunta.</summary>
    public const string MarcaPlanilla = "📎";

    [GeneratedRegex(@"\s*\[\[fuente:\s*([^\]\s]+)\s*\]\]", RegexOptions.CultureInvariant)]
    private static partial Regex Marca();

    /// <summary>El texto sin la marca y el id del artículo citado (el primero), o null.</summary>
    public static (string Texto, string? Id) Separar(string? respuesta)
    {
        if (string.IsNullOrEmpty(respuesta)) return (respuesta ?? string.Empty, null);
        var m = Marca().Match(respuesta);
        return m.Success ? (Marca().Replace(respuesta, string.Empty).TrimEnd(), m.Groups[1].Value.Trim()) : (respuesta, null);
    }

    public static string SinMarca(string? respuesta) => Separar(respuesta).Texto;
}
