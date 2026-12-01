using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Cálculo de costos al registrar (port de ActualizarCostoPorOC / ProcesoCalculo de V_mv_Cpra).</summary>
public sealed class CompraCostosTests
{
    private static readonly DateTime Hoy=new(2026,12,1);

    [Fact]
    public void NetoCargadoReconstruyeLaListaDelProveedorYSumaFleteYSeguro()
    {
        var a=new CompraCargaService.DatosArticuloCosto{Dto1=20,PorcSeguro=2,Precio2=5};
        var (proveedor,seguro,costo)=CompraCargaService.CalcularCostoRetail(80m,a,importeBruto:false,Hoy,2);
        Assert.Equal(100m,proveedor);   // 80 / (1 - 20%)
        Assert.Equal(2m,seguro);        // 2% de la lista
        Assert.Equal(87m,costo);        // neto 80 + flete 5 + seguro 2
    }

    [Fact]
    public void ImporteBrutoRestaDescuentosYSumaRecargos()
    {
        var a=new CompraCargaService.DatosArticuloCosto{Dto1=20,Rec1=10,PorcSeguro=2};
        var (proveedor,seguro,costo)=CompraCargaService.CalcularCostoRetail(100m,a,importeBruto:true,Hoy,2);
        Assert.Equal(100m,proveedor);
        Assert.Equal(2m,seguro);
        Assert.Equal(90m,costo);        // 100 - 20% = 80, + 10% = 88, + seguro 2
    }

    [Fact]
    public void LosDescuentosDeOfertaSoloValenDentroDelRango()
    {
        var fuera=new CompraCargaService.DatosArticuloCosto{Dto4=10,DtoDesde=new(2026,1,1),DtoHasta=new(2026,1,31)};
        Assert.Equal(100m,CompraCargaService.CalcularCostoRetail(100m,fuera,true,Hoy,2).Costo);
        var dentro=new CompraCargaService.DatosArticuloCosto{Dto4=10,DtoDesde=new(2026,11,1),DtoHasta=new(2026,12,31)};
        Assert.Equal(90m,CompraCargaService.CalcularCostoRetail(100m,dentro,true,Hoy,2).Costo);
        var sinRango=new CompraCargaService.DatosArticuloCosto{Dto4=10};
        Assert.Equal(90m,CompraCargaService.CalcularCostoRetail(100m,sinRango,true,Hoy,2).Costo);
    }

    [Fact]
    public void ListaConIvaMantieneElMargenSobreElCostoNuevo()
    {
        var l=new CompraCargaService.ListaVentaCosto{ConIva=true,Precio=121m};
        var r=CompraCargaService.PrecioConMargen(l,costoAnterior:50m,costoNuevo:60m,tasaIva:21m,exento:false,ivaGeneral:21m,decimales:2);
        Assert.NotNull(r);
        Assert.Equal(100m,r!.Value.Margen);       // 121 / 1,21 = 100 sobre costo 50
        Assert.Equal(145.2m,r.Value.Precio);      // 60 × 2 × 1,21
    }

    [Fact]
    public void ListaConIvaSinPrecioUsaLaUtilidadDeLaLista()
    {
        var l=new CompraCargaService.ListaVentaCosto{ConIva=true,Precio=0,Utilidad=30};
        Assert.Equal(157.3m,CompraCargaService.PrecioConMargen(l,0m,100m,0m,false,21m,2)!.Value.Precio);
    }

    [Fact]
    public void ListaSinIvaMantieneElMargenYSinCostoAnteriorNoCambia()
    {
        var l=new CompraCargaService.ListaVentaCosto{ConIva=false,Precio=150m};
        Assert.Equal(180m,CompraCargaService.PrecioConMargen(l,100m,120m,21m,false,21m,2)!.Value.Precio);
        Assert.Null(CompraCargaService.PrecioConMargen(l,0m,120m,21m,false,21m,2));
    }

    [Fact]
    public void RangoDeOfertaInvertidoNoVale()
        =>Assert.False(CompraCargaService.EnRangoOferta(new(2026,12,31),new(2026,11,1),Hoy));
}
