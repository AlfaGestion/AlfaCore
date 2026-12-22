using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

// El máximo de renglones de un comprobante sale de la configuración (COMPRAS-MAX-RENGLONES) y ya no está fijo en 100:
// una factura de 349 artículos no podía registrarse.
public sealed class CompraCargaMaximoRenglonesTests
{
    private static (CompraCargaBorrador D,CompraCargaProveedor P,CompraCargaContexto C) Datos(int renglones,int? maximo)
    {
        var d=new CompraCargaBorrador{Tipo="FCC",Proveedor="21101",Unidad="1",Motivo="99",Sucursal="1",Numero="2",Fecha=new(2026,8,25),FechaContable=new(2026,8,25),Vencimiento=new(2026,8,25),
            Lineas=Enumerable.Range(1,renglones).Select(i=>new CompraCargaLinea{Descripcion="Servicio "+i,Neto=100,Tasa=21}).ToList()};
        var p=new CompraCargaProveedor{Codigo="21101",Nombre="Proveedor",SinOc=true,CondicionIva="1"};
        var c=new CompraCargaContexto([new(){Codigo="1"}],[new(){Codigo="99"}],[new(){Codigo="G"},new(){Codigo="I"}],[21,10.5m],
            [new(){Motivo="99",CondicionIva="1",Compra="G",Iva="I"}],"1","99",null,null,null)
            {Tipos=[new(){Codigo="FCC",Unidad="1",Letras="AC",Externo=true,DebeHaber="H",Stock="E"}],TasasFiscales=[21,10.5m,0,0],MaximoRenglones=maximo??CompraCargaContexto.MaximoRenglonesPorDefecto};
        return(d,p,c);
    }

    [Fact]
    public void UnaFacturaDeMasDeCienRenglonesYaNoSeRechaza()
    {
        var(d,p,c)=Datos(349,null);
        var v=CompraCargaPlanificador.Preparar(d,p,c);
        Assert.DoesNotContain(v.Errores,e=>e.Contains("Ingresá entre"));
    }

    [Fact]
    public void ElMaximoConfiguradoSeRespetaYSeInformaEnElMensaje()
    {
        var(d,p,c)=Datos(11,10);
        var ex=Assert.Throws<InvalidOperationException>(()=>CompraCargaPlanificador.Preparar(d,p,c));
        Assert.Contains("entre 1 y 10",ex.Message);
    }
}
