using AlfaCore.Common;
using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Importes leídos por la IA con formato mixto y su contraste con el costo del maestro (factura Lesedife 0108-00163566).</summary>
public sealed class CompraLecturaImportesTests
{
    [Theory]
    [InlineData("25,490.00",25490.00)]
    [InlineData("25.490,00",25490.00)]
    [InlineData("1.234.567",1234567)]
    [InlineData("1,234,567",1234567)]
    [InlineData("1.234.567,89",1234567.89)]
    [InlineData("12,5",12.5)]
    [InlineData("3.000",3)]
    [InlineData("-187,555.68",-187555.68)]
    [InlineData("$ 4.590,00",4590)]
    [InlineData("(10,00)",-10)]
    public void InterpretaFormatoArgentinoYAnglosajon(string texto,double esperado)=>Assert.Equal((decimal)esperado,NumeroLeido.Parse(texto));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData(null)]
    public void SinNumeroDevuelveNull(string? texto)=>Assert.Null(NumeroLeido.Parse(texto));

    private static CompraRenglonResuelto Renglon(decimal cantidad,decimal costo,decimal? total,decimal costoMaestro)=>new()
    {
        CantidadLeida=cantidad,CostoLeido=costo,Total=total,Articulo=new CompraArticulo{Codigo="647340",Unidad="1",Costo=costoMaestro}
    };

    [Fact]
    public void CorrigeSeparadorDeMilesContraElMaestro()
    {
        var r=Renglon(3,25.49m,76.47m,20675.959m);
        var aviso=CompraCargaService.CorregirMilesContraMaestro(r);
        Assert.Equal(25490m,r.CostoLeido);
        Assert.Equal(76470m,r.Total);
        Assert.Contains("corregido",aviso);
    }

    [Fact]
    public void CorrigeElCostoSinTocarUnTotalYaCorrecto()
    {
        var r=Renglon(3,25.49m,76470m,20675.959m);
        CompraCargaService.CorregirMilesContraMaestro(r);
        Assert.Equal(25490m,r.CostoLeido);
        Assert.Equal(76470m,r.Total);
    }

    [Fact]
    public void NoTocaCostosRazonables()
    {
        var r=Renglon(3,25490m,76470m,20675.959m);
        Assert.Equal("",CompraCargaService.CorregirMilesContraMaestro(r));
        Assert.Equal(25490m,r.CostoLeido);
        // Barato de verdad (por 1000 no se parece al maestro): no se inventa una corrección.
        var barato=Renglon(1,5m,5m,100m);
        Assert.Equal("",CompraCargaService.CorregirMilesContraMaestro(barato));
        Assert.Equal(5m,barato.CostoLeido);
    }

    [Theory]
    [InlineData(25490,20675.959,false)]
    [InlineData(25.49,20675.959,true)]
    [InlineData(100000,20000,true)]
    [InlineData(100,0,false)]
    public void AvisaDesvioContraElMaestro(double costo,double maestro,bool avisa)
        =>Assert.Equal(avisa,CompraCargaService.DesvioContraMaestro((decimal)costo,(decimal)maestro,CompraCargaService.DesvioCostoPorDefecto).Length>0);

    [Fact]
    public void AplicaLaEquivalenciaDelMaestroSiLaFacturaVieneEnBultos()
    {
        // 2 bultos de 10 a 1000 c/u: el maestro tiene la unidad a 100.
        var r=Renglon(2,1000m,2000m,100m);
        CompraCargaService.CalcularBulto(r,new(),10m);
        Assert.Equal(10m,r.UnidadesPorBulto);
        Assert.Equal(20m,r.Cantidad);
        Assert.Equal(100m,r.Costo);
    }

    [Fact]
    public void NoAplicaLaEquivalenciaSiLaFacturaVieneEnUnidades()
    {
        var r=Renglon(20,100m,2000m,100m);
        CompraCargaService.CalcularBulto(r,new(),10m);
        Assert.Equal(1m,r.UnidadesPorBulto);
        Assert.Equal(20m,r.Cantidad);
        Assert.Equal(100m,r.Costo);
    }

    [Fact]
    public void RenglonLesedifeQuedaConCostoYCantidadCorrectos()
    {
        var r=Renglon(3,25.49m,76.47m,20675.959m);
        CompraCargaService.CompletarRenglon(r,new(),1m,CompraCargaService.DesvioCostoPorDefecto);
        Assert.Equal(3m,r.Cantidad);
        Assert.Equal(25490m,r.Costo);
        Assert.DoesNotContain("no cierra",r.Aviso);
        Assert.Contains("corregido",r.Aviso);
    }
}
