using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionOpCalculoTests
{
    [Fact]
    public void LaOperacionDelMotorEsEstable()
    {
        Assert.Equal(ProduccionOpCalculo.Operacion(7, "I"), ProduccionOpCalculo.Operacion(7, "i"));
        Assert.NotEqual(ProduccionOpCalculo.Operacion(7, "I"), ProduccionOpCalculo.Operacion(7, "E"));
        Assert.NotEqual(ProduccionOpCalculo.Operacion(7, "I"), ProduccionOpCalculo.Operacion(8, "I"));
    }

    [Theory]
    [InlineData(OpEstado.Planificada, true, true, true)]
    [InlineData(OpEstado.EnProduccion, false, true, true)]
    [InlineData(OpEstado.Confirmada, false, false, false)]
    [InlineData(OpEstado.Anulada, false, false, false)]
    public void TransicionesPermitidas(OpEstado e, bool iniciar, bool confirmar, bool anular)
    {
        Assert.Equal(iniciar, ProduccionOpCalculo.PuedeIniciar(e));
        Assert.Equal(confirmar, ProduccionOpCalculo.PuedeConfirmar(e));
        Assert.Equal(anular, ProduccionOpCalculo.PuedeAnular(e));
    }

    [Fact]
    public void ConfirmaLaRealOLaPlanificada()
    {
        Assert.Equal(10m, ProduccionOpCalculo.CantidadAConfirmar(new OpLinea { CantidadPlan = 10 }));
        Assert.Equal(8m, ProduccionOpCalculo.CantidadAConfirmar(new OpLinea { CantidadPlan = 10, CantidadReal = 8 }));
        Assert.Equal(0m, ProduccionOpCalculo.CantidadAConfirmar(new OpLinea { CantidadPlan = 10, CantidadReal = -3 }));
        Assert.Equal(-2m, ProduccionOpCalculo.Diferencia(new OpLinea { CantidadPlan = 10, CantidadReal = 8 }));
    }

    [Theory]
    [InlineData(100, 90, -10.0)]
    [InlineData(100, 100, 0.0)]
    [InlineData(0, 5, 0.0)]
    public void PorcentajeDiferencia_calcula_contra_lo_planificado(double plan, double real, double esperado)
        => Assert.Equal((decimal)esperado, ProduccionOpCalculo.PorcentajeDiferencia((decimal)plan, (decimal)real));

    [Fact]
    public void TextoFaltantes_incluye_solo_lo_que_falta()
    {
        var texto = ProduccionOpCalculo.TextoFaltantes(
        [
            new() { Articulo = "H1", Descripcion = "Harina", Unidad = "KG", Necesario = 10, Stock = 4 },
            new() { Articulo = "A1", Descripcion = "Azúcar", Unidad = "KG", Necesario = 2, Stock = 8 }
        ]);
        Assert.Contains("Harina", texto);
        Assert.DoesNotContain("Azúcar", texto);
    }
}
