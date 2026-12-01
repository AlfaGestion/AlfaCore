using System.Globalization;
using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

// Actualización de costos al registrar la compra: port de ActualizarCostoPorOC (V_mv_Cpra.frm del legacy).
// Mismas condiciones y claves que el legacy, así los dos sistemas se comportan igual:
//   - proveedor con VT_PROVEEDORES.OcCambiaCosto; FCC solo si CambiaCostoFCC=SI y OC solo si CambiaCostoOC=SI; nunca la sucursal modelo 9990;
//   - NoCambiaCostoPorMenorValor=SI: no baja costos;
//   - RETAIL=SI: reconstruye el precio de lista del proveedor (clase ClasePrecioListaProv) con los descuentos/recargos del artículo
//     (CompraImporteListaBruto indica si lo cargado es lista o neto; descuentos 4-6 solo en el rango de oferta), seguro en PRECIO3 según
//     PorcSeguro y COSTO = neto + flete (PRECIO2) + seguro + impuestos internos;
//   - RespetarMKUP=SI: cada lista de venta conserva su margen actual sobre el costo nuevo (clase ClasePrecioVenta);
//   - no retail: COSTO = costo cargado y el maestro recalcula sus precios (DesdeTrigger=0), como el legacy;
//   - UsaListasDePreciosProveedores=SI y el proveedor con lista: se actualiza también su lista de compra (TIPOLISTA='C');
//   - PreciosArticulosPorBorrador=SI: el costo se graba pero los precios de venta nuevos van al borrador (rutina común de Artículos);
//   - después, la cascada de fórmulas (productos que usan estos artículos como insumo).
// Diferencias a propósito: renglones con cantidad negativa (devoluciones, descuentos) no definen costo; si el artículo se repite vale el
// último renglón; el descuento general de AlfaCore (importe) se traslada al costo en proporción, como el % general del legacy.
public sealed partial class CompraCargaService
{
    private const string SucursalModelo="9990";

    /// <summary>Lo que hará el registro con los costos, para mostrarlo antes de confirmar.</summary>
    public Task<CompraCostosPlan> PrevisualizarCostosAsync(CompraCargaBorrador d,int? baseEsperada=null,CancellationToken ct=default)
        =>Ejecutar(baseEsperada,"PrevisualizarCostos",(c,t)=>PlanificarCostosAsync(c,d,null,t),ct,registrarErrores:false);

    internal sealed class DatosArticuloCosto
    {
        public string Id{get;set;}="";public string Codigo{get;set;}="";public string Descripcion{get;set;}="";public string Unidad{get;set;}="";
        public decimal Costo{get;set;}public decimal Impuestos{get;set;}public decimal PorcSeguro{get;set;}
        public decimal Precio1{get;set;}public decimal Precio2{get;set;}public decimal Precio3{get;set;}public decimal Precio4{get;set;}
        public decimal Precio5{get;set;}public decimal Precio6{get;set;}public decimal Precio7{get;set;}public decimal Precio8{get;set;}
        public decimal Dto1{get;set;}public decimal Dto2{get;set;}public decimal Dto3{get;set;}public decimal Dto4{get;set;}public decimal Dto5{get;set;}
        public decimal Dto6{get;set;}public decimal Dto7{get;set;}public decimal Dto8{get;set;}public decimal Dto9{get;set;}
        public decimal Rec1{get;set;}public decimal Rec2{get;set;}public decimal Rec3{get;set;}
        public DateTime? DtoDesde{get;set;}public DateTime? DtoHasta{get;set;}
        public decimal TasaIva{get;set;}public bool Exento{get;set;}
        public decimal[] Dtos=>[Dto1,Dto2,Dto3,Dto4,Dto5,Dto6,Dto7,Dto8,Dto9];
        public decimal[] Recs=>[Rec1,Rec2,Rec3];
        public decimal Precio(int clase)=>clase switch{1=>Precio1,2=>Precio2,3=>Precio3,4=>Precio4,5=>Precio5,6=>Precio6,7=>Precio7,8=>Precio8,_=>0};
    }
    internal sealed class ListaVentaCosto{public string IdLista{get;set;}="";public string Nombre{get;set;}="";public bool ConIva{get;set;}public decimal Utilidad{get;set;}public decimal Precio{get;set;}}
    private sealed class ConfigCostos{public bool Proveedor{get;set;}public string Lista{get;set;}="";}

