using System.Globalization;
using AlfaCore.Models;
using Dapper;

namespace AlfaCore.Services;

// Configuración de la carga por proveedor: puerto de la solapa "Configuración" de FrmPersonalizarCompra (legacy V_MV_CPRA).
// Usa las mismas claves de TA_CONFIGURACION que el legacy para que los dos sistemas compartan lo configurado:
//   <CUENTA>_SEGURO, <CUENTA>_UTILIDAD, <CUENTA>_REDONDEO, <CUENTA>_TODASLASLISTAS (altas), PROVEEDORESASOCIADOS_<CUENTA> (hasta 3,
//   separados por coma), y las globales PROVEEDORINTER (proveedor interdepósito) y SCOREBUSQUEDAARTICULO (puntaje mínimo).
public sealed partial class CompraCargaService
{
    internal const string ClaveProveedorInter="PROVEEDORINTER",ClaveScoreMinimo="SCOREBUSQUEDAARTICULO";
    internal static string ClaveAsociados(string cuenta)=>"PROVEEDORESASOCIADOS_"+cuenta.Trim().ToUpperInvariant();

    public Task<CompraProveedorConfiguracion> ConfiguracionProveedorAsync(string proveedor,int? baseEsperada=null,CancellationToken ct=default)
        =>Ejecutar(baseEsperada,"ConfiguracionProveedor",async(c,t)=>
        {
            var cuenta=(proveedor??"").Trim().ToUpperInvariant();
            if(cuenta.Length==0)throw new InvalidOperationException("Elegí el proveedor para ver su configuración.");
            var cfg=await ConfiguracionSql.LeerAsync(c,null,[cuenta+"_SEGURO",cuenta+"_UTILIDAD",cuenta+"_REDONDEO",cuenta+"_TODASLASLISTAS",ClaveAsociados(cuenta),ClaveProveedorInter,ClaveScoreMinimo,"RETAIL"],t);
            return new CompraProveedorConfiguracion
            {
                Proveedor=cuenta,
                Seguro=NumeroConfig(ConfiguracionSql.Valor(cfg,cuenta+"_SEGURO")),
                Utilidad=NumeroConfig(ConfiguracionSql.Valor(cfg,cuenta+"_UTILIDAD")),
                Redondeo=NumeroConfig(ConfiguracionSql.Valor(cfg,cuenta+"_REDONDEO")),
                TodasLasListas=ConfiguracionSql.Valor(cfg,cuenta+"_TODASLASLISTAS") is var tl&&(tl.Equals("SI",StringComparison.OrdinalIgnoreCase)||tl is "1" or "S"),
                Asociados=ProveedoresAsociados(ConfiguracionSql.Valor(cfg,ClaveAsociados(cuenta))),
                ProveedorInterdeposito=ConfiguracionSql.Valor(cfg,ClaveProveedorInter),
                ScoreMinimo=(int)(NumeroConfig(ConfiguracionSql.Valor(cfg,ClaveScoreMinimo)) is >0 and var s?s:ScoreMinimoPorDefecto),
                Retail=ConfiguracionSql.EsSi(cfg,"RETAIL")
            };
        },ct);

    public Task GrabarConfiguracionProveedorAsync(CompraProveedorConfiguracion d,int? baseEsperada=null,CancellationToken ct=default)
        =>Ejecutar(baseEsperada,"GrabarConfiguracionProveedor",async(c,t)=>
        {
            var cuenta=(d.Proveedor??"").Trim().ToUpperInvariant();
            if(cuenta.Length==0)throw new InvalidOperationException("Elegí el proveedor para grabar su configuración.");
            if(d.Seguro is <0 or >1000||d.Utilidad is <0 or >10000||d.Redondeo is <0 or >1000000)throw new InvalidOperationException("Revisá seguro, utilidad y redondeo: tienen que ser números positivos razonables.");
            if(d.ScoreMinimo is <1 or >500)throw new InvalidOperationException("El puntaje mínimo tiene que estar entre 1 y 500.");
            var asociados=d.Asociados.Select(x=>(x??"").Trim().ToUpperInvariant()).Where(x=>x.Length>0&&x!=cuenta).Distinct().ToList();
            if(asociados.Count>3)throw new InvalidOperationException("Podés asociar hasta 3 proveedores que comparten códigos de artículo.");
            var inter=(d.ProveedorInterdeposito??"").Trim().ToUpperInvariant();
            var validar=asociados.Concat(inter.Length>0?[inter]:[]).Distinct().ToList();
            if(validar.Count>0)
            {
                var existentes=(await c.QueryAsync<string>(Cmd("SELECT UPPER(LTRIM(RTRIM(Codigo))) FROM dbo.Vt_Proveedores WHERE UPPER(LTRIM(RTRIM(Codigo))) IN @codigos;",new{codigos=validar},t))).ToHashSet();
                if(validar.FirstOrDefault(x=>!existentes.Contains(x)) is {} falta)throw new InvalidOperationException($"El proveedor {falta} no existe.");
            }
            await using var tx=(Microsoft.Data.SqlClient.SqlTransaction)await c.BeginTransactionAsync(t);
            // GRUPO 'DATOS' como GrabaCfg del legacy (solo para las claves nuevas: las existentes conservan el suyo).
            async Task Grabar(string clave,string valor,string descripcion)=>await ConfiguracionSql.GrabarAsync(c,tx,clave.ToUpperInvariant(),valor,"DATOS",descripcion,t);
            await Grabar(cuenta+"_SEGURO",Texto(d.Seguro),"Compras: % seguro en altas del proveedor");
            await Grabar(cuenta+"_UTILIDAD",Texto(d.Utilidad),"Compras: % utilidad en altas del proveedor");
            await Grabar(cuenta+"_REDONDEO",Texto(d.Redondeo),"Compras: redondeo de precio en altas");
            await Grabar(cuenta+"_TODASLASLISTAS",d.TodasLasListas?"SI":"NO","Compras: altas en todas las listas de venta");
            await Grabar(ClaveAsociados(cuenta),string.Join(",",asociados),"Compras: proveedores que comparten códigos");
            await Grabar(ClaveProveedorInter,inter,"Compras: proveedor interdepósito (códigos propios)");
            await Grabar(ClaveScoreMinimo,d.ScoreMinimo.ToString(CultureInfo.InvariantCulture),"Compras IA: puntaje mínimo de búsqueda");
            await tx.CommitAsync(t);
            return true;
        },ct);

    internal const int ScoreMinimoPorDefecto=60;
    private static decimal NumeroConfig(string? v)=>decimal.TryParse((v??"").Trim().Replace(',','.'),NumberStyles.Number,CultureInfo.InvariantCulture,out var n)?n:0m;
    private static string Texto(decimal v)=>v.ToString("0.####",CultureInfo.InvariantCulture);
    internal static List<string> ProveedoresAsociados(string? csv)=>(csv??"").Split(',',';',' ').Select(x=>x.Trim().ToUpperInvariant()).Where(x=>x.Length>0).Distinct().ToList();
}
