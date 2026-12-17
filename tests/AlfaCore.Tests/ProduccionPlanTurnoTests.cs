using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionPlanTurnoTests
{
    private static ProduccionPlanLinea Linea(decimal stock = 0, decimal minimo = 0) =>
        new() { Articulo = "P", Descripcion = "Pan", Unidad = "KG", Stock = stock, Minimo = minimo };

    private static Dictionary<string, decimal> D(decimal v) => new(StringComparer.OrdinalIgnoreCase) { ["P"] = v };
    private static readonly Dictionary<string, decimal> Vacio = new(StringComparer.OrdinalIgnoreCase);
    private static ProduccionPlanCalculo.TurnoEntrada E(decimal pedidos = 0, decimal venta = 0, decimal op = 0) =>
        new(pedidos > 0 ? D(pedidos) : Vacio, venta > 0 ? D(venta) : Vacio, op > 0 ? D(op) : Vacio);

    private static ProduccionPlanLinea Correr(string turno, ProduccionPlanLinea l, ProduccionPlanCalculo.TurnoEntrada m, ProduccionPlanCalculo.TurnoEntrada t)
    {
        ProduccionPlanCalculo.ExplotarTurno([l], turno, m, t, [], []);
        return l;
    }

    [Fact]
    public void DiaEntero_SumaLosDosTurnos()
        => Assert.Equal(100m, Correr("", Linea(), E(pedidos: 60), E(pedidos: 40)).AProducir);

    [Fact]
    public void Manana_SoloPedidosDeLaManana_YElMinimo()
    {
        var l = Correr("Mañana", Linea(minimo: 10), E(pedidos: 60), E(pedidos: 40));
        Assert.Equal(70m, l.AProducir);
    }

    [Fact]
    public void Tarde_ParteDeLoQueSobraDeLaManana()
    {
        // Stock 20; la mañana pide 60 y produce 40 (cubre con el stock) → sobra 0. La tarde pide 40 y produce 40.
        Assert.Equal(40m, Correr("Tarde", Linea(stock: 20), E(pedidos: 60), E(pedidos: 40)).AProducir);
        // Stock 100: la mañana no produce y sobran 40; la tarde pide 40 y no produce.
        var l = Correr("Tarde", Linea(stock: 100), E(pedidos: 60), E(pedidos: 40));
        Assert.Equal(0m, l.AProducir);
        Assert.Equal(40m, l.Stock);
    }

    [Fact]
    public void Tarde_NoDuplicaLaOrdenYaGeneradaEnLaManana()
    {
        // La mañana ya tiene una OP de 60 (pendiente): la tarde solo produce lo de la tarde.
        Assert.Equal(40m, Correr("Tarde", Linea(), E(pedidos: 60, op: 60), E(pedidos: 40)).AProducir);
    }

    [Fact]
    public void Tarde_NoAplicaElMinimo_YUsaLaOpDeLaTarde()
    {
        var l = Correr("Tarde", Linea(minimo: 50), E(pedidos: 60), E(pedidos: 80, op: 10));
        // La mañana produce 110 (60 + mínimo 50) y consume 60: sobran 50. La tarde pide 80 y tiene 10 en OP: faltan 20.
        Assert.Equal(0m, l.Minimo);
        Assert.Equal(20m, l.AProducir);
    }

    [Theory]
    [InlineData("mañana", "Mañana")] [InlineData("Manana", "Mañana")] [InlineData(" TARDE ", "Tarde")] [InlineData("x", "")] [InlineData(null, "")]
    public void NormalizarTurno(string? entrada, string esperado) => Assert.Equal(esperado, ProduccionPlanService.NormalizarTurno(entrada));

    [Theory]
    [InlineData(500, 120, 380)] [InlineData(100, 150, 0)] [InlineData(100, 0, 100)] [InlineData(-5, 0, 0)]
    public void Mostrador_de_evento_es_el_objetivo_menos_los_encargos(double objetivo, double encargos, double esperado)
        => Assert.Equal((decimal)esperado, ProduccionPlanCalculo.MostradorHastaObjetivo((decimal)objetivo, (decimal)encargos));

    [Fact]
    public void Evento_no_cuenta_dos_veces_los_encargos()
    {
        // Objetivo del año pasado 500 (con encargos); este año hay 120 encargos: se produce 120 + 380 = 500, no 620.
        var l = Linea();
        ProduccionPlanCalculo.ExplotarTurno([l], "", E(pedidos: 120, venta: 500), E(), [], [], ventaEsObjetivo: true);
        Assert.Equal(380m, l.VentaEsperada);
        Assert.Equal(500m, l.AProducir);
        // Sin evento (promedio de semanas) los encargos se suman como siempre.
        var m = Linea();
        ProduccionPlanCalculo.ExplotarTurno([m], "", E(pedidos: 120, venta: 500), E(), [], []);
        Assert.Equal(620m, m.AProducir);
    }

    [Fact]
    public void Evento_por_turno_resta_los_encargos_de_cada_turno()
    {
        var l = Linea();
        ProduccionPlanCalculo.ExplotarTurno([l], "Tarde", E(pedidos: 100, venta: 300), E(pedidos: 50, venta: 200), [], [], ventaEsObjetivo: true);
        // Mañana: mostrador 200, produce 300 y consume 300 → sobra 0. Tarde: mostrador 150 + encargos 50 = 200.
        Assert.Equal(150m, l.VentaEsperada);
        Assert.Equal(200m, l.AProducir);
    }
}
