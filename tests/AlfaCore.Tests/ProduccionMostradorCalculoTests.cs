using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProduccionMostradorCalculoTests
{
    private static ProduccionMostradorFila Fila(decimal encargos = 0, decimal evento = 0, decimal total = 0, decimal prom = 0, decimal stock = 0, decimal tanda = 1) =>
        new() { Articulo = "A", Encargos = encargos, BaseEvento = evento, BaseTotalEvento = total, BasePromedio = prom, Stock = stock, Tanda = tanda };

    [Fact]
    public void Evento_mostrador_aplica_el_nivel_y_suma_los_encargos()
    {
        var f = Fila(encargos: 30, evento: 100, stock: 20, tanda: 12);
        Assert.Equal(120m, ProduccionMostradorCalculo.Previsto(f, MetodoMostrador.EventoMostrador, 120));
        // 30 + 120 − 20 = 130 → a la tanda de 12: 132
        Assert.Equal(132m, ProduccionMostradorCalculo.Fabricar(f, MetodoMostrador.EventoMostrador, 120));
    }

    [Fact]
    public void Promedio_usa_el_promedio_sin_encargos()
    {
        var f = Fila(encargos: 10, prom: 84, stock: 24, tanda: 24);
        Assert.Equal(84m, ProduccionMostradorCalculo.Previsto(f, MetodoMostrador.Promedio, 100));
        // 10 + 84 − 24 = 70 → 72
        Assert.Equal(72m, ProduccionMostradorCalculo.Fabricar(f, MetodoMostrador.Promedio, 100));
    }

    [Fact]
    public void Objetivo_total_resta_los_encargos_y_no_baja_de_cero()
    {
        var f = Fila(encargos: 50, total: 200, tanda: 1);
        Assert.Equal(150m, ProduccionMostradorCalculo.Previsto(f, MetodoMostrador.ObjetivoTotal, 100));
        Assert.Equal(200m, ProduccionMostradorCalculo.Fabricar(f, MetodoMostrador.ObjetivoTotal, 100));
        var g = Fila(encargos: 250, total: 200);
        Assert.Equal(0m, ProduccionMostradorCalculo.Previsto(g, MetodoMostrador.ObjetivoTotal, 100));
        Assert.Equal(250m, ProduccionMostradorCalculo.Fabricar(g, MetodoMostrador.ObjetivoTotal, 100));
    }

    [Fact]
    public void Con_stock_de_sobra_no_se_fabrica()
        => Assert.Equal(0m, ProduccionMostradorCalculo.Fabricar(Fila(encargos: 10, evento: 20, stock: 100, tanda: 12), MetodoMostrador.EventoMostrador, 100));

    [Fact]
    public void El_dia_de_referencia_no_se_sale_del_evento()
    {
        var e = new ProduccionEvento { Desde = new DateTime(2026, 12, 23), Hasta = new DateTime(2026, 12, 24), RefDesde = new DateTime(2025, 12, 23) };
        Assert.Equal(new DateTime(2025, 12, 24), ProduccionEventoCalculo.DiaDeReferencia(e, new DateTime(2026, 12, 24)));
        Assert.Equal(new DateTime(2025, 12, 24), ProduccionEventoCalculo.DiaDeReferencia(e, new DateTime(2026, 12, 30)));
        Assert.Equal(new DateTime(2025, 12, 23), ProduccionEventoCalculo.DiaDeReferencia(e, new DateTime(2026, 12, 1)));
    }
}
