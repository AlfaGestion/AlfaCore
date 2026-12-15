using System.Data;
using System.Globalization;
using System.Text.Json;
using AlfaCore.ConciliacionBancaria.Application.Abstractions;
using AlfaCore.ConciliacionBancaria.Application.DTOs;
using AlfaCore.ConciliacionBancaria.Application.Services;
using AlfaCore.ConciliacionBancaria.Domain.Entities;
using AlfaCore.ConciliacionBancaria.Domain.Enums;
using AlfaCore.ConciliacionBancaria.Infrastructure;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

// Bandeja «Administrativo bancario», primera versión: SIMULACIÓN. Solo consulta; la transacción nunca se confirma.
// La aprobación por lote (segunda etapa) está diseñada en docs/modulos/conciliacion-bandeja-administrativa.md.
public sealed partial class ConciliacionBancariaService
{
    private const string ClaveCuitsPropios="CONCILIACION-CUITS-PROPIOS";
    private const int MaxDiasBandeja=93,DiasRecibo=15;
    private static readonly string[] ClientesSeguros=["MANUAL_CLIENT","CUIT_MATCH","DB_CUIT_MATCH","ALIAS_EXACT","SHARED_ID_AMOUNT_MATCH"];

    private sealed class BandejaFila
    {
        public long Id { get; set; }
        public string Cuenta { get; set; }="";
        public DateTime Fecha { get; set; }
        public decimal Importe { get; set; }
        public string Descripcion { get; set; }="";
        public string Referencia { get; set; }="";
        public string Estado { get; set; }="";
        public string Moneda { get; set; }="";
        public string ContraparteNombre { get; set; }="";
        public string ContraparteCuit { get; set; }="";
        public string Categoria { get; set; }="";
        public string Regla { get; set; }="";
        public string ClienteManual { get; set; }="";
        public string ClientePropuesto { get; set; }="";
        public bool Conciliado { get; set; }
        public ConciliacionBandejaReglas.Fila Regla_()=>new(Id,Cuenta,Fecha,Importe,Descripcion,Categoria,Regla,ContraparteCuit);
    }

    private sealed class BandejaReciboFila
    {
        public string Periodo { get; set; }="";
        public byte Mes { get; set; }
        public int Asiento { get; set; }
        public string TipoRegistro { get; set; }="";
        public int Secuencia { get; set; }
        public DateTime Fecha { get; set; }
        public string Tc { get; set; }="";
        public string Comprobante { get; set; }="";
        public decimal Importe { get; set; }
        public string Cliente { get; set; }="";
        public string Nombre { get; set; }="";
        public string CuentaBanco { get; set; }="";
        public decimal ImporteBanco { get; set; }
        public DateTime? FechaBanco { get; set; }
        public bool Usado { get; set; }
        public string Clave=>$"{Tc}|{Comprobante}|{Periodo}|{Mes}|{Asiento}|{TipoRegistro}";
    }

    public Task<ConciliacionBandejaSimulacion> SimularBandejaAsync(ConciliacionBandejaFiltro filtro,
        IReadOnlyList<ConciliacionBandejaCorreccion>? correcciones=null,CancellationToken ct=default)
        => Ejecutar("SimularBandeja",async(cn,token)=>
        {
            using var tx=cn.BeginTransaction(IsolationLevel.ReadCommitted);
            try { return await SimularBandejaEnConexionAsync(cn,tx,filtro,correcciones ?? [],token); }
            finally { tx.Rollback(); }
        },ct);

