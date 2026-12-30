using System.Text.RegularExpressions;

namespace AlfaCore.Models;

/// <summary>
/// Nombre de la persona dentro de una plantilla de WhatsApp (2026-12-29, pedido de Evelyn: si no hay nombre, nunca mostrar el teléfono).
/// Meta no acepta un dato vacío: en un saludo ("Hola {{1}}, ...") se completa con "qué tal"; en otro lugar queda para cargarlo a mano.
/// </summary>
public static class PlantillaNombre
{
    public const string SinNombre = "qué tal";

    /// <summary>El primer candidato que sea un nombre de verdad (ni vacío, ni un guion, ni un teléfono, ni "Consumidor Final"), o vacío.</summary>
    public static string Elegir(params string?[] candidatos)
        => candidatos.Select(c => (c ?? string.Empty).Trim())
            .FirstOrDefault(c => c.Any(char.IsLetter) && !c.Contains("consumidor final", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

    /// <summary>Valor para la posición: el nombre, "qué tal" si va en un saludo, o vacío si hay que pedirlo.</summary>
    public static string Valor(string? cuerpo, int posicion, params string?[] candidatos)
    {
        var nombre = Elegir(candidatos);
        return nombre.Length > 0 ? nombre : EsSaludo(cuerpo, posicion) ? SinNombre : string.Empty;
    }

    public static bool EsSaludo(string? cuerpo, int posicion)
        => Regex.IsMatch(cuerpo ?? string.Empty, @"\b(hola|buen d[ií]a|buenos d[ií]as|buenas(\s+(tardes|noches))?)[\s,!*_]*\{\{\s*" + posicion + @"\s*\}\}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool EsVariableDeNombre(string? clave)
        => clave is WhatsAppTemplateVariableCatalog.ContactName or WhatsAppTemplateVariableCatalog.ClienteNombre;
}

/// <summary>Plantillas sin variables asignadas: solo las que hablan de deuda se completan con el saldo y la forma de pago.</summary>
public static class PlantillaDeuda
{
    public static bool HablaDeDeuda(string? cuerpo)
        => Regex.IsMatch(cuerpo ?? string.Empty, @"\b(saldo|deuda|adeud|pago|pagar|abon|venc|cobr)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
