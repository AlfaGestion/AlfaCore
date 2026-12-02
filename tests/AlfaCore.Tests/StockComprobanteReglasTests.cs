using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class StockComprobanteReglasTests
{
    [Theory]
    [InlineData("FC", "S", -1)]
    [InlineData("FP", "S", -1)]
    [InlineData("FCC", "E", 1)]
    [InlineData("NC", "E", 1)]
    [InlineData("NCC", "S", -1)]
    [InlineData("IR", " e ", 1)]
    // Sin marca E/S se usa la tabla fija del legacy.
    [InlineData("FC", null, -1)]
    [InlineData("FPC", "", 1)]
    [InlineData("RMC", null, 1)]
    public void Signo_sale_de_la_marca_ES_o_de_la_tabla_fija(string tc, string? es, int esperado)
        => Assert.Equal(esperado, StockComprobanteReglas.Signo(tc, es));

    [Theory]
    [InlineData("NP", null)]
    [InlineData("CBCT", null)]
    [InlineData("PR", "")]
    public void Un_comprobante_sin_marca_ni_tabla_no_mueve_stock(string tc, string? es)
    {
        Assert.Null(StockComprobanteReglas.Signo(tc, es));
        Assert.False(StockComprobanteReglas.MueveStock(tc, es, true));
    }

    [Fact]
    public void Los_remitos_de_venta_solo_descargan_si_la_configuracion_lo_permite()
    {
        Assert.False(StockComprobanteReglas.MueveStock("RM", "S", false));
        Assert.True(StockComprobanteReglas.MueveStock("RM", "S", true));
        Assert.True(StockComprobanteReglas.MueveStock("FC", "S", false));
    }

    [Theory]
    [InlineData("FC", "", false, true)]
    [InlineData("FC", null, false, true)]
    [InlineData("FC", "PRODUCCION", false, false)]
    [InlineData("FC", " produccion ", false, false)]
    [InlineData("FC", "", true, false)]
    [InlineData("AJP", "", false, false)]
    [InlineData("AJN", "", false, false)]
    [InlineData("IR", "", false, true)]
    public void DescargaInsumos_respeta_procedencia_configuracion_y_ajustes(string tc, string? procedencia, bool enProduccion, bool esperado)
        => Assert.Equal(esperado, StockComprobanteReglas.DescargaInsumos(tc, procedencia, enProduccion));

    [Fact]
    public void CantidadInsumo_multiplica_la_formula_por_lo_vendido_o_divide_por_cien_si_es_porcentual()
    {
        Assert.Equal(7.5m, StockComprobanteReglas.CantidadInsumo(1.5m, 5m, false));
        Assert.Equal(0.75m, StockComprobanteReglas.CantidadInsumo(15m, 5m, true));
    }

    [Theory]
    [InlineData("SI", false, true)]
    [InlineData("si", false, true)]
    [InlineData("1", false, true)]
    [InlineData("NO", true, false)]
    [InlineData("", true, true)]
    [InlineData(null, false, false)]
    public void EsSi_acepta_las_variantes_y_usa_el_valor_por_defecto_si_esta_vacio(string? valor, bool porDefecto, bool esperado)
        => Assert.Equal(esperado, StockComprobanteReglas.EsSi(valor, porDefecto));
}