    internal async Task<ConciliacionBandejaSimulacion> SimularBandejaEnConexionAsync(SqlConnection cn,SqlTransaction tx,
        ConciliacionBandejaFiltro filtro,IReadOnlyList<ConciliacionBandejaCorreccion> correcciones,CancellationToken ct)
    {
        var desde=filtro.Desde.Date;var hasta=filtro.Hasta.Date;var cuentaFiltro=filtro.Cuenta.Trim();
        if(desde>hasta||(hasta-desde).TotalDays>MaxDiasBandeja)
            throw new InvalidOperationException($"Elegí un período de hasta {MaxDiasBandeja+1} días.");
        if(correcciones.Select(c=>c.MovimientoId).Distinct().Count()!=correcciones.Count)
            throw new InvalidOperationException("Hay más de una corrección para el mismo movimiento.");
        var correccion=correcciones.ToDictionary(c=>c.MovimientoId);
        var usuario=users.GetCurrentUserName();
        CommandDefinition Q(string sql,object? args=null)=>new(sql,args,tx,commandTimeout:120,cancellationToken:ct);
        var criterios=await LeerCriterios(cn,tx,ct);
        var toleranciaTexto=await cn.ExecuteScalarAsync<string?>(Q("SELECT LTRIM(RTRIM(VALOR)) FROM dbo.TA_CONFIGURACION WHERE CLAVE='CONCILIACION-TOLERANCIA';"));
        var tolerancia=decimal.TryParse(toleranciaTexto,NumberStyles.Number,CultureInfo.InvariantCulture,out var margen)&&margen is >=0 and <=100 ? margen : 1m;
        var avisos=new List<string>();

        var cuentas=(await cn.QueryAsync<ConciliacionCuenta>(Q("""
            SELECT LTRIM(RTRIM(CODIGO)) Codigo,DESCRIPCION Descripcion,ISNULL(LTRIM(RTRIM(Moneda)),'') Moneda
            FROM dbo.MA_CUENTAS WHERE LTRIM(RTRIM(MEDIODEPAGO))='DB' AND ISNULL(Dada_De_Baja,0)=0 AND ISNULL(TITULO,0)=0
                AND ISNULL(NULLIF(LTRIM(RTRIM(MONEDA)),'0'),'1')='1';
            """))).ToDictionary(c=>c.Codigo,StringComparer.Ordinal);
        var propios=await CuitsPropiosAsync(cn,tx,ct);

        // Todas las cuentas y un margen de días: hacen falta para encontrar la contrapartida de un traspaso.
        var filas=(await cn.QueryAsync<BandejaFila>(Q("""
            SELECT TOP(20001) m.MovimientoId Id,ISNULL(LTRIM(RTRIM(i.CuentaBanco)),'') Cuenta,m.FechaMovimiento Fecha,m.Importe,
                m.DescripcionOriginal Descripcion,ISNULL(m.ReferenciaExterna,'') Referencia,m.EstadoRevision Estado,m.MonedaCodigo Moneda,
                ISNULL(m.ContraparteNombre,'') ContraparteNombre,ISNULL(m.ContraparteCuit,'') ContraparteCuit,
                ISNULL(c.TipoMovimiento,'NoIdentificado') Categoria,ISNULL(c.ReglaCodigo,'') Regla,
                CASE WHEN c.ReglaCodigo='CLIENTE_MANUAL' THEN ISNULL(LTRIM(RTRIM(c.ClienteProbableCodigo)),'') ELSE '' END ClienteManual,
                ISNULL(LTRIM(RTRIM(p.ClienteCodigo)),'') ClientePropuesto,
                CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.BK_ConciliacionBanco r WHERE r.MovimientoId=m.MovimientoId AND r.Activa=1) THEN 1 ELSE 0 END) Conciliado
            FROM dbo.BK_ExtractoMovimiento m JOIN dbo.BK_ImportacionExtracto i ON i.ImportacionId=m.ImportacionId
            OUTER APPLY(SELECT TOP(1) * FROM dbo.BK_MovimientoClasificado c WHERE c.MovimientoId=m.MovimientoId ORDER BY c.ClasificacionId DESC)c
            OUTER APPLY(SELECT TOP(1) ClienteCodigo FROM dbo.BK_MovimientoMatch p WHERE p.MovimientoId=m.MovimientoId
                AND p.EstadoPropuesta<>'RECLASIFICADO' ORDER BY p.MatchId DESC)p
            WHERE m.FechaMovimiento>=DATEADD(day,-@dias,@desde) AND m.FechaMovimiento<DATEADD(day,@dias+1,@hasta)
            ORDER BY m.FechaMovimiento,m.MovimientoId;
            """,new{desde,hasta,dias=criterios.Dias}))).AsList();
        if(filas.Count>20000)throw new InvalidOperationException("Hay demasiados movimientos. Elegí un período más corto.");
        var alcance=filas.Where(f=>f.Fecha.Date>=desde&&f.Fecha.Date<=hasta&&(cuentaFiltro.Length==0||f.Cuenta==cuentaFiltro)).ToList();
        var registrados=alcance.Where(f=>f.Conciliado||f.Estado is "Cobrado" or "Pagado" or "Registrado").Select(f=>f.Id).ToHashSet();
        var pendientes=alcance.Where(f=>!registrados.Contains(f.Id)).ToList();
        var reglas=filas.Select(f=>f.Regla_()).ToList();

        // Huella y datos contables de cada cuenta, con la misma consulta que usa «Conciliar cuenta».
        var banco=new Dictionary<long,ConciliacionFilaBanco>();
        var asientosBanco=new Dictionary<string,List<ConciliacionFilaAlfa>>(StringComparer.Ordinal);
        foreach(var cuenta in pendientes.Select(f=>f.Cuenta).Distinct().Where(cuentas.ContainsKey))
        {
            var comparacion=new ConciliacionCompararFiltro(cuenta,desde.AddDays(-DiasRecibo),hasta.AddDays(DiasRecibo));
            using var r=await cn.QueryMultipleAsync(Q(CompararBaseSql+"""
                SELECT * FROM #Banco;
                SELECT * FROM #Alfa WHERE ConciliacionId IS NULL AND Legacy=0 AND Importe<0;
                """,ArgumentosComparacion(comparacion)));
            foreach(var b in await r.ReadAsync<ConciliacionFilaBanco>())banco[b.Id]=b;
            asientosBanco[cuenta]=(await r.ReadAsync<ConciliacionFilaAlfa>()).AsList();
        }

        var tcGastos=await LeerComprobanteGastosAsync(cn,tx,ct);
        var catalogo=await AsientoCatalogoEnConexionAsync(cn,tx,ct,tcGastos);
        var (config,desdeModelo,desdePlan)=await LeerConfigGastosAsync(cn,tx,catalogo,ct);
        if(desdeModelo||desdePlan)avisos.Add("Las cuentas de gastos e impuestos son una sugerencia: todavía no hay una configuración guardada. Revisalas.");

        var items=new Dictionary<long,ConciliacionBandejaItem>();
        var conceptos=new Dictionary<long,string>();
        var cobros=new List<BandejaFila>();
        ConciliacionBandejaItem Item(BandejaFila f,BandejaGrupo grupo,string motivo)=>new()
        {
            MovimientoId=f.Id,Huella=banco.GetValueOrDefault(f.Id)?.Huella ?? "",Fecha=f.Fecha,Cuenta=f.Cuenta,
            CuentaNombre=cuentas.GetValueOrDefault(f.Cuenta)?.Descripcion ?? "",Descripcion=f.Descripcion,Referencia=f.Referencia,
            Importe=f.Importe,Grupo=grupo,Motivo=motivo,Corregido=correccion.ContainsKey(f.Id)
        };

        // 1. Separar lo que no es cobranza.
        foreach(var f in pendientes)
        {
            var c=correccion.GetValueOrDefault(f.Id);
            if(c?.Accion==BandejaAccion.Excluir)
            { items[f.Id]=Item(f,BandejaGrupo.Excluido,string.IsNullOrWhiteSpace(c.Motivo) ? "Excluido por vos." : $"Excluido por vos: {c.Motivo.Trim()}");continue; }
            if(!cuentas.ContainsKey(f.Cuenta)||f.Moneda!="ARS"||!banco.ContainsKey(f.Id))
            { items[f.Id]=Item(f,BandejaGrupo.Dudoso,"La importación no tiene una cuenta bancaria en pesos asignada o el movimiento no está en pesos.");continue; }
            if(c?.Accion==BandejaAccion.Traspaso)
            { items[f.Id]=Item(f,BandejaGrupo.Traspaso,"Marcado por vos como traspaso propio.");continue; }
            if(c?.Accion==BandejaAccion.Gasto)
            {
                if(!ConciliacionGastosBancarios.Claves.Contains(c.Concepto))
                { items[f.Id]=Item(f,BandejaGrupo.Dudoso,"Elegí un concepto de gasto o impuesto válido.");continue; }
                conceptos[f.Id]=c.Concepto;
                items[f.Id]=Item(f,BandejaGrupo.GastosImpuestos,$"Concepto elegido por vos: {ConciliacionGastosBancarios.Titulos[c.Concepto]}.") with{Concepto=c.Concepto};
                continue;
            }
            if(c?.Accion is BandejaAccion.Cobranza or BandejaAccion.Recibo)
            {
                if(f.Importe<=0){ items[f.Id]=Item(f,BandejaGrupo.Dudoso,"Solo un ingreso puede ser una cobranza.");continue; }
                cobros.Add(f);continue;
            }
            if(ConciliacionBandejaReglas.Concepto(f.Regla_(),config) is { } concepto)
            {
                conceptos[f.Id]=concepto;
                items[f.Id]=Item(f,BandejaGrupo.GastosImpuestos,$"La descripción del banco se reconoce como «{ConciliacionGastosBancarios.Titulos[concepto]}».") with{Concepto=concepto};
                continue;
            }
            if(c?.Accion!=BandejaAccion.NoTraspaso&&ConciliacionBandejaReglas.Evaluar(f.Regla_(),reglas,propios,criterios.Dias) is { } traspaso)
            { items[f.Id]=Item(f,traspaso.Evidencia ? BandejaGrupo.Traspaso : BandejaGrupo.Dudoso,traspaso.Motivo);continue; }
            if(f.Importe<=0)
            {
                items[f.Id]=Item(f,BandejaGrupo.Dudoso,f.Categoria switch
                {
                    "PagoProveedor"=>"Egreso clasificado como pago a proveedor: registralo con «Pagar proveedor».",
                    "PagoImpuestos"=>"Pago de impuestos (no es un impuesto bancario): necesita su propio asiento.",
                    "Sueldos"=>"Pago de sueldos: necesita su propio asiento.",
                    _=>"Egreso que no se reconoce como gasto ni impuesto bancario: revisá si es un pago a proveedor, un retiro u otro concepto."
                });
                continue;
            }
            if(f.Categoria is not ("Cobranza" or "TransferenciaInterna")&&c?.Accion!=BandejaAccion.NoTraspaso)
            { items[f.Id]=Item(f,BandejaGrupo.Dudoso,$"Ingreso clasificado como «{f.Categoria}»: no se propone como cobranza.");continue; }
            cobros.Add(f);
        }

        // 2. Recibos ya registrados.
        var recibos=await RecibosAsync(cn,tx,desde.AddDays(-DiasRecibo),hasta.AddDays(DiasRecibo),usuario,ct);
        var disponibles=recibos.Where(r=>!r.Usado).ToList();
        ConciliacionBandejaRecibo Recibo(BandejaReciboFila r,bool enBanco)=>new(r.Clave,r.Tc,r.Comprobante,enBanco ? r.FechaBanco ?? r.Fecha : r.Fecha,
            enBanco ? r.ImporteBanco : r.Importe,r.Cliente,r.Nombre,enBanco,
            new(r.Periodo,r.Mes,r.Asiento,r.TipoRegistro,enBanco ? r.Secuencia : 1));
        List<ConciliacionBandejaRecibo> EnBanco(BandejaFila f)=>disponibles
            .Where(r=>r.CuentaBanco==f.Cuenta&&Math.Abs(r.ImporteBanco-f.Importe)<=criterios.Tolerancia
                &&Math.Abs(((r.FechaBanco ?? r.Fecha).Date-f.Fecha.Date).TotalDays)<=criterios.Dias)
            .GroupBy(r=>r.Clave).Select(g=>Recibo(g.First(),true)).ToList();
        List<ConciliacionBandejaRecibo> DeCliente(BandejaFila f,string cliente)=>cliente.Length==0 ? [] : disponibles
            .Where(r=>r.Cliente==cliente&&Math.Abs(r.Importe-f.Importe)<=tolerancia&&Math.Abs((r.Fecha.Date-f.Fecha.Date).TotalDays)<=DiasRecibo)
            .GroupBy(r=>r.Clave).Select(g=>Recibo(g.First(),false)).ToList();

        var tomados=new HashSet<string>(StringComparer.Ordinal);
        void Vincular(BandejaFila f,ConciliacionBandejaRecibo r,string motivo)
        {
            tomados.Add(r.Clave);
            items[f.Id]=Item(f,BandejaGrupo.Vincular,motivo) with{Cliente=r.Cliente,ClienteNombre=r.Nombre,Recibos=[r]};
        }
        // Primero lo elegido a mano.
        foreach(var f in cobros.Where(f=>correccion.GetValueOrDefault(f.Id)?.Accion==BandejaAccion.Recibo).ToList())
        {
            var elegido=correccion[f.Id].Recibo;
            var candidatos=EnBanco(f).Concat(DeCliente(f,f.ClienteManual.Length>0 ? f.ClienteManual : f.ClientePropuesto)).ToList();
            var r=candidatos.FirstOrDefault(x=>x.Clave==elegido&&!tomados.Contains(x.Clave));
            if(r is null)items[f.Id]=Item(f,BandejaGrupo.Dudoso,"El recibo elegido ya no está disponible para este movimiento.") with{Recibos=candidatos};
            else Vincular(f,r,"Recibo elegido por vos.");
            cobros.Remove(f);
        }
        // Coincidencia en la misma cuenta bancaria: solo si es única en los dos sentidos.
        var porBanco=cobros.Where(f=>correccion.GetValueOrDefault(f.Id)?.Accion!=BandejaAccion.Cobranza)
            .ToDictionary(f=>f.Id,f=>EnBanco(f).Where(r=>!tomados.Contains(r.Clave)).ToList());
        var reclamos=porBanco.Values.SelectMany(v=>v).GroupBy(r=>r.Clave).ToDictionary(g=>g.Key,g=>g.Count());
        foreach(var f in cobros.ToList())
        {
            if(!porBanco.TryGetValue(f.Id,out var candidatos)||candidatos.Count==0)continue;
            if(candidatos.Count==1&&reclamos[candidatos[0].Clave]==1)
                Vincular(f,candidatos[0],"Hay un solo recibo sin vincular con ingreso a esta misma cuenta bancaria, mismo importe y fecha cercana.");
            else items[f.Id]=Item(f,BandejaGrupo.Dudoso,candidatos.Count>1
                    ? $"Hay {candidatos.Count} recibos que coinciden en cuenta, importe y fecha: elegí cuál es."
                    : "El mismo recibo coincide con más de un movimiento del banco: elegí a cuál corresponde.") with{Recibos=candidatos};
            cobros.Remove(f);
        }

        // 3. Cobranzas nuevas, con el mismo motor de propuestas y saldos actuales. Primero las corregidas, que reservan saldo.
        var repo=new BandejaRepository(cn,tx,usuario);
        var medios=await CobranzasService.MediosBandejaAsync(cn,tx,ct);
        var talonarios=new Dictionary<string,bool>(StringComparer.Ordinal);
        foreach(var f in cobros.OrderBy(f=>correccion.ContainsKey(f.Id) ? 0 : 1).ThenBy(f=>f.Fecha).ThenBy(f=>f.Id))
        {
            ct.ThrowIfCancellationRequested();
            var c=correccion.GetValueOrDefault(f.Id);
            var manual=c?.Accion==BandejaAccion.Cobranza&&c.Cliente.Trim().Length>0 ? c.Cliente.Trim() : f.ClienteManual;
            var (propuesta,resolucion)=await ProponerAsync(repo,f,manual,tolerancia,ct);
            var cliente=manual.Length>0 ? manual : propuesta.Match.ClientCode.Trim();
            var docs=cliente.Length==0 ? [] : await repo.DocumentosAsync(cliente,ct);
            var pendientesCliente=docs.Select(d=>Factura(d,0,repo.Libre(d))).Where(d=>d.Saldo>0).ToList();
            var nombre=docs.FirstOrDefault()?.Nombre ?? propuesta.Match.ClientName;
            ConciliacionBandejaItem Dudoso(string motivo,IReadOnlyList<ConciliacionBandejaFactura>? facturas=null,IReadOnlyList<ConciliacionBandejaRecibo>? con=null)
                =>Item(f,BandejaGrupo.Dudoso,motivo) with{Cliente=cliente,ClienteNombre=nombre,Pendientes=pendientesCliente,Facturas=facturas ?? [],Recibos=con ?? []};

            if(c?.Accion!=BandejaAccion.Cobranza)
            {
                var candidatos=DeCliente(f,cliente).Where(r=>!tomados.Contains(r.Clave)).ToList();
                if(candidatos.Count==1) { Vincular(f,candidatos[0],$"El cliente ya tiene un recibo por el mismo importe dentro de los {DiasRecibo} días, cargado fuera de esta cuenta bancaria. Se reconoce sin generar otro.");continue; }
                if(candidatos.Count>1) { items[f.Id]=Dudoso($"El cliente tiene {candidatos.Count} recibos que coinciden: elegí cuál es.",con:candidatos);continue; }
            }
            if(cliente.Length==0)
            { items[f.Id]=Dudoso(resolucion=="AMBIGUOUS_CLIENTS" ? "Varios clientes comparten ese nombre o CUIT: elegí el cliente." : "No se pudo identificar al cliente.");continue; }

            List<(CobranzaDocumento Doc,decimal Importe)> aplicar;
            if(c?.Accion==BandejaAccion.Cobranza&&c.Aplicaciones is { Count: >0 } elegidas)
            {
                aplicar=elegidas.Select(a=>(Doc:docs.FirstOrDefault(d=>d.Id==a.FacturaId),a.Importe)).Where(x=>x.Doc is not null&&x.Importe>0&&x.Importe<=repo.Libre(x.Doc))
                    .Select(x=>(x.Doc!,x.Importe)).ToList();
                if(aplicar.Count!=elegidas.Count)
                { items[f.Id]=Dudoso("Una factura elegida ya no tiene saldo suficiente o no es de ese cliente. Volvé a elegir.");continue; }
            }
            else
            {
                aplicar=propuesta.Aplicaciones.Select(a=>(Doc:docs.FirstOrDefault(d=>d.Tc==a.DocumentType&&d.Comprobante==$"{a.EmissionCenter:D4}{a.DocumentNumber:D8}{a.Letter}"),a.AppliedAmount))
                    .Where(x=>x.Doc is not null).Select(x=>(x.Doc!,x.AppliedAmount)).ToList();
                var facturas=aplicar.Select(x=>Factura(x.Doc,x.Importe,repo.Libre(x.Doc))).ToList();
                var tipo=propuesta.Match.MatchingType;
                if(tipo==MatchingType.CobranzaYaRegistrada)
                { items[f.Id]=Dudoso("Alfa ya tiene una cobranza de este cliente por un importe igual en fechas cercanas. Revisá la cuenta corriente antes de generar otra.");continue; }
                if(tipo==MatchingType.Parcial)
                { items[f.Id]=Dudoso("Ninguna factura coincide: el importe solo cubriría parte de una. Confirmá a qué se aplica.",facturas);continue; }
                if(tipo is not (MatchingType.Exacto or MatchingType.Multiple)||aplicar.Count==0)
                { items[f.Id]=Dudoso(pendientesCliente.Count==0 ? "El cliente no tiene facturas pendientes: sería un anticipo." : "Ninguna combinación de facturas pendientes da el importe.");continue; }
                if(c?.Accion!=BandejaAccion.Cobranza&&!ClientesSeguros.Contains(resolucion))
                { items[f.Id]=Dudoso("El importe coincide, pero el cliente se identificó solo por parecido de nombre. Confirmá el cliente.",facturas);continue; }
            }

            // Reglas del recibo (las mismas que se aplican al grabar).
            var unidad=aplicar[0].Doc.Unidad;
            if(aplicar.Select(x=>x.Doc.Unidad).Distinct().Count()>1)
            { items[f.Id]=Dudoso("Las facturas son de unidades distintas: un recibo no puede mezclarlas.");continue; }
            if(!medios.Any(m=>m.Cuenta==f.Cuenta&&m.Tipo=="DB"&&m.Moneda=="1"))
            { items[f.Id]=Dudoso("La cuenta bancaria no está habilitada como medio de cobro.");continue; }
            if(!talonarios.TryGetValue(unidad,out var hayTalonario))
                talonarios[unidad]=hayTalonario=(await CobranzasService.TalonariosBandejaAsync(cn,tx,unidad,ct)).Count>0;
            if(!hayTalonario)
            { items[f.Id]=Dudoso($"No hay talonario CB para la unidad {unidad}.");continue; }
            var aplicaciones=aplicar.Select(x=>new CobranzaAplicacion(x.Doc.Id,x.Importe)).ToList();
            try
            {
                CobranzasService.ValidarImportes(new(Guid.NewGuid(),aplicaciones[0].FacturaId,f.Fecha.Date,0,[new(f.Cuenta,f.Importe)],f.Id,null,aplicaciones));
            }
            catch(InvalidOperationException ex)
            {
                // Los motores aceptan una tolerancia; el recibo exige que lo aplicado sume exactamente lo que entró al banco.
                items[f.Id]=Dudoso($"{ex.Message} (banco {Dinero(f.Importe)}, aplicado {Dinero(aplicaciones.Sum(a=>a.Importe))}).",
                    aplicar.Select(x=>Factura(x.Doc,x.Importe,repo.Libre(x.Doc))).ToList());
                continue;
            }
            var texto=c?.Accion==BandejaAccion.Cobranza ? "Cobranza confirmada por vos." :
                $"Cliente identificado {Resolucion(resolucion)}; el importe coincide con {(aplicar.Count==1 ? "el saldo de una factura" : $"la suma de {aplicar.Count} facturas")} pendiente{(aplicar.Count==1 ? "" : "s")}.";
            if(aplicar.Count==1&&docs.Count(d=>repo.Libre(d)==aplicar[0].Importe)>1)
                texto+=" Hay otras facturas con el mismo saldo: se tomó la más antigua.";
            items[f.Id]=Item(f,BandejaGrupo.CobranzaNueva,texto) with
            {
                Cliente=cliente,ClienteNombre=nombre,Unidad=unidad,Pendientes=pendientesCliente,
                Facturas=aplicar.Select(x=>Factura(x.Doc,x.Importe,repo.Libre(x.Doc))).ToList()
            };
            foreach(var (doc,importe) in aplicar)repo.Reservar(doc,importe);
        }

        var gastos=ArmarGastos(items.Values,banco,conceptos,config,criterios.Tolerancia,catalogo,cuentas,asientosBanco,tcGastos,desde,hasta);
        return new(filtro,items.Values.OrderBy(i=>i.Grupo).ThenBy(i=>i.Fecha).ThenBy(i=>i.MovimientoId).ToList(),gastos,registrados.Count,
            propios.OrderBy(x=>x).ToList(),avisos,DateTime.Now);
    }

