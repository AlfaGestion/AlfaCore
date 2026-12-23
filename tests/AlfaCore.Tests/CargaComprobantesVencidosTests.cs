using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Control NoFacturaVencidos portado de FiltroCptesVencidos (V_mv_vta.frm).</summary>
public sealed class CargaComprobantesVencidosTests
{
    private static CargaComprobantesVencidos.Vencido V(decimal saldo, string numero = "00000325") => new()
    { Tc = "FP", Sucursal = "0001", Numero = numero, Letra = "X", Vencimiento = new DateTime(2026, 8, 15), Importe = 18937.6m, Saldo = saldo };

    [Fact]
    public void SaldosDeUnPesoOMenosNoBloquean()
    {
        var r = CargaComprobantesVencidos.Filtrar([V(1m), V(0.5m), V(1.01m)]);
        var unico = Assert.Single(r);
        Assert.Equal(1.01m, unico.Saldo);
    }

    [Fact]
    public void MensajeListaElComprobanteConImporteYSaldo()
    {
        var texto = CargaComprobantesVencidos.Mensaje([V(18937.6m)], new DateTime(2026, 12, 23));
        Assert.Contains("No se puede facturar: el cliente tiene 1 comprobante impago vencido", texto);
        Assert.Contains("FP 0001-00000325X", texto);
        Assert.Contains("15/08/2026", texto);
        Assert.Contains("hace 130 días", texto);
        Assert.Contains("$ 18.937,60", texto);
        Assert.Contains("autorizá la excepción", texto);
    }

    [Fact]
    public void MensajeMuestraSoloLosPrimerosVeinte()
    {
        var muchos = Enumerable.Range(1, 25).Select(i => V(100m, i.ToString("D8"))).ToList();
        var texto = CargaComprobantesVencidos.Mensaje(muchos);
        Assert.Contains("00000020X", texto);
        Assert.DoesNotContain("00000021X", texto);
        Assert.Contains("primeros 20", texto);
    }
}
