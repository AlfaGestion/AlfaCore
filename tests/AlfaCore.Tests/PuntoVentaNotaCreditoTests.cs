using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class PuntoVentaNotaCreditoTests
{
    [Theory]
    [InlineData("NC", true)]
    [InlineData("ncfp", true)]
    [InlineData(" NC ", true)]
    [InlineData("FC", false)]
    [InlineData("NP", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void EsNotaCredito_reconoce_NC_y_NCFP(string? tc, bool esperado)
        => Assert.Equal(esperado, PuntoVentaNotaCredito.EsNotaCredito(tc));

    [Theory]
    [InlineData("NC", null, null)]
    [InlineData("NC", "", "000100000001B")]
    [InlineData("NC", "FC", "")]
    [InlineData("NCFP", "  ", "  ")]
    public void Sin_comprobante_origen_la_nota_de_credito_no_continua(string tc, string? tcOrigen, string? comprobante)
    {
        var error = PuntoVentaNotaCredito.Validar(tc, tcOrigen, comprobante);
        Assert.NotNull(error);
        Assert.Contains("comprobante origen", error);
    }

    [Theory]
    [InlineData("NC", "FC")]
    [InlineData("NC", "nd")]
    [InlineData("NC", "RM")]
    [InlineData("NCFP", "FP")]
    [InlineData("NCFP", "RM")]
    public void Con_un_origen_del_tipo_correcto_no_hay_error(string tc, string tcOrigen)
        => Assert.Null(PuntoVentaNotaCredito.Validar(tc, tcOrigen, "000100000001B"));

    [Theory]
    [InlineData("NC", "FP")]
    [InlineData("NCFP", "FC")]
    [InlineData("NC", "NC")]
    public void Un_origen_de_otro_tipo_se_rechaza(string tc, string tcOrigen)
        => Assert.Contains("no puede corregir", PuntoVentaNotaCredito.Validar(tc, tcOrigen, "000100000001B"));

    [Fact]
    public void Lo_que_no_es_nota_de_credito_no_valida_nada()
        => Assert.Null(PuntoVentaNotaCredito.Validar("FC", null, null));

    [Theory]
    [InlineData("0006-00031084 B", "000600031084B")]
    [InlineData(" 846 ", "846")]
    [InlineData(null, "")]
    public void NormalizarBusqueda_deja_solo_letras_y_digitos(string? texto, string esperado)
        => Assert.Equal(esperado, PuntoVentaNotaCredito.NormalizarBusqueda(texto));
}

public sealed class PuntoVentaAutorizacionTests
{
    [Fact]
    public void Cada_motivo_usa_su_propia_clave()
    {
        Assert.Equal("c", PuntoVentaAutorizacion.ClaveParaMotivo(PuntoVentaMotivoClave.Cancelar, "c", "n", "nc"));
        Assert.Equal("n", PuntoVentaAutorizacion.ClaveParaMotivo(PuntoVentaMotivoClave.CantidadNegativa, "c", "n", "nc"));
        Assert.Equal("nc", PuntoVentaAutorizacion.ClaveParaMotivo(PuntoVentaMotivoClave.NotaCredito, "c", "n", "nc"));
    }

    [Fact]
    public void Un_motivo_sin_clave_configurada_no_pide_nada()
    {
        Assert.Equal("", PuntoVentaAutorizacion.ClaveParaMotivo(PuntoVentaMotivoClave.NotaCredito, "c", "n", null));
        Assert.Equal("", PuntoVentaAutorizacion.ClaveParaMotivo(PuntoVentaMotivoClave.CantidadNegativa, "c", "  ", "nc"));
    }

    [Theory]
    [InlineData("abc", "abc", true)]
    [InlineData("abc", " abc ", true)]
    [InlineData("abc", "ABC", false)]
    [InlineData("abc", "", false)]
    [InlineData("abc", null, false)]
    [InlineData("", "lo que sea", true)]
    [InlineData(null, null, true)]
    public void EsValida_distingue_mayusculas_y_sin_clave_siempre_pasa(string? configurada, string? ingresada, bool esperado)
        => Assert.Equal(esperado, PuntoVentaAutorizacion.EsValida(configurada, ingresada));
}