    private static ConciliacionBandejaFactura Factura(CobranzaDocumento d,decimal aplicado,decimal libre)
        =>new(d.Id,$"{d.Tc} {d.Numero} · {d.Fecha:dd/MM/yyyy}",d.Unidad,libre,aplicado);

    private static string Dinero(decimal v)=>v.ToString("N2",CultureInfo.GetCultureInfo("es-AR"));

    private static string Resolucion(string r)=>r switch
    {
        "MANUAL_CLIENT"=>"a mano","CUIT_MATCH" or "DB_CUIT_MATCH"=>"por CUIT","ALIAS_EXACT"=>"por un alias guardado",
        "SHARED_ID_AMOUNT_MATCH"=>"por CUIT compartido e importe exacto",_=>"por el nombre"
    };

    private static IReadOnlyList<ConciliacionBandejaGastos> ArmarGastos(IEnumerable<ConciliacionBandejaItem> items,
        IReadOnlyDictionary<long,ConciliacionFilaBanco> banco,IReadOnlyDictionary<long,string> conceptos,ConciliacionGastosConfig config,decimal tolerancia,
        ConciliacionAsientoCatalogo catalogo,IReadOnlyDictionary<string,ConciliacionCuenta> cuentas,
        IReadOnlyDictionary<string,List<ConciliacionFilaAlfa>> asientos,string tc,DateTime desde,DateTime hasta)
    {
        var grupos=new List<ConciliacionBandejaGastos>();
        foreach(var g in items.Where(i=>i.Grupo==BandejaGrupo.GastosImpuestos).GroupBy(i=>(i.Cuenta,i.Fecha.Year,i.Fecha.Month))
            .OrderBy(g=>g.Key.Cuenta).ThenBy(g=>g.Key.Year).ThenBy(g=>g.Key.Month))
        {
            // Mismo cálculo que el asiento de gastos bancarios por extracto, aplicado a una cuenta y un mes.
            var calculo=ConciliacionGastosBancarios.Calcular(g.Select(i=>banco[i.MovimientoId]),config,tolerancia,conceptos);
            var errores=calculo.Errores.ToList();var avisos=calculo.Avisos.ToList();
            var renglones=new List<ConciliacionBandejaRenglon>();
            foreach(var concepto in calculo.Conceptos.Where(c=>c.Cantidad>0))
            {
                var cuenta=config.Cuenta(concepto.Clave);
                var nombre=catalogo.Cuentas.FirstOrDefault(x=>x.Codigo==cuenta)?.Descripcion ?? "";
                if(nombre.Length==0)errores.Add($"Falta la cuenta contable de «{concepto.Titulo}».");
                if(concepto.Importe<0)errores.Add($"Las devoluciones de «{concepto.Titulo}» superan los cargos del mes: registralas aparte.");
                renglones.Add(new(concepto.Clave,concepto.Titulo,cuenta,nombre,concepto.Cantidad,concepto.Importe));
            }
            var inicio=new DateTime(g.Key.Year,g.Key.Month,1);
            if(inicio<desde||inicio.AddMonths(1).AddDays(-1)>hasta)
                avisos.Add("El período elegido no cubre el mes completo: el asiento del mes puede quedar parcial.");
            var previos=asientos.GetValueOrDefault(g.Key.Cuenta)?.Where(a=>a.Fecha.Year==g.Key.Year&&a.Fecha.Month==g.Key.Month
                &&a.Comprobante.StartsWith(tc+" ",StringComparison.OrdinalIgnoreCase)).ToList() ?? [];
            if(previos.Count>0)
                avisos.Add($"Ya hay {previos.Count} asiento(s) {tc} sin conciliar en esta cuenta y mes por {Dinero(-previos.Sum(a=>a.Importe))}: revisá que estos gastos no estén registrados.");
            grupos.Add(new(g.Key.Cuenta,cuentas[g.Key.Cuenta].Descripcion,g.Key.Year,g.Key.Month,tc,calculo.Total,renglones,
                calculo.Movimientos.Select(m=>m.Id).ToList(),errores,avisos));
        }
        return grupos;
    }

