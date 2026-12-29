using AlfaCore.Configuration;

namespace AlfaCore.Services;

internal static class WhatsAppMessagingAccountSelectionPolicy
{
    internal static string? Resolve(IEnumerable<WhatsAppMessagingAccountSelection> selections, int baseId, string phoneId, string wabaId)
    {
        var matches = selections.Where(x => x.BaseId == baseId && x.PhoneNumberId == phoneId).ToArray();
        if (matches.Length == 0) return null;
        if (matches.Length != 1 || matches[0].WabaId != wabaId || string.IsNullOrWhiteSpace(wabaId)
            || string.IsNullOrWhiteSpace(matches[0].MessagingAccountId)
            || !matches[0].MessagingAccountId.All(c => c is >= '0' and <= '9'))
            throw new InvalidOperationException("La cuenta de mensajería configurada no coincide con el número y la WABA de esta base.");
        return matches[0].MessagingAccountId;
    }

    internal static void Apply(IDictionary<string, object?> payload, string? messagingAccountId)
    {
        if (!string.IsNullOrWhiteSpace(messagingAccountId))
            payload["messaging_account_id"] = messagingAccountId;
    }
}
