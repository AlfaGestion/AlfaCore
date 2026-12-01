using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

// Cantidades negativas en artículos (devolución o descuento dentro de la factura) y descuento general sobre el neto.
public sealed class CompraCargaNegativosDescuentoTests
{
    private static (CompraCargaBorrador D,CompraCargaProveedor P,CompraCargaContexto C) Datos(string tipo="FCC")
    {
        var d=new CompraCargaBorrador{Tipo=tipo,Proveedor="21101",Unidad="1",Motivo="99",Sucursal="1",Numero="2",Fecha=new(2026,8,25),FechaContable=new(2026,8,25),Vencimiento=new(2026,8,25),TotalDocumento=121,
            Lineas=[new(){Descripcion="Servicio",Neto=100,Tasa=21}]};
        var p=new CompraCargaProveedor{Codigo="21101",Nombre="Proveedor",SinOc=true,CondicionIva="1"};
        var c=new CompraCargaContexto([new(){Codigo="1"}],[new(){Codigo="99"}],[new(){Codigo="G"},new(){Codigo="I"},new(){Codigo="D"}],[21,10.5m],
            [new(){Motivo="99",CondicionIva="1",Compra="G",Iva="I"}],"1","99",null,null,null)
            {Tipos=[new(){Codigo=tipo,Unidad="1",Letras="AC",Externo=true,DebeHaber=tipo=="NCC"?"D":"H",Stock=tipo=="NCC"?"S":"E"}],TasasFiscales=[21,10.5m,0,0]};
        return(d,p,c);
    }
    private static CompraCargaLinea Articulo(string codigo,decimal cantidad,decimal costo)
        =>new(){Articulo=codigo,ArticuloHuella=new string('A',64),UnidadArticulo="UN",Descripcion="Art "+codigo,Cantidad=cantidad,CostoUnitario=costo,
            Neto=CompraCargaPlanificador.Moneda(cantidad*costo),Tasa=21,Tratamiento="Gravado",Cuenta="G"};