    private static async Task<HashSet<string>> CuitsPropiosAsync(SqlConnection cn,SqlTransaction tx,CancellationToken ct)
    {
        var valores=await cn.QueryAsync<string?>(new CommandDefinition("""
            SELECT CONVERT(nvarchar(max),CUIT) FROM dbo.V_TA_UnidadNegocio
            UNION ALL SELECT COALESCE(NULLIF(LTRIM(RTRIM(VALOR)),''),CONVERT(nvarchar(max),ValorAux)) FROM dbo.TA_CONFIGURACION
                WHERE CLAVE IN ('CUIT','WSFE_CUIT',@clave);
            """,new{clave=ClaveCuitsPropios},tx,cancellationToken:ct));
        return valores.SelectMany(v=>(v ?? "").Split([',',';','|'],StringSplitOptions.RemoveEmptyEntries))
            .Select(ContraparteBancaria.NormalizarCuit).Where(v=>v.Length==11).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Recibos (CB/CBFP/CBCT) del período con sus ingresos a cuentas bancarias. «Usado»: ya vinculado o reconocido.</summary>
    private static async Task<List<BandejaReciboFila>> RecibosAsync(SqlConnection cn,SqlTransaction tx,DateTime desde,DateTime hasta,string usuario,CancellationToken ct)
        => (await cn.QueryAsync<BandejaReciboFila>(new CommandDefinition("""
            SELECT r.PERIODO Periodo,r.MES_OPERATIVO Mes,r.[NUMERO ASIENTO] Asiento,r.TIPO_REG TipoRegistro,ISNULL(b.SECUENCIA,1) Secuencia,
                r.FECHA Fecha,LTRIM(RTRIM(r.TC)) Tc,ISNULL(r.SUCURSAL,'')+ISNULL(r.NUMERO,'')+ISNULL(r.LETRA,'') Comprobante,
                CONVERT(decimal(19,4),r.IMPORTE) Importe,LTRIM(RTRIM(r.CUENTA)) Cliente,LTRIM(RTRIM(ISNULL(cl.RAZON_SOCIAL,''))) Nombre,
                ISNULL(LTRIM(RTRIM(b.CUENTA)),'') CuentaBanco,CONVERT(decimal(19,4),ISNULL(b.IMPORTE,0)) ImporteBanco,b.FECHA FechaBanco,
                CONVERT(bit,CASE WHEN
                    EXISTS(SELECT 1 FROM dbo.BK_CobroExistente x WHERE x.CuentaCliente=LTRIM(RTRIM(r.CUENTA)) AND x.Periodo=r.PERIODO
                        AND x.Mes=r.MES_OPERATIVO AND x.Asiento=r.[NUMERO ASIENTO] AND x.TipoRegistro=r.TIPO_REG AND x.Secuencia=r.SECUENCIA)
                    OR (LTRIM(RTRIM(r.TC))='CB' AND EXISTS(SELECT 1 FROM dbo.ALFACORE_COBRANZA_OPERACION o WHERE o.MovimientoId IS NOT NULL
                        AND o.Comprobante=ISNULL(r.SUCURSAL,'')+ISNULL(r.NUMERO,'')+ISNULL(r.LETRA,'')))
                    OR ISNULL(b.Conciliado,0)=1
                    OR EXISTS(SELECT 1 FROM dbo.BK_ConciliacionAlfa a WHERE a.Activa=1 AND a.Periodo=r.PERIODO AND a.Mes=r.MES_OPERATIVO
                        AND a.Asiento=r.[NUMERO ASIENTO] AND a.TipoRegistro=r.TIPO_REG)
                    OR EXISTS(SELECT 1 FROM dbo.MV_CONCILIACION l WHERE l.Periodo=b.PERIODO AND l.Mes_Operativo=b.MES_OPERATIVO
                        AND l.[Numero Asiento]=b.[NUMERO ASIENTO] AND l.Tipo_Reg=b.TIPO_REG AND l.Secuencia=b.SECUENCIA AND l.Conciliado=1)
                    THEN 1 ELSE 0 END) Usado
            FROM dbo.MV_ASIENTOS r
            LEFT JOIN dbo.MV_ASIENTOS b ON b.PERIODO=r.PERIODO AND b.MES_OPERATIVO=r.MES_OPERATIVO AND b.[NUMERO ASIENTO]=r.[NUMERO ASIENTO]
                AND b.TIPO_REG=r.TIPO_REG AND b.TC=r.TC AND b.SUCURSAL=r.SUCURSAL AND b.NUMERO=r.NUMERO AND b.[DEBE-HABER]='D'
                AND EXISTS(SELECT 1 FROM dbo.MA_CUENTAS m WHERE m.CODIGO=b.CUENTA AND LTRIM(RTRIM(m.MEDIODEPAGO))='DB')
            LEFT JOIN dbo.VT_CLIENTES cl ON LTRIM(RTRIM(cl.CODIGO))=LTRIM(RTRIM(r.CUENTA))
            WHERE r.FECHA>=@desde AND r.FECHA<DATEADD(day,1,@hasta) AND r.TC IN ('CB','CBFP','CBCT') AND r.SECUENCIA=1 AND r.[DEBE-HABER]='H'
                AND ISNULL(r.EsResumen,0)=0 AND LTRIM(RTRIM(r.MONEDA))='1'
                AND EXISTS(SELECT 1 FROM dbo.TA_USUARIOS u WHERE UPPER(LTRIM(RTRIM(u.NOMBRE)))=UPPER(@usuario)
                    AND (ISNULL(u.AdminCentral,0)=1 OR LTRIM(RTRIM(u.UNEGOCIO))=LTRIM(RTRIM(r.UNEGOCIO))))
                AND NOT EXISTS(SELECT 1 FROM dbo.V_MV_CPTE f WHERE f.TC=r.TC AND f.SUCURSAL=r.SUCURSAL AND f.NUMERO=r.NUMERO
                    AND f.LETRA=r.LETRA AND ISNULL(f.ANULADA,0)=1)
            ORDER BY r.FECHA,r.[NUMERO ASIENTO];
            """,new{desde,hasta,usuario},tx,commandTimeout:120,cancellationToken:ct))).AsList();

    private sealed record BandejaPropuesta(MovementMatchProposal Match,IReadOnlyCollection<MovementApplicationDto> Aplicaciones);

    private static async Task<(BandejaPropuesta Propuesta,string Resolucion)> ProponerAsync(BandejaRepository repo,BandejaFila f,string clienteManual,
        decimal tolerancia,CancellationToken ct)
    {
        repo.Candidato=new CobranzaCandidateDto
        {
            MovementId=f.Id,MovementDate=f.Fecha,Amount=f.Importe,Description=f.Descripcion,CounterpartyName=f.ContraparteNombre,
            CounterpartyTaxId=f.ContraparteCuit,ClassifiedClientCode=clienteManual.Length>0 ? clienteManual : null,
            ClassifiedClientName=clienteManual.Length>0 ? clienteManual : null,ClientManuallyAssigned=clienteManual.Length>0
        };
        await new DeterministicMatchingService(repo,tolerancia).GenerateMatchesAsync(0,ct);
        var propuesta=repo.Ultima!;
        using var evidencia=JsonDocument.Parse(propuesta.Match.EvidenceJson);
        return (propuesta,evidencia.RootElement.GetProperty("clientResolution").GetString() ?? "");
    }

    /// <summary>
    /// Repositorio del motor de propuestas que no escribe: captura lo que se habría guardado, usa las facturas con las reglas
    /// del recibo y descuenta lo ya propuesto a otro movimiento de la misma simulación.
    /// </summary>
    private sealed class BandejaRepository(SqlConnection cn,SqlTransaction tx,string usuario) : IBankStatementRepository
    {
        private readonly ConciliacionRepository lectura=new(cn,tx);
        private readonly Dictionary<string,IReadOnlyList<CobranzaDocumento>> documentos=new(StringComparer.Ordinal);
        private readonly Dictionary<int,decimal> reservado=[];
        private IReadOnlyCollection<ClientAliasDto>? alias;
        public CobranzaCandidateDto? Candidato;
        public BandejaPropuesta? Ultima;

        public async Task<IReadOnlyList<CobranzaDocumento>> DocumentosAsync(string cliente,CancellationToken ct)
        {
            if(!documentos.TryGetValue(cliente,out var docs))
                documentos[cliente]=docs=await CobranzasService.PendientesAutorizadosAsync(cn,tx,cliente,usuario,ct);
            return docs;
        }
        public decimal Libre(CobranzaDocumento d)=>d.Saldo-reservado.GetValueOrDefault(d.Id);
        public void Reservar(CobranzaDocumento d,decimal importe)=>reservado[d.Id]=reservado.GetValueOrDefault(d.Id)+importe;

        public Task<IReadOnlyCollection<CobranzaCandidateDto>> GetCobranzasForMatchingAsync(long importId,CancellationToken ct=default)
            => Task.FromResult<IReadOnlyCollection<CobranzaCandidateDto>>([Candidato!]);
        public async Task<IReadOnlyCollection<ClientAliasDto>> GetClientAliasesAsync(CancellationToken ct=default)
            => alias??=await lectura.GetClientAliasesAsync(ct);
        public async Task<IReadOnlyCollection<PendingDocumentDto>> GetPendingDocumentsAsync(string clientCode,CancellationToken ct=default)
            => (await DocumentosAsync(clientCode.Trim(),ct)).Where(d=>Libre(d)>0&&d.Comprobante.Length==13).Select(d=>new PendingDocumentDto
            {
                ClientCode=d.Cliente,ClientName=d.Nombre,DocumentType=d.Tc,Letter=d.Comprobante[^1..],
                EmissionCenter=int.Parse(d.Comprobante[..4],CultureInfo.InvariantCulture),
                DocumentNumber=long.Parse(d.Comprobante.Substring(4,8),CultureInfo.InvariantCulture),
                PendingBalance=Libre(d),DueDate=d.Vencimiento
            }).ToList();
        public Task<IReadOnlyCollection<ClientSearchResultDto>> SearchClientByNameAsync(string name,string? taxId,CancellationToken ct=default)
            => lectura.SearchClientByNameAsync(name,taxId,ct);
        public Task<bool> HasRecentlyRegisteredPaymentAsync(string clientCode,decimal amount,DateTime date,CancellationToken ct=default)
            => lectura.HasRecentlyRegisteredPaymentAsync(clientCode,amount,date,ct);
        public Task SaveMatchAsync(MovementMatchProposal match,IReadOnlyCollection<MovementApplicationDto> applications,CancellationToken ct=default)
        { Ultima=new(match,applications);return Task.CompletedTask; }
        public Task<IReadOnlyCollection<BankStatementMovement>> GetMovementsByImportAsync(long importId,CancellationToken ct=default)=>throw new NotSupportedException();
        public Task<IReadOnlyCollection<InterpretationRule>> GetActiveRulesAsync(CancellationToken ct=default)=>throw new NotSupportedException();
        public Task SaveClassificationsAsync(IReadOnlyCollection<ClassifiedMovement> classifications,CancellationToken ct=default)=>throw new NotSupportedException();
    }
}
