using System.Data;
using System.Reflection;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace AlfaCore.Tests;

public sealed class ConciliacionBandejaReglasTests
{
    private static readonly HashSet<string> Propios=["27228073259"];
    private static ConciliacionBandejaReglas.Fila Fila(long id,string cuenta,decimal importe,string texto,string categoria="Gasto",string regla="SIGN_DEBITO")
        =>new(id,cuenta,new DateTime(2026,2,10),importe,texto,categoria,regla);

    [Theory]
    [InlineData("Transf online banking propia",true)]
    [InlineData("TRANSF DE SAEZ/MARTA ESTER (27228073259) VAR",true)]
    [InlineData("CR.DEBIN 26/10-S.804429 C:27228073259",true)]
    public void ExcluyeSoloConEvidencia(string texto,bool evidencia)
        => Assert.Equal(evidencia,ConciliacionBandejaReglas.Evaluar(Fila(1,"A",1000m,texto,"Cobranza","SIGN_CREDITO"),[],Propios,3)?.Evidencia);

    [Fact]
    public void UnaReglaGenericaSinPruebaQuedaComoPosibleYNoSeExcluye()
    {
        var r=ConciliacionBandejaReglas.Evaluar(Fila(1,"A",-5000m,"TRANSFERENCIA DEBITADA A PROVEEDOR","TransferenciaInterna","PROV_TRANSF_OUT"),[],Propios,3);
        Assert.False(r!.Evidencia);
    }

    [Fact]
    public void LaContrapartidaSinCuitNiMarcaEsSoloPosible()
    {
        var salida=Fila(1,"A",-5000m,"TRANSFERENCIA ENVIADA","Gasto");
        var entrada=Fila(2,"B",5000m,"TRANSFERENCIA RECIBIDA DE UN TERCERO","Cobranza","SIGN_CREDITO");
        Assert.False(ConciliacionBandejaReglas.Evaluar(salida,[salida,entrada],Propios,3)!.Evidencia);
        Assert.Null(ConciliacionBandejaReglas.Evaluar(Fila(3,"A",-777m,"COMPRA CON TARJETA"),[],Propios,3));
    }

    [Fact]
    public void ElCuitPropioEnUnImpuestoNoEsTraspaso()
        => Assert.Null(ConciliacionBandejaReglas.Evaluar(Fila(1,"A",-900m,"PAGO VEP AFIP 27228073259","PagoImpuestos","GEN_PAGO_AFIP"),[],Propios,3));

    [Fact]
    public void ReconoceGastosPeroNoUnaTransferenciaConMotivoGastos()
    {
        var config=new ConciliacionGastosConfig();
        Assert.Equal("Gastos",ConciliacionBandejaReglas.Concepto(Fila(1,"A",-1210m,"COMISION MANTENIMIENTO"),config));
        Assert.Equal("IvaCredito",ConciliacionBandejaReglas.Concepto(Fila(2,"A",-254.10m,"IVA 21%"),config));
        Assert.Null(ConciliacionBandejaReglas.Concepto(Fila(3,"A",-50000m,"TRANSFERENCIA ENVIADA A JUAN / GASTOS"),config));
        Assert.Null(ConciliacionBandejaReglas.Concepto(Fila(4,"A",50000m,"PAGO DE GASTOS CLIENTE","Cobranza"),config));
    }
}

public sealed class BandejaSqlFactAttribute:FactAttribute
{
    public const string Variable="CONCILIACION_BANDEJA_TEST_SQL";
    public BandejaSqlFactAttribute()
    {
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable))) Skip=$"Requiere {Variable} sobre ALFANET2007_PRUEBA.";
    }
}

