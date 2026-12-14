using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class CobroSuscripcionesReglasTests
{
    [Fact]
    public void Token_valido_devuelve_el_cargo_y_el_alterado_no()
    {
        var token = CobroSuscripcionesReglas.CrearToken(125, "clave-de-prueba");

        Assert.Equal(125, CobroSuscripcionesReglas.LeerToken(token, "clave-de-prueba"));
        Assert.Null(CobroSuscripcionesReglas.LeerToken("126" + token[3..], "clave-de-prueba"));
        Assert.Null(CobroSuscripcionesReglas.LeerToken(token, "otra-clave"));
        Assert.Null(CobroSuscripcionesReglas.LeerToken("125", "clave-de-prueba"));
        Assert.Null(CobroSuscripcionesReglas.LeerToken(token, ""));
    }

    [Theory]
    [InlineData("AC-CARGO-7", 7)]
    [InlineData("AC-CARGO-", null)]
    [InlineData("AC-CARGO--3", null)]
    [InlineData("7", null)]
    [InlineData(null, null)]
    public void Solo_reconoce_referencias_propias(string? referencia, int? esperado)
        => Assert.Equal(esperado, CobroSuscripcionesReglas.IdCargoDeReferencia(referencia));

    [Fact]
    public void Vence_al_dia_siguiente_del_inicio_o_de_hoy_si_se_genera_atrasado()
    {
        var hoy = new DateTime(2026, 12, 14, 15, 0, 0);

        Assert.Equal(new DateTime(2026, 12, 15), CobroSuscripcionesReglas.VencimientoAdelantado(new DateTime(2026, 12, 14), hoy));
        Assert.Equal(new DateTime(2026, 12, 15), CobroSuscripcionesReglas.VencimientoAdelantado(new DateTime(2026, 11, 1), hoy));
        Assert.Equal(new DateTime(2027, 1, 2), CobroSuscripcionesReglas.VencimientoAdelantado(new DateTime(2027, 1, 1), hoy));
    }
}
