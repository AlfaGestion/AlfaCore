using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionEventoCalculoTests
{
    private static ProduccionEvento Navidad(bool activo = true) => new()
    {
        IdEvento = 1, Nombre = "Navidad", Desde = new DateTime(2026, 12, 23), Hasta = new DateTime(2026, 12, 24),
        RefDesde = new DateTime(2025, 12, 23), Porcentaje = 10, Activo = activo
    };

    [Fact]
    public void Busca_el_evento_y_el_dia_de_referencia_en_el_mismo_lugar()
    {
        var r = ProduccionEventoCalculo.Buscar([Navidad()], new DateTime(2026, 12, 24, 15, 0, 0));
        Assert.NotNull(r);
        Assert.Equal(new DateTime(2025, 12, 24), r!.Value.Referencia);
    }

    [Fact]
    public void No_toma_eventos_inactivos_ni_fechas_fuera_del_rango()
    {
        Assert.Null(ProduccionEventoCalculo.Buscar([Navidad(false)], new DateTime(2026, 12, 24)));
        Assert.Null(ProduccionEventoCalculo.Buscar([Navidad()], new DateTime(2026, 12, 25)));
    }

    [Theory]
    [InlineData(100, 10, 110)] [InlineData(100, -20, 80)] [InlineData(100, -100, 0)] [InlineData(-5, 10, 0)] [InlineData(100, 0, 100)]
    public void Ajusta_por_porcentaje(double ref_, double pct, double esperado)
        => Assert.Equal((decimal)esperado, ProduccionEventoCalculo.Ajustar((decimal)ref_, (decimal)pct));

    [Fact]
    public void Valida_los_datos()
    {
        Assert.Null(ProduccionEventoCalculo.Validar(Navidad()));
        var e = Navidad(); e.Nombre = " "; Assert.NotNull(ProduccionEventoCalculo.Validar(e));
        e = Navidad(); e.Hasta = e.Desde.AddDays(-1); Assert.NotNull(ProduccionEventoCalculo.Validar(e));
        e = Navidad(); e.RefDesde = e.Desde; Assert.NotNull(ProduccionEventoCalculo.Validar(e));
        e = Navidad(); e.Porcentaje = -101; Assert.NotNull(ProduccionEventoCalculo.Validar(e));
    }
}
