using AlfaCore.Configuration;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class WhatsAppMessagingAccountSelectionTests
{
    private static WhatsAppMessagingAccountSelection Pilot() => new()
    {
        BaseId = 115,
        PhoneNumberId = "1000000000000001",
        WabaId = "2000000000000002",
        MessagingAccountId = "3000000000000003"
    };

    [Fact]
    public void SelectsOnlyTheConfiguredBasePhoneAndWaba()
    {
        var selection = Pilot();
        Assert.Equal(selection.MessagingAccountId, WhatsAppMessagingAccountSelectionPolicy.Resolve(
            [selection], 115, selection.PhoneNumberId, selection.WabaId));
        Assert.Null(WhatsAppMessagingAccountSelectionPolicy.Resolve([selection], 116, selection.PhoneNumberId, selection.WabaId));
        Assert.Null(WhatsAppMessagingAccountSelectionPolicy.Resolve([selection], 115, "123", selection.WabaId));
    }

    [Fact]
    public void RejectsWrongWabaDuplicateAndInvalidAccount()
    {
        var selection = Pilot();
        Assert.Throws<InvalidOperationException>(() => WhatsAppMessagingAccountSelectionPolicy.Resolve(
            [selection], 115, selection.PhoneNumberId, "999"));
        Assert.Throws<InvalidOperationException>(() => WhatsAppMessagingAccountSelectionPolicy.Resolve(
            [selection, selection], 115, selection.PhoneNumberId, selection.WabaId));
        selection.MessagingAccountId = "invalid";
        Assert.Throws<InvalidOperationException>(() => WhatsAppMessagingAccountSelectionPolicy.Resolve(
            [selection], 115, selection.PhoneNumberId, selection.WabaId));
    }

    [Fact]
    public void AddsParameterOnlyWhenSelected()
    {
        var payload = new Dictionary<string, object?> { ["messaging_product"] = "whatsapp" };
        WhatsAppMessagingAccountSelectionPolicy.Apply(payload, null);
        Assert.False(payload.ContainsKey("messaging_account_id"));
        WhatsAppMessagingAccountSelectionPolicy.Apply(payload, "3000000000000003");
        Assert.Equal("3000000000000003", payload["messaging_account_id"]);
    }
}
