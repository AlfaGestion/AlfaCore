using System.Reflection;
using AlfaCore.Components.Shared.AlfaDesign;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Campo AlfaInput (2026-12-29): al escribir un costo "1250.75" quedaba "75". Con el punto recién tipeado el
/// navegador informa vacío, la pantalla lo convertía en 0 y ese 0 volvía al campo mientras se escribía.
/// </summary>
public sealed class AlfaInputTests
{
    [Theory]
    [InlineData("number", "", "0", "")]
    [InlineData("number", "10.0", "10", "10.0")]
    [InlineData("number", "500", "100", "100")]
    [InlineData("text", "ab", "AB", "AB")]
    public async Task MientrasSeEscribeSoloSeReemplazaSiElValorEsOtro(string tipo, string escrito, string valorPantalla, string esperado)
    {
        var campo = new AlfaInput();
        Poner(campo, nameof(AlfaInput.Type), tipo);
        await Invocar(campo, "UpdateValueAsync", escrito);
        Poner(campo, nameof(AlfaInput.Value), valorPantalla);
        Assert.Equal(esperado, Mostrado(campo));

        await Invocar(campo, "HandleBlurAsync");
        Assert.Equal(valorPantalla, Mostrado(campo));
    }

    private static void Poner(AlfaInput campo, string propiedad, string valor)
        => typeof(AlfaInput).GetProperty(propiedad)!.SetValue(campo, valor);

    private static string? Mostrado(AlfaInput campo)
        => (string?)typeof(AlfaInput).GetProperty("ValorCampo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(campo);

    private static Task Invocar(AlfaInput campo, string metodo, params object?[] args)
        => (Task)typeof(AlfaInput).GetMethod(metodo, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(campo, args)!;
}
