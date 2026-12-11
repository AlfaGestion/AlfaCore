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
}
