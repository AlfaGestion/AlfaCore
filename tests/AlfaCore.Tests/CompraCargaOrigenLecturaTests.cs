using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Reconocimiento del tipo de comprobante cuando la IA no lo informa limpio.</summary>
public sealed class CompraCargaOrigenLecturaTests
{
    [Theory]
    [InlineData("FACT_A_0108-00163374_FERNANDEZ FERNANDO Y LORENA SH.PDF","FCC")]
    [InlineData("Factura A003200001438.pdf","FCC")]
    [InlineData("NC_B_0003-00001234.pdf","NCC")]
    [InlineData("Nota de credito 12.pdf","NCC")]
    [InlineData("ND_A_0001-00000010.pdf","NDC")]
    [InlineData("scan_0012.jpg",null)]
    [InlineData("",null)]
    public void ReconoceElTipoPorElNombreDelArchivo(string archivo,string? esperado)
        =>Assert.Equal(esperado,CompraCargaOrigenLectura.TipoPorArchivo(archivo));

    [Fact]
    public void ConEncabezadoEnElTipoUsaElNombreDelArchivo()
    {
        var ia=new InterfacesCompraIaResultadoDto{Estado="LEIDO",JsonResultado="{}",
            TipoComprobante="LESEDIFE S.A. Florida 234 Piso 3 (1005) CABA Tel:",Letra="A",PuntoVenta="0108",Numero="00163374",
            ArchivoNombreOriginal="FACT_A_0108-00163374_FERNANDEZ FERNANDO Y LORENA SH.PDF"};
        var avisos=new List<string>();
        Assert.Equal("FCC",CompraCargaOrigenLectura.Convertir(ia,1,avisos).Tipo);
    }

    [Fact]
    public void SinPistasDevuelveElTipoVacioParaQueElOperadorLoElija()
    {
        var ia=new InterfacesCompraIaResultadoDto{Estado="LEIDO",JsonResultado="{}",TipoComprobante="LESEDIFE S.A.",
            Letra="A",PuntoVenta="0108",Numero="00163374",Cae="76123456789012",ArchivoNombreOriginal="scan.pdf"};
        var avisos=new List<string>();
        Assert.Equal("",CompraCargaOrigenLectura.Convertir(ia,1,avisos).Tipo);
        Assert.Contains(avisos,a=>a.Contains("Elegilo"));
    }

    [Fact]
    public void ElTipoElegidoPorElOperadorTienePrioridad()
    {
        var ia=new InterfacesCompraIaResultadoDto{Estado="LEIDO",JsonResultado="{}",TipoComprobante="Factura A",ArchivoNombreOriginal="FACT_A.pdf"};
        Assert.Equal("FPC",CompraCargaOrigenLectura.Convertir(ia,1,[]," fpc ").Tipo);
    }

    [Theory]
    [InlineData("FC'; --")]
    [InlineData("DEMASIADOLARGO")]
    public void RechazaUnTipoElegidoInvalido(string tipo)
        =>Assert.Throws<InvalidOperationException>(()=>CompraCargaOrigenLectura.NormalizarTipoElegido(tipo));
}
