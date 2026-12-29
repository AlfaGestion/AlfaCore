namespace AlfaCore.Models;

/// <summary>Reglas comunes sobre el WhatsApp de un chat cuando hay varios números o alguno se dio de baja.</summary>
public static class WhatsAppNumeroParaChat
{
    /// <summary>Condición SQL: la conversación es de un WhatsApp dado de baja. Sin número asignado no cuenta.</summary>
    public static string DadoDeBajaSql(string alias)
        => $"EXISTS (SELECT 1 FROM dbo.CONV_WHATSAPP_NUMEROS numBaja WHERE numBaja.IdNumero = {alias}.IdNumeroWhatsApp AND numBaja.Activo = 0)";

    /// <summary>
    /// Orden: el último WhatsApp usado con esa persona, el predeterminado de la empresa, el primero que se cargó.
    /// Null cuando la empresa manda por la configuración anterior (sin fila propia) o no hay ninguno disponible.
    /// </summary>
    public static int? Elegir(
        IReadOnlyList<ConversacionWhatsAppNumeroDto> todos,
        IReadOnlyList<ConversacionWhatsAppNumeroDto> usables,
        string? phoneNumberIdPredeterminado,
        int? ultimoUsado)
    {
        if (ultimoUsado is int ultimo && usables.Any(n => n.IdNumero == ultimo))
            return ultimo;

        var predeterminado = (phoneNumberIdPredeterminado ?? string.Empty).Trim();
        if (predeterminado.Length > 0)
        {
            if (usables.FirstOrDefault(n => EsMismo(n, predeterminado)) is { } propio)
                return propio.IdNumero;
            if (!todos.Any(n => EsMismo(n, predeterminado)))
                return null;
        }

        return usables.OrderBy(n => n.IdNumero).FirstOrDefault()?.IdNumero;
    }

    private static bool EsMismo(ConversacionWhatsAppNumeroDto numero, string phoneNumberId)
        => string.Equals((numero.PhoneNumberId ?? string.Empty).Trim(), phoneNumberId, StringComparison.OrdinalIgnoreCase);
}
