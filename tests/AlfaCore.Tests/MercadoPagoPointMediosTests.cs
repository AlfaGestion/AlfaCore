using AlfaCore.Services;
using AlfaCore.Services.MercadoPagoPoint;
using Xunit;

namespace AlfaCore.Tests;

public class MercadoPagoPointMediosTests
{
    [Theory]
    [InlineData("failed", "rejected_by_issuer", "rejected_by_issuer")]
    [InlineData("refunded", "", "devuelto")]
    [InlineData("canceled", "", "canceló")]
    public void MuestraMotivoFinal(string estado, string detalle, string esperado)
    {
        var mensaje = PaymentFlowController.MensajeEstadoFinal(new() { Status = estado, StatusDetail = detalle });
        Assert.Contains(esperado, mensaje);
    }

    [Theory]
    [InlineData("SI", "100", " Q1 ", "qr")]
    [InlineData("si", "101", "t2", "debit_card")]
    [InlineData("SI", " T2 ", "", "debit_card")]
    [InlineData("SI", "Q1", "T2", "debit_card")]
    [InlineData("SI", "100", "otro", null)]
    [InlineData("NO", "100", "Q1", null)]
    [InlineData(null, "101", "T2", null)]
    public void OrdenRespetaConfiguracionPoint(string? informar, string codigo, string opcional, string? esperado)
    {
        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Point_Medio_Pago_QR"] = " Q1 ",
            ["Point_Medio_Pago_Tarjeta"] = "T2",
            ["MERCADOPAGO_MEDIO_PAGO_TARJETA"] = "anterior",
            ["Point_Obtener_Medio_Pago_Automatico"] = "SI"
        };
        if (informar != null) valores["Point_Informar_Medio_Pago"] = informar;
        var medios = MercadoPagoPointConfigService.LeerMediosPoint(valores);
        var orden = OrdersService.BuildCreatePayload(new() { TerminalId = "POS1" }, 123.45m,
            "venta-1", "Venta", medios?.Resolver(codigo, opcional));
        var config = orden["config"]!.AsObject();
        Assert.Equal("POS1", config["point"]!["terminal_id"]!.GetValue<string>());
        Assert.Equal("123.45", orden["transactions"]!["payments"]![0]!["amount"]!.GetValue<string>());
        Assert.Equal(esperado != null, config.ContainsKey("payment_method"));
        Assert.Equal(esperado, config["payment_method"]?["default_type"]?.GetValue<string>());
    }
}
