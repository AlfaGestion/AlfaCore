using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Descuento final de la carga de ventas: reparto en los renglones, importe exacto y permiso.</summary>
public sealed class CargaComprobantesDescuentoFinalTests
{
    private static CargaComprobantesContexto Contexto(bool permiso = true) => new()
    {
        Decimales = 2, PreciosFinales = true, PreciosFinalesNeto = false, AlicuotaGeneral = 21, DescuentoFinalUsuario = permiso
    };

    private static CargaComprobantesOrigen Origen(params (decimal Neto, decimal Cantidad)[] renglones) => new()
    {
        Tc = "DIRECTA", DatosCalculoDisponibles = true,
        Lineas = renglones.Select((r, i) => new CargaComprobantesLineaOrigen
        {
            Id = i + 1, Secuencia = i + 1, Articulo = $"A{i + 1}", CantidadOriginal = r.Cantidad, Pendiente = r.Cantidad,
            PrecioSinIva = r.Neto, Precio = decimal.Round(r.Neto * 1.21m, 4), AlicuotaIva = 21
        }).ToList()
    };

    private static decimal Total(CargaComprobantesOrigen o, CargaComprobantesContexto c)
        => CargaComprobantesCalculador.Calcular(o, c, o.Lineas.Select(x => new CargaComprobantesCantidad { LineaId = x.Id, Cantidad = x.CantidadOriginal }).ToList()).Total;

    [Fact]
    public void SinDescuentoNoToca()
    {
        var o = Origen((1000m, 1m));
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC" }, o, Contexto());
        Assert.Equal(0m, o.Lineas[0].Descuento);
    }

    [Fact]
    public void PorcentajeSeSumaAlDelRenglonSinSumarPorcentajes()
    {
        Assert.Equal(19m, CargaComprobantesDescuentoFinal.Combinar(10m, 10m));
        Assert.Equal(10m, CargaComprobantesDescuentoFinal.Combinar(0m, 10m));
        Assert.Equal(10m, CargaComprobantesDescuentoFinal.Combinar(10m, 0m));
    }

    [Fact]
    public void PorcentajeBajaTotalIvaYNeto()
    {
        var o = Origen((1000m, 1m)); var c = Contexto();
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC", DescuentoFinalPorcentaje = 10 }, o, c);
        Assert.Equal(1089m, Total(o, c)); // 900 neto + 189 IVA
    }

    [Theory]
    [InlineData(12.34, 12.34)]
    [InlineData(100.55, 100.55)]
    public void ImporteDejaElTotalExactoAunConVariosRenglones(double descuento, double _)
    {
        var o = Origen((333.33m, 3m), (49.99m, 7m), (1.07m, 11m)); var c = Contexto();
        var antes = Total(o, c);
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC", DescuentoFinalImporte = (decimal)descuento }, o, c);
        Assert.Equal(antes - (decimal)descuento, Total(o, c));
    }

    [Fact]
    public void SinPermisoNoSePuedeDarDescuento()
    {
        var ex = Assert.Throws<CargaComprobantesReglaException>(() =>
            CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC", DescuentoFinalPorcentaje = 5 }, Origen((100m, 1m)), Contexto(permiso: false)));
        Assert.Contains("permiso", ex.Message);
    }

    [Fact]
    public void ElImporteNoPuedeIgualarOSuperarElTotal()
    {
        Assert.Throws<CargaComprobantesReglaException>(() =>
            CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC", DescuentoFinalImporte = 121m }, Origen((100m, 1m)), Contexto()));
    }

    [Fact]
    public void ElDescuentoDelClienteRigeSiNadieCargaOtroYNoPidePermiso()
    {
        var o = Origen((1000m, 1m)); o.DescuentoCliente = 20; var c = Contexto(permiso: false);
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC" }, o, c);
        Assert.Equal(968m, Total(o, c)); // 800 neto + 168 IVA
    }

    [Fact]
    public void UnCeroCargadoAnulaElDescuentoDelClienteYUnImporteManda()
    {
        var c = Contexto();
        var o = Origen((1000m, 1m)); o.DescuentoCliente = 20;
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC", DescuentoFinalPorcentaje = 0 }, o, c);
        Assert.Equal(1210m, Total(o, c));
        var o2 = Origen((1000m, 1m)); o2.DescuentoCliente = 20;
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "FC", DescuentoFinalImporte = 10m }, o2, c);
        Assert.Equal(1200m, Total(o2, c));
    }

    [Fact]
    public void RemitoLlevaElDescuentoEnSusRenglonesYAlFacturarloSeTraslada()
    {
        var o = Origen((1000m, 1m)); o.DescuentoCliente = 20; var c = Contexto();
        CargaComprobantesDescuentoFinal.Aplicar(new() { Tc = "RM" }, o, c);
        Assert.Equal(968m, Total(o, c));
        // Al facturar el remito los renglones vuelven con su descuento (PorcDto) y la liquidación da lo mismo.
        Assert.Equal(20m, o.Lineas[0].Descuento);
    }
}