    /// <summary>Descuentos 4 a 6 (de oferta) valen si hoy está dentro del rango del artículo, o si el artículo no tiene rango.</summary>
    internal static bool EnRangoOferta(DateTime? desde,DateTime? hasta,DateTime hoy)
        =>desde is null&&hasta is null||desde is {} d&&hasta is {} h&&d.Date<=h.Date&&d.Date<=hoy.Date&&h.Date>=hoy.Date;

    /// <summary>
    /// ProcesoCalculo del legacy (retail). <paramref name="precioCargado"/> es el costo de la factura por unidad del artículo.
    /// Devuelve el precio de lista del proveedor, el seguro (PRECIO3) y el costo final.
    /// </summary>
    internal static (decimal PrecioProveedor,decimal Seguro,decimal Costo) CalcularCostoRetail(decimal precioCargado,DatosArticuloCosto a,bool importeBruto,DateTime hoy,int decimales)
    {
        var lp=Math.Round(precioCargado,decimales,MidpointRounding.AwayFromZero);
        var oferta=EnRangoOferta(a.DtoDesde,a.DtoHasta,hoy);
        var dto=a.Dtos;var rec=a.Recs;
        bool Vale(int i)=>i is < 3 or > 5||oferta; // índices 3..5 = descuentos 4..6
        decimal proveedor,neto;
        if(!importeBruto)
        {
            // Lo cargado ya es neto: se reconstruye la lista quitando recargos y descuentos en el orden inverso del legacy.
            var np=lp;
            for(var i=2;i>=0;i--)if(rec[i]>0)np/=1+rec[i]/100m;
            foreach(var i in new[]{8,7,6,5,4,3,2,1,0})if(Vale(i)&&dto[i]>0&&dto[i]<100)np=np*100m/(100m-dto[i]);
            proveedor=Math.Round(np,decimales,MidpointRounding.AwayFromZero);neto=lp;
        }
        else
        {
            // Lo cargado es la lista: el neto resta descuentos y suma recargos.
            var np=lp;
            for(var i=0;i<9;i++)if(Vale(i)&&dto[i]>0)np-=np*dto[i]/100m;
            for(var i=0;i<3;i++)if(rec[i]>0)np+=np*rec[i]/100m;
            proveedor=lp;neto=np;
        }
        var seguro=a.PorcSeguro>0?Math.Round(proveedor*a.PorcSeguro/100m,3,MidpointRounding.AwayFromZero):0m;
        return (proveedor,seguro,Math.Round(neto+a.Precio2+seguro+a.Impuestos,decimales,MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// RespetarMKUP: el precio de venta de la lista mantiene el margen actual sobre el costo anterior; sin precio o sin costo anterior usa la
    /// utilidad de la lista (solo listas con IVA, como el legacy). Null = la lista no cambia.
    /// </summary>
    internal static (decimal Precio,decimal Margen)? PrecioConMargen(ListaVentaCosto l,decimal costoAnterior,decimal costoNuevo,decimal tasaIva,bool exento,decimal ivaGeneral,int decimales)
    {
        decimal R(decimal v)=>Math.Round(v,decimales,MidpointRounding.AwayFromZero);
        if(l.ConIva&&!exento)
        {
            var iva=tasaIva>0?tasaIva:ivaGeneral;
            var margen=l.Precio>0&&costoAnterior>0?(R(l.Precio/(1+iva/100m))/costoAnterior-1)*100m:l.Utilidad;
            return (Math.Round(costoNuevo*(1+margen/100m)*(1+iva/100m),2,MidpointRounding.AwayFromZero),margen);
        }
        if(l.Precio<=0||costoAnterior<=0)return null;
        var m=(R(l.Precio)/costoAnterior-1)*100m;
        return (Math.Round(costoNuevo*(1+m/100m),2,MidpointRounding.AwayFromZero),m);
    }

    /// <summary>Calcula qué artículos cambian de costo y cómo, sin escribir nada.</summary>
    internal async Task<CompraCostosPlan> PlanificarCostosAsync(SqlConnection c,CompraCargaBorrador d,SqlTransaction? tx,CancellationToken t)
    {
        var plan=new CompraCostosPlan();
        var lineas=d.Lineas.Where(l=>l.Articulo.Trim().Length>0&&l.Cantidad>0).ToList();
        if(lineas.Count==0){plan.Motivo="La compra no tiene artículos.";return plan;}
        var tipo=d.Tipo.Trim().ToUpperInvariant();
        if(tipo is not ("FCC" or "LIQC" or "LIQV" or "FPC" or "OC")){plan.Motivo="Este tipo de comprobante no actualiza costos.";return plan;}
        if(tipo=="FPC"&&d.CompraOrigenTipo=="OC"){plan.Motivo="La factura proforma de una orden de compra no actualiza costos.";return plan;}
        if(d.Sucursal.Trim().TrimStart('0')==SucursalModelo){plan.Motivo="Comprobante modelo (sucursal 9990): no actualiza costos.";return plan;}
        var cfg=await ConfiguracionSql.LeerAsync(c,tx,["CambiaCostoFCC","CambiaCostoOC","NoCambiaCostoPorMenorValor","RETAIL","RespetarMKUP","CompraImporteListaBruto",
            "ClasePrecioListaProv","ClasePrecioVenta","CantidadDecimalesArticulos","PIVA","PreciosArticulosPorBorrador","UsaListasDePreciosProveedores"],t);
        if(tipo=="FCC"&&!ConfiguracionSql.EsSi(cfg,"CambiaCostoFCC")){plan.Motivo="Las facturas no actualizan costos (CambiaCostoFCC).";return plan;}
        if(tipo=="OC"&&!ConfiguracionSql.EsSi(cfg,"CambiaCostoOC")){plan.Motivo="Las órdenes de compra no actualizan costos (CambiaCostoOC).";return plan;}
        var columnasProveedor=await ColumnasAsync(c,"VT_PROVEEDORES",tx,t);
        if(!columnasProveedor.Contains("OCCAMBIACOSTO")){plan.Motivo="La base no tiene la opción del proveedor «modifica costo».";return plan;}
        var prov=await c.QuerySingleOrDefaultAsync<ConfigCostos>(Cmd($"""
            SELECT CONVERT(bit,CASE WHEN LTRIM(RTRIM(CONVERT(varchar(10),ISNULL(OcCambiaCosto,0)))) IN ('1','-1','SI','S','True') THEN 1 ELSE 0 END) Proveedor,
              {(columnasProveedor.Contains("IDLISTA")?"LTRIM(RTRIM(ISNULL(IdLista,'')))":"''")} Lista
            FROM dbo.VT_PROVEEDORES WHERE LTRIM(RTRIM(CODIGO))=@cuenta;
            """,new{cuenta=d.Proveedor.Trim()},t,tx));
        if(prov is not {Proveedor:true}){plan.Motivo="El proveedor no tiene marcado que modifica costos.";return plan;}

        plan.Aplica=true;
        plan.Retail=ConfiguracionSql.EsSi(cfg,"RETAIL");
        plan.RespetaMargen=plan.Retail&&ConfiguracionSql.EsSi(cfg,"RespetarMKUP");
        plan.AlBorrador=ConfiguracionSql.EsSi(cfg,"PreciosArticulosPorBorrador");
        var bruto=ConfiguracionSql.EsSi(cfg,"CompraImporteListaBruto");
        var decimales=int.TryParse(ConfiguracionSql.Valor(cfg,"CantidadDecimalesArticulos"),out var dec)&&dec is >0 and <=6?dec:2;
        var ivaGeneral=NumeroConfig(ConfiguracionSql.Valor(cfg,"PIVA"));
        plan.ClaseProveedor=int.TryParse(ConfiguracionSql.Valor(cfg,"ClasePrecioListaProv"),out var cp)&&cp is >=1 and <=8?cp:1;
        plan.ClaseVenta=int.TryParse(ConfiguracionSql.Valor(cfg,"ClasePrecioVenta"),out var cv)&&cv is >=1 and <=8?cv:4;
        plan.UsaListaProveedor=ConfiguracionSql.EsSi(cfg,"UsaListasDePreciosProveedores")&&prov.Lista.Length>0;
        plan.ListaProveedor=prov.Lista;

        // Descuento general (importe neto) trasladado al costo en proporción, como el % de descuento general del legacy.
        var netoPositivo=d.Lineas.Where(l=>l.Neto>0).Sum(l=>l.Neto);
        var factor=d.Descuento>0&&netoPositivo>0?1-d.Descuento/netoPositivo:1m;
        // Un artículo repetido: vale el último renglón (el legacy recorre la grilla y el último pisa a los anteriores).
        var porArticulo=new Dictionary<string,decimal>(StringComparer.OrdinalIgnoreCase);
        foreach(var l in lineas)
        {
            var unitario=l.CostoUnitario is >0?l.CostoUnitario.Value:l.Neto/l.Cantidad;
            porArticulo[l.Articulo.Trim()]=Math.Round(unitario*factor,4,MidpointRounding.AwayFromZero);
        }
        var articulos=await LeerDatosCostoAsync(c,porArticulo.Keys.ToList(),tx,t);
        var hoy=DateTime.Today;var noBajar=ConfiguracionSql.EsSi(cfg,"NoCambiaCostoPorMenorValor");
        foreach(var (codigo,cargado) in porArticulo)
        {
            if(!articulos.TryGetValue(codigo,out var a))continue;
            var cambio=new CompraCostoCambio{Articulo=codigo,Descripcion=a.Descripcion,Unidad=a.Unidad,CostoAnterior=a.Costo,CostoFactura=cargado};
            plan.Cambios.Add(cambio);
            if(cargado<=0){cambio.Motivo="Costo cero: no se actualiza.";continue;}
            if(plan.Retail)
            {
                var (proveedor,seguro,costo)=CalcularCostoRetail(cargado,a,bruto,hoy,decimales);
                cambio.PrecioProveedor=proveedor;cambio.Seguro=seguro;cambio.CostoNuevo=costo;
            }
            else cambio.CostoNuevo=Math.Round(cargado,decimales,MidpointRounding.AwayFromZero);
            if(Math.Round(cambio.CostoNuevo,decimales)==Math.Round(a.Costo,decimales)){cambio.Motivo="Sin cambios.";continue;}
            if(noBajar&&cambio.CostoNuevo<a.Costo){cambio.Motivo="Menor que el costo actual: no se baja (NoCambiaCostoPorMenorValor).";continue;}
            cambio.Actualiza=true;
            if(plan.RespetaMargen)
                foreach(var l in await ListasVentaAsync(c,a.Id,plan.ClaseVenta,tx,t))
                    if(PrecioConMargen(l,a.Costo,cambio.CostoNuevo,a.TasaIva,a.Exento,ivaGeneral,decimales) is {} nuevo&&nuevo.Precio!=l.Precio)
                        cambio.Listas.Add(new(l.IdLista,l.Nombre,l.Precio,nuevo.Precio,Math.Round(nuevo.Margen,2)));
        }
        return plan;
    }

    /// <summary>
    /// Aplica el plan dentro de la transacción del registro. Con borrador de precios activo, la rutina común de Artículos graba el costo
    /// y manda los precios de venta nuevos a V_MA_PRECIOS_BORRADOR. Después corre la cascada de fórmulas.
    /// </summary>
    internal async Task<ArticuloCascadaResultado?> AplicarCostosAsync(SqlConnection c,SqlTransaction tx,CompraCargaBorrador d,string comprobante,CancellationToken t)
    {
        var plan=await PlanificarCostosAsync(c,d,tx,t);
        if(!plan.Aplica)return null;
        var usuario=usuarios.GetCurrentUserName();var observacion=$"{d.Tipo.Trim()} {comprobante}";
        if(observacion.Length>50)observacion=observacion[..50];
        var columnas=await ColumnasAsync(c,"V_MA_ARTICULOS",tx,t);
        var actualizados=plan.Actualizados.ToList();
        var ids=(await LeerDatosCostoAsync(c,actualizados.Select(x=>x.Articulo).ToList(),tx,t)).ToDictionary(x=>x.Key,x=>x.Value.Id,StringComparer.OrdinalIgnoreCase);
        if(actualizados.Count>0)
            await ArticulosService.RetenerPreciosArticulosAsync(c,tx,actualizados.Select(x=>x.Articulo).ToList(),usuario,async()=>
            {
                foreach(var x in actualizados)
                {
                    var id=ids[x.Articulo];
                    if(plan.Retail)
                    {
                        // Retail: el sistema calcula costo, lista del proveedor y seguro; DesdeTrigger=1 para que el trigger no repita el cálculo.
                        await c.ExecuteAsync(Cmd($"""
                            UPDATE dbo.V_MA_ARTICULOS SET COSTO=@costo,PRECIO{plan.ClaseProveedor}=@proveedor,PRECIO3=@seguro,Usuario=@usuario,DesdeTrigger=1
                            WHERE IDARTICULO=@id;
                            """,new{costo=x.CostoNuevo,proveedor=x.PrecioProveedor,seguro=x.Seguro,usuario,id},t,tx));
                        foreach(var l in x.Listas)
                        {
                            await c.ExecuteAsync(Cmd($"""
                                UPDATE dbo.V_MA_PRECIOS SET PRECIO{plan.ClaseVenta}=@precio,COSTO=@costo,Usuario=@usuario,DesdeTrigger=1
                                WHERE IDARTICULO=@id AND LTRIM(RTRIM(IDLISTA))=@lista AND TIPOLISTA='V';
                                INSERT dbo.V_MV_PRECIOSHIS(FECHAHORA,IDARTICULO,IDUNIDAD,PRECIO{plan.ClaseVenta},USUARIO,OBSERVACIONES,IDLISTA,COSTO,PRECIO3,PRECIO1)
                                VALUES(GETDATE(),@id,@unidad,@precio,@usuario,@obs,@listaFmt,@costo,@seguro,@proveedor);
                                """,new{precio=l.PrecioNuevo,costo=x.CostoNuevo,usuario,id,lista=l.Lista.Trim(),listaFmt=CodigoPk.Format(l.Lista.Trim(),4),
                                    unidad=CodigoPk.Format(x.Unidad,4),obs=observacion,seguro=x.Seguro,proveedor=x.PrecioProveedor},t,tx));
                        }
                    }
                    else
                        // No retail: solo el costo; DesdeTrigger=0 deja que el maestro recalcule sus precios como en el legacy.
                        await c.ExecuteAsync(Cmd($"""
                            UPDATE dbo.V_MA_ARTICULOS SET COSTO=@costo,Usuario=@usuario,DesdeTrigger=0
                            WHERE IDARTICULO=@id;
                            """,new{costo=x.CostoNuevo,usuario,id},t,tx));
                }
            },t);
        // Fuera de la retención: con borrador activo todo lo de arriba se deshace salvo el costo, y esto es dato de compra, no precio de venta.
        foreach(var x in actualizados)
        {
            var id=ids[x.Articulo];
            // Lista de compra del proveedor (TIPOLISTA='C'), si la usa.
            if(plan.UsaListaProveedor)
                await c.ExecuteAsync(Cmd(plan.Retail
                    ?$"UPDATE dbo.V_MA_PRECIOS SET COSTO=@costo,PRECIO{plan.ClaseProveedor}=@proveedor,PRECIO3=@seguro WHERE IDARTICULO=@id AND LTRIM(RTRIM(IDLISTA))=@lista AND TIPOLISTA='C';"
                    :"UPDATE dbo.V_MA_PRECIOS SET COSTO=@factura WHERE IDARTICULO=@id AND LTRIM(RTRIM(IDLISTA))=@lista AND TIPOLISTA='C';",
                    new{costo=x.CostoNuevo,proveedor=x.PrecioProveedor,seguro=x.Seguro,factura=x.CostoFactura,id,lista=plan.ListaProveedor},t,tx));
            await c.ExecuteAsync(Cmd("""
                INSERT dbo.V_MV_PRECIOSHIS(FECHAHORA,IDARTICULO,IDUNIDAD,COSTO,USUARIO,OBSERVACIONES) VALUES(GETDATE(),@id,@unidad,@costo,@usuario,@obs);
                """,new{id,unidad=CodigoPk.Format(x.Unidad,4),costo=x.CostoNuevo,usuario,obs=observacion},t,tx));
        }
        // Fecha de último costo de todo lo comprado, haya cambiado o no (DesdeTrigger=1: no recalcula precios).
        if(columnas.Contains("FHULTIMOCOSTO")&&plan.Cambios.Count>0)
            await c.ExecuteAsync(Cmd("UPDATE dbo.V_MA_ARTICULOS SET FhUltimoCosto=CONVERT(date,GETDATE()),DesdeTrigger=1,Usuario=@usuario WHERE LTRIM(RTRIM(IDARTICULO)) IN @codigos;",
                new{usuario,codigos=plan.Cambios.Select(x=>x.Articulo).ToList()},t,tx));
        // Productos que usan estos artículos como insumo (FrmConfirmar del legacy, sin preguntar: se ve en la confirmación).
        return actualizados.Count==0?null:await ArticulosService.PropagarCostosAsync(c,tx,actualizados.Select(x=>x.Articulo).ToList(),usuario,t);
    }

    private static async Task<HashSet<string>> ColumnasAsync(SqlConnection c,string tabla,SqlTransaction? tx,CancellationToken t)
        =>(await c.QueryAsync<string>(Cmd("SELECT UPPER(name) FROM sys.columns WHERE object_id=OBJECT_ID(@tabla);",new{tabla="dbo."+tabla},t,tx))).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Datos del maestro que usa el cálculo; las columnas opcionales que la base no tenga valen 0.</summary>
    private static async Task<Dictionary<string,DatosArticuloCosto>> LeerDatosCostoAsync(SqlConnection c,IReadOnlyList<string> codigos,SqlTransaction? tx,CancellationToken t)
    {
        var r=new Dictionary<string,DatosArticuloCosto>(StringComparer.OrdinalIgnoreCase);
        if(codigos.Count==0)return r;
        var cols=await ColumnasAsync(c,"V_MA_ARTICULOS",tx,t);
        string N(string col,string alias)=>cols.Contains(col)?$"CONVERT(decimal(18,4),ISNULL(a.{col},0)) {alias}":$"CONVERT(decimal(18,4),0) {alias}";
        string F(string col,string alias)=>cols.Contains(col)?$"CASE WHEN ISDATE(CONVERT(varchar(30),a.{col},121))=1 THEN CONVERT(datetime,a.{col}) END {alias}":$"CONVERT(datetime,NULL) {alias}";
        var campos=new List<string>{"a.IDARTICULO Id","LTRIM(RTRIM(a.IDARTICULO)) Codigo","ISNULL(a.DESCRIPCION,'') Descripcion","LTRIM(RTRIM(ISNULL(a.IDUNIDAD,''))) Unidad",
            N("COSTO","Costo"),N("IMPUESTOS","Impuestos"),N("PORCSEGURO","PorcSeguro"),N("TASAIVA","TasaIva"),"CONVERT(bit,ISNULL(a.EXENTO,0)) Exento",
            F("FHDTODESDE","DtoDesde"),F("FHDTOHASTA","DtoHasta")};
        for(var i=1;i<=8;i++)campos.Add(N("PRECIO"+i,"Precio"+i));
        for(var i=1;i<=9;i++)campos.Add(N("DTO"+i,"Dto"+i));
        for(var i=1;i<=3;i++)campos.Add(N("REC"+i,"Rec"+i));
        foreach(var tanda in codigos.Chunk(200))
            foreach(var a in await c.QueryAsync<DatosArticuloCosto>(Cmd($"SELECT {string.Join(",",campos)} FROM dbo.V_MA_ARTICULOS a WITH(UPDLOCK) WHERE LTRIM(RTRIM(a.IDARTICULO)) IN @codigos;",new{codigos=tanda},t,tx)))
                r[a.Codigo]=a;
        return r;
    }

    private static async Task<List<ListaVentaCosto>> ListasVentaAsync(SqlConnection c,string id,int claseVenta,SqlTransaction? tx,CancellationToken t)
        =>(await c.QueryAsync<ListaVentaCosto>(Cmd($"""
            SELECT LTRIM(RTRIM(p.IDLISTA)) IdLista,LTRIM(RTRIM(ISNULL(MAX(k.NOMBRE),ISNULL(p.NOMBRE,'')))) Nombre,CONVERT(bit,ISNULL(p.CONIVA,0)) ConIva,
              CONVERT(decimal(18,4),ISNULL(p.UTILIDAD,0)) Utilidad,CONVERT(decimal(18,4),ISNULL(p.PRECIO{claseVenta},0)) Precio
            FROM dbo.V_MA_PRECIOS p LEFT JOIN dbo.V_MA_PRECIOSCAB k ON k.IDLISTA=p.IDLISTA AND k.TIPOLISTA='V'
            WHERE p.IDARTICULO=@id AND p.TIPOLISTA='V'
            GROUP BY p.IDLISTA,p.NOMBRE,p.CONIVA,p.UTILIDAD,p.PRECIO{claseVenta};
            """,new{id},t,tx))).AsList();
}
