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

    // Caso La Nueva: IR general (sin unidad) y el depósito de la unidad 1 con el campo Empresa cargado.
    [Fact]
    public void ElComprobanteGeneralSirveParaCualquierUnidad()
    {
        var tipos = new List<StockMovimientoTipo> { new() { Tc = "IR" }, new() { Tc = "VS", UnidadNegocio = "2" } };
        Assert.Equal("", StockMovimientosCalculo.TipoPara(tipos, "IR", "1")!.UnidadNegocio);
        Assert.Null(StockMovimientosCalculo.TipoPara(tipos, "VS", "1"));
        tipos.Add(new() { Tc = "IR", UnidadNegocio = "1" });
        Assert.Equal("1", StockMovimientosCalculo.TipoPara(tipos, "IR", "1")!.UnidadNegocio);
    }

    [Theory]
    [InlineData("1", "", "1", "1")]   // DepositoDefault de la unidad, aunque tenga Empresa
    [InlineData("1", "7", "1", "7")]  // manda el depósito del comprobante
    [InlineData("1", "", "", "1")]    // sin DepositoDefault: el de la unidad
    [InlineData("2", "", "1", "2")]   // otra unidad no produce en el depósito default de la 1
    [InlineData("3", "", "1", "1")]   // unidad sin depósito: el default compartido
    [InlineData("3", "", "2", "")]    // ni propio ni compartido
    public void DepositoDeLaOrden(string unidad, string delComprobante, string porDefecto, string esperado)
    {
        var depositos = new List<StockMovimientoDeposito>
        {
            new() { Codigo = "1", UnidadNegocio = "1", Compartido = true, Empresa = "LANUEVA" },
            new() { Codigo = "2", UnidadNegocio = "2" }
        };
        Assert.Equal(esperado, ProduccionOpCalculo.Deposito(depositos, unidad, delComprobante, porDefecto));
    }
}
