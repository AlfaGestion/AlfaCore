using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

public class ContabilidadRedondeosTests
{
    private static AsientoDesbalanceado A(decimal dif) => new(12, 1, new DateTime(2026, 12, 9), "FC", "0015-00045786 B", "", 3, dif);

    [Fact]
    public void Solo_cuenta_como_ajustables_las_diferencias_dentro_de_la_tolerancia()
    {
        // FERNANDEZF2 10/12/2026: centavos de compras ARCA y NC de ventas, la FP de 2,38 y la FC de 6.000.
        var r = new SumasSaldosResultado { ToleranciaRedondeo = 1m, Desbalanceados = [A(0.01m), A(-0.03m), A(1m), A(2.38m), A(6000m)] };
        Assert.Equal(3, r.AjustablesPorRedondeo);

        r.ToleranciaRedondeo = 5m;
        Assert.Equal(4, r.AjustablesPorRedondeo);
    }
}
