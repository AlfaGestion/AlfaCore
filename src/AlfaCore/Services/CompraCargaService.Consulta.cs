using System.Text.Json;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public sealed partial class CompraCargaService
{
    /// <param name="maximo">Tope de filas: la pantalla pide 501 para avisar que hay más; la exportación pide más.</param>
    public Task<IReadOnlyList<CompraConsultaFila>> ConsultarComprasAsync(CompraConsultaFiltro f,int maximo=501,int? baseEsperada=null,CancellationToken ct=default)
        =>Ejecutar<IReadOnlyList<CompraConsultaFila>>(baseEsperada,"ConsultarCompras",async(c,t)=>
        {
            static bool Fuera(DateTime? d)=>d is {} x&&x.Year is <1900 or >9998;
            if(Fuera(f.Desde)||Fuera(f.Hasta)||Fuera(f.CargaDesde)||Fuera(f.CargaHasta)||f.Desde>f.Hasta||f.CargaDesde>f.CargaHasta
                ||f.Texto.Length>100||f.Proveedor.Length>100||f.Usuario.Length>200||f.Tipo.Length>4||f.Estado is not("" or "ACTIVAS" or "ANULADAS"))
                throw new InvalidOperationException("Revisá las fechas y los filtros de compras.");
            var contexto=await Contexto(c,t);
            var unidades=contexto.Unidades.Select(x=>x.Codigo).Where(x=>f.Unidad.Length==0||x==f.Unidad).ToArray();
            static string Patron(string v)=>"%"+v.Trim().Replace("[","[[]").Replace("%","[%]").Replace("_","[_]")+"%";
            // La tabla auxiliar es opcional en instalaciones anteriores; no filtra compras legacy.
            await c.ExecuteAsync(Cmd("""
                CREATE TABLE #ComprasWeb(Id int NOT NULL PRIMARY KEY);
                IF OBJECT_ID(N'dbo.ALFACORE_COMPRA_OPERACION',N'U') IS NOT NULL
                    EXEC(N'INSERT #ComprasWeb SELECT CompraId FROM dbo.ALFACORE_COMPRA_OPERACION');
                """,null,t));
            return (await c.QueryAsync<CompraConsultaFila>(Cmd($"""
                SELECT TOP({maximo}) c.ID Id,LTRIM(RTRIM(c.TC)) Tipo,c.IDCOMPROBANTE Comprobante,LTRIM(RTRIM(c.CUENTA)) Cuenta,
                  c.NOMBRE Nombre,LTRIM(RTRIM(c.UNEGOCIO)) Unidad,c.FECHA Fecha,ISNULL(c.IMPORTE,0) Total,
                  CONVERT(bit,ISNULL(c.ANULADA,0)) Anulada,CONVERT(bit,CASE WHEN w.Id IS NOT NULL THEN 1 ELSE 0 END) Web,
                  LTRIM(RTRIM(ISNULL(c.DOCUMENTONUMERO,''))) Documento,ISNULL(c.NetoGravado,0) NetoGravado,ISNULL(c.ImporteIva,0) Iva,
                  c.VENCIMIENTO Vencimiento,LTRIM(RTRIM(ISNULL(c.IdDeposito,''))) Deposito,LTRIM(RTRIM(ISNULL(c.USUARIO,''))) Usuario,
                  c.FechaHora_Grabacion FechaCarga,ISNULL(c.COMENTARIOS,'') Comentarios
                FROM dbo.C_MV_CPTE c LEFT JOIN #ComprasWeb w ON w.Id=c.ID
                WHERE (@desde IS NULL OR c.FECHA>=@desde) AND (@fin IS NULL OR c.FECHA<@fin)
                  AND (@cargaDesde IS NULL OR c.FechaHora_Grabacion>=@cargaDesde) AND (@cargaFin IS NULL OR c.FechaHora_Grabacion<@cargaFin)
                  AND LTRIM(RTRIM(c.UNEGOCIO)) IN @unidades
                  AND (@tipo='' OR LTRIM(RTRIM(c.TC))=@tipo)
                  AND (@usuario='' OR LTRIM(RTRIM(c.USUARIO))=@usuario)
                  AND (@estado='' OR @estado='ACTIVAS' AND ISNULL(c.ANULADA,0)=0 OR @estado='ANULADAS' AND c.ANULADA=1)
                  AND (@proveedor='' OR c.NOMBRE LIKE @patronProveedor OR c.CUENTA LIKE @patronProveedor OR c.DOCUMENTONUMERO LIKE @patronProveedor)
                  AND (@texto='' OR c.NOMBRE LIKE @patron OR c.CUENTA LIKE @patron OR c.IDCOMPROBANTE LIKE @patron)
                ORDER BY {CompraVisorExportador.OrdenSql(f.Orden,f.Descendente)}
                OPTION (RECOMPILE);
                """,new{desde=f.Desde?.Date,fin=f.Hasta?.Date.AddDays(1),cargaDesde=f.CargaDesde?.Date,cargaFin=f.CargaHasta?.Date.AddDays(1),
                    unidades,tipo=f.Tipo.Trim(),usuario=f.Usuario.Trim(),estado=f.Estado,texto=f.Texto.Trim(),patron=Patron(f.Texto),
                    proveedor=f.Proveedor.Trim(),patronProveedor=Patron(f.Proveedor)},t))).AsList();
        },ct);

    /// <summary>Usuarios que cargaron compras en las unidades autorizadas (para el filtro).</summary>
    public Task<IReadOnlyList<string>> UsuariosComprasAsync(int? baseEsperada=null,CancellationToken ct=default)
        =>Ejecutar<IReadOnlyList<string>>(baseEsperada,"UsuariosCompras",async(c,t)=>
        {
            var contexto=await Contexto(c,t);
            return (await c.QueryAsync<string>(Cmd("""
                SELECT DISTINCT LTRIM(RTRIM(USUARIO)) FROM dbo.C_MV_CPTE
                WHERE ISNULL(USUARIO,'')<>'' AND LTRIM(RTRIM(UNEGOCIO)) IN @unidades ORDER BY 1;
                """,new{unidades=contexto.Unidades.Select(x=>x.Codigo).ToArray()},t))).AsList();
        },ct);

    public Task<CompraCargaBorrador> CopiarCompraAsync(int compra,int? baseEsperada=null,CancellationToken ct=default)
        =>Ejecutar(baseEsperada,"CopiarCompra",async(c,t)=>
        {
            var contexto=await Contexto(c,t);
            var json=await c.QuerySingleOrDefaultAsync<string>(Cmd("""
                SELECT o.SolicitudJson FROM dbo.ALFACORE_COMPRA_OPERACION o JOIN dbo.C_MV_CPTE f ON f.ID=o.CompraId
                WHERE f.ID=@compra AND LTRIM(RTRIM(f.UNEGOCIO)) IN @unidades;
                """,new{compra,unidades=contexto.Unidades.Select(x=>x.Codigo).ToArray()},t))??throw new InvalidOperationException("Solo se puede recuperar la carga de compras web de las unidades autorizadas.");
            var borrador=JsonSerializer.Deserialize<CompraCargaBorrador>(json)??throw new InvalidOperationException("El borrador original no está disponible.");
            if(borrador.CompraOrigenId is not null)throw new InvalidOperationException("Para otra factura de mercadería, prepará una OC o remito pendiente; no se reutiliza un origen ya facturado.");
            borrador.NotaFacturaId=null;borrador.NotaAplicar=0;
            borrador.DocumentoRecibido=null;borrador.LecturaCompraId=null;borrador.LecturaCompraHuella="";borrador.Numero="";
            return borrador;
        },ct);

    internal static async Task<string> HuellaAsientoGuardadoAsync(SqlConnection c,SqlTransaction tx,CompraCargaRegistrada registro,CancellationToken ct)
    {
        var filas=await c.QueryAsync(Cmd("""
            SELECT *
            FROM dbo.MV_ASIENTOS WITH(UPDLOCK,HOLDLOCK) WHERE LTRIM(RTRIM(PERIODO))=@Periodo AND MES_OPERATIVO=@Mes
              AND [NUMERO ASIENTO]=@Asiento AND LTRIM(RTRIM(TIPO_REG))=@TipoRegistro
              AND SUCURSAL+NUMERO+LETRA=@Comprobante ORDER BY SECUENCIA,CUENTA;
            """,registro,ct,tx));
        var centros=await c.QueryAsync(Cmd("""
            SELECT * FROM dbo.MV_ASIENTOSCCOSTO c WITH(UPDLOCK,HOLDLOCK) WHERE LTRIM(RTRIM(PERIODO))=@Periodo AND MES_OPERATIVO=@Mes
              AND [NUMERO ASIENTO]=@Asiento AND LTRIM(RTRIM(Tipo_Reg))=@TipoRegistro
              AND EXISTS(SELECT 1 FROM dbo.MV_ASIENTOS x WHERE LTRIM(RTRIM(x.PERIODO))=@Periodo AND x.MES_OPERATIVO=@Mes AND x.[NUMERO ASIENTO]=@Asiento AND LTRIM(RTRIM(x.TIPO_REG))=@TipoRegistro AND x.CUENTA=c.CUENTA AND x.SECUENCIA=c.SECUENCIA AND x.SUCURSAL+x.NUMERO+x.LETRA=@Comprobante) ORDER BY SECUENCIA,CUENTA,CCOSTO;
            """,registro,ct,tx));
        return HashCompra(JsonSerializer.Serialize(new{Asientos=filas.Select(row=>(IDictionary<string,object>)row),Centros=centros.Select(row=>(IDictionary<string,object>)row)}));
    }
}