    [Theory]
    [InlineData("FCC")]
    [InlineData("NCC")]
    public void UnArticuloConCantidadNegativaRestaNetoEIvaYQuedaAlHaber(string tipo)
    {
        var(d,p,c)=Datos(tipo);d.Lineas=[Articulo("1",10,100),Articulo("0",-1,200)];d.TotalDocumento=968;
        var v=CompraCargaPlanificador.Preparar(d,p,c);
        Assert.Empty(v.Errores);Assert.Equal(800,v.Neto);Assert.Equal(168,v.Iva);Assert.Equal(968,v.Total);Assert.Equal(0,v.DiferenciaAsiento);
        Assert.All(v.Asiento,a=>Assert.True(a.Debe>=0&&a.Haber>=0));
        // Asiento consolidado: la cuenta de mercadería aparece una sola vez con el neto (1000 − 200).
        var mercaderia=v.Asiento.Single(a=>a.Cuenta=="G");Assert.Equal(800,tipo=="FCC"?mercaderia.Debe:mercaderia.Haber);Assert.Equal(3,v.Asiento.Count);
        Assert.Contains(v.Avisos,a=>a.Contains("cantidad negativa"));
    }
    [Fact]
    public void LosConceptosSiguenSinAdmitirNetoNegativoYElIvaDebeTenerElSignoDelNeto()
    {
        var(d,p,c)=Datos();d.Lineas[0].Neto=-100;Assert.NotEmpty(CompraCargaPlanificador.Preparar(d,p,c).Errores);
        (d,p,c)=Datos();d.Lineas=[Articulo("1",10,100),Articulo("0",-1,200)];d.Lineas[1].IvaInformado=42;d.TotalDocumento=1252;
        Assert.Contains(CompraCargaPlanificador.Preparar(d,p,c).Errores,e=>e.Contains("concepto 2"));
    }
    [Fact]
    public void ElTotalDebeSeguirSiendoPositivo()
    {
        var(d,p,c)=Datos();d.Lineas=[Articulo("1",1,100),Articulo("0",-2,100)];d.TotalDocumento=-121;
        Assert.Contains(CompraCargaPlanificador.Preparar(d,p,c).Errores,e=>e.Contains("mayor a cero"));
    }
    [Fact]
    public void ElDescuentoGeneralReduceNetoEIvaYSeAcreditaALaCuentaDeCompra()
    {
        var(d,p,c)=Datos();d.Descuento=10;d.TotalDocumento=108.9m;
        var v=CompraCargaPlanificador.Preparar(d,p,c);
        Assert.Empty(v.Errores);Assert.Equal(90,v.Neto);Assert.Equal(18.9m,v.Iva);Assert.Equal(108.9m,v.Total);Assert.Equal(0,v.DiferenciaAsiento);
        Assert.Equal(90,v.Asiento.Single(a=>a.Cuenta=="G").Debe);
        // La base del renglón conserva su índice: el descuento se agrega al final.
        Assert.Equal(100,v.Bases[0].Neto);Assert.Equal(-10,v.Bases[^1].Neto);
        var conCuenta=CompraCargaPlanificador.Preparar(d,p,c with{CuentaDescuento="D"});
        Assert.Empty(conCuenta.Errores);Assert.Equal(10,conCuenta.Asiento.Single(a=>a.Cuenta=="D").Haber);Assert.Equal(100,conCuenta.Asiento.Single(a=>a.Cuenta=="G").Debe);
        Assert.Contains(CompraCargaPlanificador.Preparar(d,p,c with{CuentaDescuento="NO"}).Errores,e=>e.Contains("Descuento"));
    }
    [Fact]
    public void ElDescuentoNoPuedeIgualarNiSuperarElNeto()
    {
        var(d,p,c)=Datos();d.Descuento=100;d.TotalDocumento=0;Assert.Contains(CompraCargaPlanificador.Preparar(d,p,c).Errores,e=>e.Contains("descuento"));
        d.Descuento=-5;Assert.Contains(CompraCargaPlanificador.Preparar(d,p,c).Errores,e=>e.Contains("descuento"));
    }
    [Fact]
    public void ElDescuentoSeProrrateaPorAlicuotaYElUltimoGrupoAbsorbeElRedondeo()
    {
        var bases=new[]{new CompraCargaBaseIva("Gravado",21,300,63),new CompraCargaBaseIva("Gravado",10.5m,100,10.5m),new CompraCargaBaseIva("Gravado",21,-50,-10.5m)};
        var r=CompraCargaPlanificador.ProrratearDescuento(bases,35,true);
        Assert.Equal(2,r.Count);Assert.Equal(-35,r.Sum(b=>b.Neto));
        Assert.Equal(-25,r[0].Neto);Assert.Equal(-5.25m,r[0].Iva);Assert.Equal(-10,r[1].Neto);Assert.Equal(-1.05m,r[1].Iva);
        Assert.All(CompraCargaPlanificador.ProrratearDescuento(bases,35,false),b=>Assert.Equal(0,b.Iva));
        var tercios=CompraCargaPlanificador.ProrratearDescuento([new("Gravado",21,100,21),new("Exento",0,100,0),new("NoGravado",0,100,0)],10,true);
        Assert.Equal(-10,tercios.Sum(b=>b.Neto));
    }
    [Fact]
    public void VeinteArticulosDeLaMismaCuentaGeneranUnaSolaLineaDeAsiento()
    {
        var(d,p,c)=Datos();d.Lineas=Enumerable.Range(1,20).Select(i=>Articulo(i.ToString(),1,100)).ToList();d.TotalDocumento=2420;
        var v=CompraCargaPlanificador.Preparar(d,p,c);
        Assert.Empty(v.Errores);Assert.Equal(["21101","G","I"],v.Asiento.Select(a=>a.Cuenta));Assert.Equal(2000,v.Asiento[1].Debe);Assert.Equal(0,v.DiferenciaAsiento);
        Assert.Equal(20,v.Bases.Count);
    }
}