[Collection("Conciliacion SQL")]
public sealed class ConciliacionBandejaSqlTests(ITestOutputHelper salida)
{
    private static T Proxy<T>(Func<MethodInfo,object?[]?,object?> handler) where T:class
    {
        var p=DispatchProxy.Create<T,CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)p).Handler=handler;return p;
    }

    private static (ConciliacionBancariaService Conciliacion,CobranzasService Cobranzas,string Conexion) Servicios(CargaComprobantesArcaRuntime runtime)
    {
        var connection=Environment.GetEnvironmentVariable(BandejaSqlFactAttribute.Variable)!;
        Assert.Equal("ALFANET2007_PRUEBA",new SqlConnectionStringBuilder(connection).InitialCatalog);
        var session=new SessionDto();
        var sessions=Proxy<ISessionService>((m,_)=>m.Name switch{"GetConnectionString"=>connection,"GetActiveSession"=>session,_=>null});
        var users=Proxy<IAppUserSessionService>((m,_)=>m.Name switch{"get_IsAuthenticated"=>true,"IsAuthorizedForSession"=>true,"GetCurrentUserName"=>"Alberto",_=>null});
        var permisos=Proxy<IPermissionService>((_,_)=>Task.FromResult(true));
        return (new(sessions,users,permisos,runtime.Events,new()),new(sessions,users,permisos,runtime.Events),connection);
    }

    /// <summary>Solo lectura: reparte los extractos ya importados en la base de prueba.</summary>
    [BandejaSqlFact]
    public async Task SimulaLosExtractosImportadosSinGrabar()
    {
        using var runtime=new CargaComprobantesArcaRuntime();var (servicio,_,connection)=Servicios(runtime);
        await using var cn=new SqlConnection(connection);await cn.OpenAsync();
        const string huellas="""
            SELECT CONCAT((SELECT COUNT(*) FROM MV_ASIENTOS),'/',(SELECT COUNT(*) FROM V_MV_CPTE),'/',(SELECT COUNT(*) FROM MV_APLICACION),'/',
                (SELECT COUNT(*) FROM BK_MovimientoMatch),'/',(SELECT COUNT(*) FROM BK_MovimientoClasificado),'/',(SELECT COUNT(*) FROM BK_GeneracionAlfaLog),'/',
                (SELECT COUNT(*) FROM BK_CobroExistente),'/',(SELECT COUNT(*) FROM BK_Conciliacion),'/',(SELECT CHECKSUM_AGG(CHECKSUM(CLAVE,VALOR,CONVERT(nvarchar(max),ValorAux))) FROM TA_CONFIGURACION))
            """;
        var antes=await cn.ExecuteScalarAsync<string>(huellas);
        var inicio=DateTime.UtcNow;
        var s=await servicio.SimularBandejaAsync(new(new(2026,10,1),new(2026,12,14)));
        salida.WriteLine($"Tiempo {(DateTime.UtcNow-inicio).TotalSeconds:N1} s · pendientes {s.Items.Count} · ya registrados {s.YaRegistrados}");
        foreach(var g in Enum.GetValues<BandejaGrupo>())
        {
            salida.WriteLine($"{g}: {s.Cantidad(g)}");
            foreach(var m in s.Items.Where(i=>i.Grupo==g).GroupBy(i=>System.Text.RegularExpressions.Regex.Replace(i.Motivo,@"[\d.,/#]+","N")).OrderByDescending(x=>x.Count()).Take(12))
                salida.WriteLine($"    {m.Count(),4}  {m.Key}");
        }
        foreach(var g in s.Gastos) salida.WriteLine($"Asiento {g.Cuenta} {g.Mes:00}/{g.Anio}: {g.Total:N2} · {g.Movimientos.Count} mov. · errores: {string.Join(" | ",g.Errores)} · avisos: {string.Join(" | ",g.Avisos)}");
        Assert.Equal(antes,await cn.ExecuteScalarAsync<string>(huellas));
        Assert.Equal(s.Items.Count,s.Items.Select(i=>i.MovimientoId).Distinct().Count());
        // Ningún recibo ni saldo se ofrece dos veces.
        var vinculados=s.Items.Where(i=>i.Grupo==BandejaGrupo.Vincular).Select(i=>i.Recibos[0].Clave).ToList();
        Assert.Equal(vinculados.Count,vinculados.Distinct().Count());
        foreach(var f in s.Items.Where(i=>i.Grupo==BandejaGrupo.CobranzaNueva).SelectMany(i=>i.Facturas).GroupBy(f=>f.FacturaId))
            Assert.True(f.Sum(x=>x.Aplicado)<=f.Max(x=>x.Saldo));
    }

    [BandejaSqlFact]
    public async Task ReciboExistenteNuevoTraspasoComisionYReintentoConRollback()
    {
        using var runtime=new CargaComprobantesArcaRuntime();var (servicio,cobranzas,connection)=Servicios(runtime);
        await using var cn=new SqlConnection(connection);await cn.OpenAsync();
        using var tx=cn.BeginTransaction(IsolationLevel.Serializable);
        var tag="ENSAYO_BANDEJA_"+Guid.NewGuid().ToString("N");
        var fecha=new DateTime(2026,2,10);
        const string santander="111020303",provincia="111020301";
        var filtro=new ConciliacionBandejaFiltro(fecha,fecha);
        long import=0,importOtra=0;
        try
        {
            // Dos clientes con una factura pendiente y sin cobros en las fechas del ensayo.
            var candidatos=(await cn.QueryAsync<string>("SELECT DISTINCT LTRIM(RTRIM(CUENTA)) FROM ("+CobranzasService.SaldosFacturasSql+") s",new{cliente=""},tx,commandTimeout:120)).ToList();
            var clientes=new List<CobranzaDocumento>();
            foreach(var codigo in candidatos)
            {
                if(clientes.Count==2)break;
                if(await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM VE_COBRANZAS_REALIZADAS WHERE LTRIM(RTRIM(CUENTA))=@codigo AND FECHA>='20260101' AND FECHA<'20260301';",new{codigo},tx)>0)continue;
                var docs=await CobranzasService.PendientesAutorizadosAsync(cn,tx,codigo,"Alberto",default);
                var doc=docs.FirstOrDefault(d=>d.Unidad=="1"&&d.Saldo>5000&&docs.Count(x=>x.Saldo==d.Saldo)==1);
                if(doc is not null)clientes.Add(doc);
            }
            Assert.Equal(2,clientes.Count);
            var (viejo,nuevo)=(clientes[0],clientes[1]);
            var talonarioCb=(await CobranzasService.TalonariosBandejaAsync(cn,tx,"1",default))[0].Talonario;

            // Recibo que ya estaba cargado en Alfa cuando llega el extracto.
            var reciboPrevio=await cobranzas.GrabarEnTransaccionAsync(cn,tx,new(Guid.NewGuid(),viejo.Id,fecha,talonarioCb,[new(santander,viejo.Saldo)]),default);

            async Task<long> Importacion(string cuenta)=>await cn.ExecuteScalarAsync<long>("""
                INSERT BK_ImportacionExtracto(OrigenCodigo,ArchivoNombre,ArchivoRuta,FechaImportacionUtc,UsuarioImportacion,CantidadMovimientos,ImporteTotal,EstadoProceso,CuentaBanco)
                OUTPUT INSERTED.ImportacionId VALUES('Santander',@tag,'',SYSUTCDATETIME(),'ENSAYO',0,0,'IMPORTED',@cuenta);
                """,new{tag,cuenta},tx);
            import=await Importacion(santander);importOtra=await Importacion(provincia);
            async Task<long> Movimiento(long imp,decimal importe,string descripcion,string categoria,string regla,string? cliente=null)
            {
                var id=await cn.ExecuteScalarAsync<long>("""
                    INSERT BK_ExtractoMovimiento(ImportacionId,OrigenCodigo,FechaMovimiento,DescripcionOriginal,Importe)
                    OUTPUT INSERTED.MovimientoId VALUES(@imp,'Santander',@fecha,@descripcion,@importe);
                    """,new{imp,fecha,descripcion,importe},tx);
                await cn.ExecuteAsync("INSERT BK_MovimientoClasificado(MovimientoId,TipoMovimiento,Confianza,ReglaCodigo,ClienteProbableCodigo) VALUES(@id,@categoria,90,@regla,@cliente);",
                    new{id,categoria,regla,cliente},tx);
                return id;
            }
            var mExistente=await Movimiento(import,viejo.Saldo,"Transferencia recibida ENSAYO A","Cobranza","CLIENTE_MANUAL",viejo.Cliente);
            var mNuevo=await Movimiento(import,nuevo.Saldo,"Transferencia recibida ENSAYO B","Cobranza","CLIENTE_MANUAL",nuevo.Cliente);
            var mSalida=await Movimiento(import,-123456.78m,"Transf online banking propia ENSAYO","TransferenciaInterna","SIGN_DEBITO");
            var mEntrada=await Movimiento(importOtra,123456.78m,"TRANSF DE SAEZ/MARTA ESTER (27228073259) ENSAYO","Cobranza","SIGN_CREDITO");
            var mComision=await Movimiento(import,-1210m,"COMISION MANTENIMIENTO ENSAYO","Comision","SAN_COM_GRAL");
            var mIva=await Movimiento(import,-254.10m,"IVA 21% ENSAYO","Impuesto","SAN_IVA_COM");

            async Task<string> Totales()=>await cn.ExecuteScalarAsync<string>("""
                SELECT CONCAT((SELECT COUNT(*) FROM MV_ASIENTOS),'/',(SELECT COUNT(*) FROM V_MV_CPTE),'/',(SELECT COUNT(*) FROM MV_APLICACION),'/',
                    (SELECT COUNT(*) FROM BK_MovimientoMatch),'/',(SELECT COUNT(*) FROM BK_GeneracionAlfaLog),'/',(SELECT COUNT(*) FROM BK_Conciliacion))
                """,transaction:tx) ?? "";
            Task<ConciliacionBandejaSimulacion> Simular(params ConciliacionBandejaCorreccion[] c)=>servicio.SimularBandejaEnConexionAsync(cn,tx,filtro,c,default);
            ConciliacionBandejaItem Item(ConciliacionBandejaSimulacion s,long id)=>s.Items.Single(i=>i.MovimientoId==id);

            var antes=await Totales();
            var s=await Simular();
            var repetida=await Simular();
            Assert.Equal(antes,await Totales());
            Assert.Equal(s.Items.Select(i=>(i.MovimientoId,i.Grupo,i.Motivo)),repetida.Items.Select(i=>(i.MovimientoId,i.Grupo,i.Motivo)));
            foreach(var i in s.Items) salida.WriteLine($"{i.Grupo,-16} {i.Importe,14:N2}  {i.Motivo}");

            var existente=Item(s,mExistente);
            Assert.Equal(BandejaGrupo.Vincular,existente.Grupo);
            Assert.Equal(reciboPrevio.Comprobante,existente.Recibos.Single().Comprobante);
            Assert.True(existente.Recibos[0].EnCuentaBanco);
            var cobranza=Item(s,mNuevo);
            Assert.Equal(BandejaGrupo.CobranzaNueva,cobranza.Grupo);
            Assert.Equal(nuevo.Id,cobranza.Facturas.Single().FacturaId);
            Assert.Equal(nuevo.Saldo,cobranza.Facturas[0].Aplicado);
            Assert.Equal(BandejaGrupo.Traspaso,Item(s,mSalida).Grupo);
            Assert.Equal(BandejaGrupo.Traspaso,Item(s,mEntrada).Grupo);
            var gasto=Assert.Single(s.Gastos);
            Assert.Equal((santander,1464.10m),(gasto.Cuenta,gasto.Total));
            Assert.Equal([mComision,mIva],gasto.Movimientos);
            Assert.Empty(gasto.Errores);

            // Corrección y exclusión: cambian la propuesta sin grabar.
            var corregida=await Simular(new ConciliacionBandejaCorreccion(mNuevo,BandejaAccion.Excluir,Motivo:"lo reviso mañana"),new(mComision,BandejaAccion.Excluir),
                new(mSalida,BandejaAccion.Gasto,Concepto:"Gastos"));
            Assert.Equal(BandejaGrupo.Excluido,Item(corregida,mNuevo).Grupo);
            Assert.Contains("lo reviso mañana",Item(corregida,mNuevo).Motivo);
            Assert.Equal(BandejaGrupo.GastosImpuestos,Item(corregida,mSalida).Grupo);
            var parcial=await Simular(new ConciliacionBandejaCorreccion(mNuevo,BandejaAccion.Cobranza,Cliente:nuevo.Cliente,Aplicaciones:[new(nuevo.Id,nuevo.Saldo-1)]));
            Assert.Equal(BandejaGrupo.Dudoso,Item(parcial,mNuevo).Grupo); // lo aplicado no coincide con lo que entró al banco
            Assert.Equal(antes,await Totales());

            // Reintento con los servicios que usará la segunda etapa: misma operación, un solo recibo.
            await cn.ExecuteAsync("INSERT BK_MovimientoMatch(MovimientoId,TipoMatch,ClienteCodigo,Confianza,ResumenPropuesta) VALUES(@mNuevo,'Exacto',@cliente,99,'ENSAYO');",
                new{mNuevo,cliente=nuevo.Cliente},tx);
            var solicitud=new CobranzaSolicitud(Guid.NewGuid(),cobranza.Facturas[0].FacturaId,fecha,talonarioCb,[new(santander,cobranza.Importe)],mNuevo,
                Aplicaciones:cobranza.Facturas.Select(f=>new CobranzaAplicacion(f.FacturaId,f.Aplicado)).ToList());
            var recibos=await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM V_MV_CPTE WHERE TC='CB';",transaction:tx);
            var primero=await cobranzas.GrabarEnTransaccionAsync(cn,tx,solicitud,default);
            var trasPrimero=await Totales();
            var segundo=await cobranzas.GrabarEnTransaccionAsync(cn,tx,solicitud,default);
            Assert.Equal((primero.Comprobante,primero.NumeroAsiento),(segundo.Comprobante,segundo.NumeroAsiento));
            Assert.Equal(trasPrimero,await Totales());
            Assert.Equal(recibos+1,await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM V_MV_CPTE WHERE TC='CB';",transaction:tx));
            // Otra operación sobre el mismo movimiento se rechaza.
            await Assert.ThrowsAsync<InvalidOperationException>(()=>cobranzas.GrabarEnTransaccionAsync(cn,tx,solicitud with{Operacion=Guid.NewGuid()},default));

            // Gastos: se graba dos veces la misma solicitud y queda un solo asiento.
            var prep=await servicio.PrepararGastosEnConexionAsync(cn,tx,import,default);
            var unidad=prep.Catalogo.Unidades.Single(u=>u.Codigo=="1").Codigo;
            var talonario=(prep.Catalogo.Talonarios.FirstOrDefault(t=>t.Unidad==unidad) ?? prep.Catalogo.Talonarios.First(t=>t.Unidad is "" or "0")).Talonario;
            var gastos=new ConciliacionGastosSolicitud(Guid.NewGuid(),import,prep.Calculo.Huella,fecha,unidad,talonario,"ENSAYO BANDEJA",
                gasto.Renglones.ToDictionary(r=>r.Concepto,r=>r.Cuenta));
            var asiento=await servicio.GenerarGastosEnTransaccionAsync(cn,tx,gastos);
            var trasGastos=await Totales();
            var otraVez=await servicio.GenerarGastosEnTransaccionAsync(cn,tx,gastos);
            Assert.Equal(asiento.NumeroAsiento,otraVez.NumeroAsiento);
            Assert.Equal(trasGastos,await Totales());

            // Vincular el recibo existente, también dos veces.
            var vinculo=existente.Recibos[0];
            var comparacion=new ConciliacionCompararFiltro(santander,fecha,fecha,"Todos");
            var datos=await servicio.CompararEnConexionAsync(cn,tx,comparacion with{Buscar="ENSAYO A"});
            var linea=(await servicio.CompararEnConexionAsync(cn,tx,comparacion with{Buscar=reciboPrevio.Comprobante.Substring(4,8)}))
                .Alfa.Single(a=>a.Asiento==vinculo.Asiento.Asiento&&a.Secuencia==vinculo.Asiento.Secuencia);
            var vincular=new ConciliacionVincularSolicitud(Guid.NewGuid(),comparacion,
                [new(mExistente,datos.Banco.Single(b=>b.Id==mExistente).Huella)],[new(vinculo.Asiento,linea.Huella)]);
            var id=await servicio.ConciliarEnTransaccionAsync(cn,tx,vincular);
            var trasVinculo=await Totales();
            Assert.Equal(id,await servicio.ConciliarEnTransaccionAsync(cn,tx,vincular));
            Assert.Equal(trasVinculo,await Totales());

            // Volver a simular después de grabar: no vuelve a proponer nada de lo registrado.
            var final=await Simular();
            Assert.DoesNotContain(final.Items,i=>i.MovimientoId==mExistente||i.MovimientoId==mNuevo||i.MovimientoId==mComision||i.MovimientoId==mIva);
            Assert.Empty(final.Gastos);
            Assert.Equal(4,final.YaRegistrados);
        }
        finally { tx.Rollback(); }
        Assert.Equal(0,await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM BK_ImportacionExtracto WHERE ImportacionId IN (@import,@importOtra);",new{import,importOtra}));
    }
}
