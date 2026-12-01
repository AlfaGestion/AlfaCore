using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Configuración por proveedor portada de FrmPersonalizarCompra: asociados, interdepósito y redondeo de altas.</summary>
public sealed class CompraProveedorConfiguracionTests
{
    [Theory]
    [InlineData("",new string[0])]
    [InlineData("211010014",new[]{"211010014"})]
    [InlineData(" 211010014 , 211010020;211010014 ",new[]{"211010014","211010020"})]
    [InlineData("a1 b2",new[]{"A1","B2"})]
    public void LeeLosProveedoresAsociadosComoElLegacy(string csv,string[] esperado)
        =>Assert.Equal(esperado,CompraCargaService.ProveedoresAsociados(csv));

    [Fact]
    public void LaClaveDeAsociadosEsPorProveedorEnMayusculas()
        =>Assert.Equal("PROVEEDORESASOCIADOS_AB12",CompraCargaService.ClaveAsociados(" ab12 "));

    [Fact]
    public void ConProveedorNormalElCodigoSeBuscaEnElCodigoDelProveedorYBarras()
    {
        var (sql,_)=CompraCargaService.ConsultaCandidatos("ABC-123",[],"",["211010014"],0,false);
        Assert.Contains("A.CODIGOARTPROVEEDOR",sql);
        Assert.Contains("CODIGOBARRA1",sql);
    }

    [Fact]
    public void ElInterdepositoBuscaPorNuestroCodigoSinBarrasNiFiltroDeProveedor()
    {
        var (sql,_)=CompraCargaService.ConsultaCandidatos("12345",[],"",["211010099"],0,false,codigoPropio:true);
        Assert.Contains("ISNULL(A.IDARTICULO,'')",sql);
        Assert.DoesNotContain("A.CODIGOARTPROVEEDOR",sql);
        Assert.DoesNotContain("CODIGOBARRA1",sql);
        // El código propio no se limita al proveedor del artículo (que es el proveedor real, no el interdepósito).
        Assert.Contains("AND 1=1",sql);
    }

    [Theory]
    [InlineData(1234.00,10,1240.00)]
    [InlineData(10.30,0.5,10.50)]
    [InlineData(10.51,1,11.00)]
    [InlineData(1240.00,10,1240.00)]
    [InlineData(99.99,0,99.99)]
    public void RedondeaElPrecioDeVentaAlProximoMultiplo(double valor,double limite,double esperado)
        =>Assert.Equal((decimal)esperado,CompraCargaService.AjustarRedondeoPrecio((decimal)valor,(decimal)limite));
}
