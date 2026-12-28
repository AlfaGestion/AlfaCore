using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Escribe todos los efectos locales en la transacción del coordinador; nunca hace commit ni llama a ARCA.</summary>
public sealed class CargaComprobantesGrabador(CargaComprobantesPlanificador planificador,
    CargaComprobantesActualizadorOrigen actualizador)
{
    public async Task<CargaComprobantesGrabacionResultado> GrabarAsync(SqlConnection cn, SqlTransaction tx,
        CargaComprobantesContexto contexto, CargaComprobantesPlanGrabacion plan, Guid operacion,
        long numero, string cae, DateTime vencimientoCae, CancellationToken ct)
    {
        if (tx.Connection != cn) throw new ArgumentException("Se requiere la transacción activa de esta conexión.");
        if (numero is <= 0 or > 99999999) throw new CargaComprobantesReglaException("Número fiscal fuera del formato legacy.");
        // Modificación de un comprobante grabado: se borra lo anterior en esta misma transacción y se regraba con el mismo número.
        CargaComprobantesEdicionEstado? edicion = null;
        if (plan.Directa?.EditarId is { } editarId)
        {
            edicion = await CargaComprobantesEdicion.EvaluarAsync(cn, tx, editarId, ct, bloquear: true);
            if (!edicion.Editable) throw new CargaComprobantesReglaException(edicion.Motivo);
            if (edicion.Tc != plan.Tc.Trim() || edicion.Sucursal != plan.PuntoVenta.ToString("0000") || edicion.Letra != plan.Letra)
                throw new CargaComprobantesReglaException($"El comprobante es {edicion.Tc} {edicion.Letra} {edicion.Sucursal}: no se puede cambiar el tipo, el punto de venta ni la letra. Si el cliente cambió a uno con otra letra, anulá este y cargá uno nuevo.");
            if (numero != CargaComprobantesEmisionService.NumeroVistaPrevia && numero != 99999998 && numero.ToString("00000000") != edicion.Numero.PadLeft(8, '0'))
                throw new CargaComprobantesReglaException("La modificación debe conservar el número del comprobante.");
            await CargaComprobantesEdicion.EliminarAsync(cn, tx, edicion, ct);
        }
        foreach (var parte in (plan.Directa is null ? plan.Partes : []).OrderBy(x=>x.OrigenId)) await cn.ExecuteAsync(new CommandDefinition("""
            SELECT ID FROM dbo.V_MV_CPTE WITH(UPDLOCK,HOLDLOCK) WHERE ID=@Id;
            SELECT ID FROM dbo.V_MV_CPTEINSUMOS WITH(UPDLOCK,HOLDLOCK) WHERE TC=@Tc AND IDCOMPROBANTE=@Comprobante;
            """, new { Id = parte.OrigenId, parte.Origen.Tc, parte.Origen.Comprobante }, tx, cancellationToken: ct));
        var actual = await planificador.CrearAsync(cn, contexto, plan.OrigenId, plan.Talonario, plan.Cantidades, plan.Fecha, ct, tx, plan.Directa);
        if (actual.Huella != (plan.HuellaDatos.Length > 0 ? plan.HuellaDatos : plan.Huella)) throw new CargaComprobantesReglaException("Cambió el origen, cliente o configuración después de preparar la factura. No se grabó ningún movimiento local.");
        var sucursal = plan.PuntoVenta.ToString("0000");
        var nro = numero.ToString("00000000");
        var comprobante = sucursal + nro + plan.Letra;
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT COUNT(*) FROM dbo.V_MV_CPTE WITH(UPDLOCK,HOLDLOCK) WHERE LTRIM(RTRIM(TC))=@TipoDestino AND IDCOMPROBANTE=@Comprobante;
            """, new { Comprobante = comprobante, TipoDestino = plan.Tc }, tx, cancellationToken: ct)) != 0)
            throw new CargaComprobantesReglaException("Ese número de factura ya existe. No se sobreescribirá el comprobante.");
        var liquidacion = plan.Liquidacion;
        decimal Red(decimal x) => decimal.Round(x, 2, MidpointRounding.ToEven);
        var fiscal = CargaComprobantesDesgloseFiscal.Crear(liquidacion);
        var neto = fiscal.Neto;
        var total = fiscal.Total;
        var iva = fiscal.Iva;
        // Otros conceptos (V_MV_CPTE_OBSERV) se separan de artículos en cabecera y asiento.
        var idsConcepto = plan.Origen.Lineas.Where(x => x.EsConcepto).Select(x => x.Id).ToHashSet();
        var netoOtros = idsConcepto.Count == 0 ? 0 : liquidacion.Lineas.All(x => idsConcepto.Contains(x.LineaId))
            ? neto : Red(liquidacion.Lineas.Where(x => idsConcepto.Contains(x.LineaId)).Sum(x => x.Neto));
        var netoInsumos = neto - netoOtros;
        var slots = fiscal.Alicuotas.Concat(Enumerable.Range(0,3).Select(_ => new CargaComprobantesLiquidacionIva())).Take(3).ToArray();
        var solicitudJson = await cn.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT Solicitud FROM dbo.ALFACORE_VENTAS_HOMO_PRUEBA WHERE Operacion=@Operacion;",
            new { Operacion = operacion }, tx, cancellationToken: ct));
        var solicitud = solicitudJson is null ? null : System.Text.Json.JsonSerializer.Deserialize<ArcaCaeSolicitudDto>(solicitudJson);
        // Manual con CAE de la web de ARCA: tipo y número de documento del cliente para el registro electrónico.
        (int DocTipo, string DocNro)? docManual = null;
        if (plan.Manual && !string.IsNullOrWhiteSpace(cae))
        {
            var cliente = await cn.QuerySingleOrDefaultAsync<(string? Descripcion, string? Numero)>(new CommandDefinition($"""
                SELECT ISNULL(doc.DESCRIPCION,'') Descripcion,LTRIM(RTRIM(c.NUMERO_DOCUMENTO)) Numero
                FROM {CargaComprobantesReceptor.Fuente(plan.Origen.SucursalCuenta)} c
                LEFT JOIN dbo.TA_TIPODOCUMENTO doc ON LTRIM(RTRIM(doc.CODIGO))=LTRIM(RTRIM(c.DOCUMENTO_TIPO))
                WHERE LTRIM(RTRIM(c.CODIGO))=@Cuenta;
                """, new { Cuenta = plan.Origen.Cuenta.Trim() }, tx, cancellationToken: ct));
            docManual = ArcaCodigosAfip.ResolverDocumento(cliente.Descripcion, cliente.Numero);
        }
        var p = new DynamicParameters(new
        {
            Id = plan.OrigenId, Comprobante = comprobante, Sucursal = sucursal, Numero = nro, plan.Letra,
            // En movimientos, CUENTA se guarda sin relleno, igual que en Alfa Gestión.
            Fecha = plan.Fecha, plan.Vencimiento, Cuenta = plan.Origen.Cuenta.Trim(),
            CondicionIva = CodigoPk.Format(plan.CondicionIva, 4), CondicionVenta = CodigoPk.Format(plan.CondicionVenta, 4),
            Motivo = CodigoPk.Format(plan.Motivo, 4), Unidad = CodigoPk.Format(plan.UnidadNegocio, 4),
            Usuario = CodigoPk.Format(plan.Usuario, 50), Caja = plan.Caja.Length == 0 ? null : CodigoPk.Format(plan.Caja, 4),
            Tc = plan.Tc.Trim(), TipoDestino = plan.Tc.Trim(), TcCont = plan.TcContable.Trim(),
            Subdiario = CodigoPk.Format(plan.Subdiario, 4), Periodo = plan.Periodo,
            Mes = plan.Fecha.Month, Moneda = CodigoPk.Format("1", 4), Neto = neto, Iva = iva, Total = total,
            NetoGravado = fiscal.NetoGravado, NetoNoGravado = fiscal.Exento,
            NetoLibroNoGravado = plan.ArtExentoANoGrav ? 0 : fiscal.Exento,
            // V_mv_vta: los impuestos internos van al libro en LIVA_EXENTO.
            ExentoLibro = (plan.ArtExentoANoGrav ? fiscal.Exento : 0) + fiscal.Internos, Internos = fiscal.Internos,
            Alicuota = slots[0].Alicuota, Iva1 = slots[0].Iva,
            Alicuota2 = slots[1].Alicuota, Iva2 = slots[1].Iva, Alicuota3 = slots[2].Alicuota, Iva3 = slots[2].Iva, Cae = plan.EsElectronico && (!plan.Manual || !string.IsNullOrWhiteSpace(cae)) ? cae : null,
            VtoCae = plan.EsElectronico && (!plan.Manual || !string.IsNullOrWhiteSpace(cae)) ? (DateTime?)vencimientoCae : null,
            TcOrigen = plan.Asociado is not null ? CargaComprobantesTipos.TcAsociado(plan.Tc) : plan.Directa is null && plan.Origenes is null ? plan.Origen.Tc.Trim() : null,
            CpteOrigen = plan.AsociadoComprobante ?? (plan.Directa is null && plan.Origenes is null ? plan.Origen.Comprobante : null),
            MotivoStock = CodigoPk.Format(plan.MotivoStock, 4), Operacion = operacion.ToString(),
            TipoAfip = plan.TipoAfipGrabar, Punto = plan.PuntoVenta, NumeroFiscal = numero,
            SignoStock = plan.SignoStock == 0 ? -1 : plan.SignoStock, AfectaIva = plan.EsElectronico,
            // V_MV_CPTE_ELECTRONICOS (CAE, QR): con ARCA siempre; en manuales solo si se informó el CAE emitido en la web de ARCA.
            RegistraElectronico = plan.UsaArca || (plan.Manual && !string.IsNullOrWhiteSpace(cae)),
            SignoLibro = plan.SentidoContable == "H" ? -1 : 1,
            ExentoCabecera = plan.Origen.ExentoIvaArticulos || (CargaComprobantesTipos.EsProforma(plan.Tc) && liquidacion.Iva == 0),
            DocTipo = solicitud?.DocTipo ?? docManual?.DocTipo, DocNro = solicitud?.DocNro ?? docManual?.DocNro
        });
        // FECHAESTINICIO = fecha de entrega o, si no se informa, la del comprobante (V_mv_vta): por ella filtra el reparto.
        p.Add("FechaInicio", plan.Directa?.FechaEntrega?.Date ?? plan.Fecha);
        p.Add("NetoInsumos", netoInsumos);
        p.Add("NetoOtros", netoOtros);
        p.Add("ClaseDirecta", plan.ClasePrecio);
        p.Add("ObservacionesDirecta", plan.Origen.Observaciones);
        p.Add("VendedorDirecta", string.IsNullOrWhiteSpace(plan.Directa?.Vendedor) ? null : plan.Directa.Vendedor.Trim());
        p.Add("DepositoDirecta", CodigoPk.Format(plan.Origen.Deposito, 4));
        p.Add("ListaDirecta", string.IsNullOrWhiteSpace(plan.Origen.Lista) ? null : CodigoPk.Format(plan.Origen.Lista, 4));
        // Con sucursal del cliente, razón social, domicilio, documento y vendedor salen de la sucursal (V_mv_vta).
        var sucursalCuenta = plan.Directa?.SucursalCuenta ?? 0;
        p.Add("SucursalCuenta", sucursalCuenta);
        var fuenteCabecera = plan.Directa is null
            ? "dbo.V_MV_CPTE c JOIN dbo.VT_CLIENTES cl ON LTRIM(RTRIM(cl.CODIGO))=LTRIM(RTRIM(c.CUENTA)) WHERE c.ID=@Id"
            : $"""
              {CargaComprobantesReceptor.Fuente(sucursalCuenta)} cl CROSS APPLY
                (SELECT @ClaseDirecta CLASEPRECIO,@ObservacionesDirecta OBSERVACIONES,
                  COALESCE((SELECT TOP (1) v.IdVendedor FROM dbo.V_TA_VENDEDORES v WHERE LTRIM(RTRIM(v.IdVendedor))=@VendedorDirecta),cl.IdVendedor) IdVendedor,
                  @DepositoDirecta IdDeposito,@ListaDirecta IdLista,@SucursalCuenta SucursalCuenta) c
              WHERE LTRIM(RTRIM(cl.CODIGO))=LTRIM(RTRIM(@Cuenta))
              """;
        var id = await cn.ExecuteScalarAsync<int>(new CommandDefinition($"""
            DECLARE @Insertado TABLE(ID int);
            INSERT INTO dbo.V_MV_CPTE
            (TC,IDCOMPROBANTE,IDCOMPLEMENTO,FECHA,FECHAESTFIN,FECHAESTINICIO,CUENTA,NOMBRE,DOMICILIO,TELEFONO,LOCALIDAD,IDPROVINCIA,CODIGOPOSTAL,
             DOCUMENTOTIPO,DOCUMENTONUMERO,CONDICIONIVA,IDCOND_CPRA_VTA,CLASEPRECIO,OBSERVACIONES,
             TCORIGEN,COMPROBANTEORIGEN,COMPLEMENTOORIGEN,IMPORTE,IMPORTE_S_IVA,IDMOTIVOCPRAVTA,IdVendedor,
             ImporteInsumos,ImporteServicios,ImporteOtrosConceptos,ImporteIva,NetoGravado,NetoNoGravado,IdDeposito,
             IdMotivoStock,IdLista,AlicIva,ImporteIva2,AlicIva2,ImpIva3,AlicIva3,Moneda,Cotizacion,SucursalCuenta,SUCURSAL,NUMERO,LETRA,UNEGOCIO,Usuario,
             UNEGOCIO_DESTINO,FechaHora_Grabacion,CodCpteAfip,Recepcion,ExentoIVAArticulos,ImporteImpuestosInternos)
            OUTPUT inserted.ID INTO @Insertado
            SELECT @Tc,@Comprobante,0,@Fecha,@Vencimiento,@FechaInicio,@Cuenta,cl.RAZON_SOCIAL,
                LEFT(LTRIM(RTRIM(ISNULL(cl.CALLE,'')))+' '+LTRIM(RTRIM(ISNULL(cl.NUMERO,''))),50),
                -- Códigos de provincia con relleno legacy de 4 (FK a TA_ESTADOS): hay clientes grabados como '16'.
                cl.TELEFONO,cl.LOCALIDAD,NULLIF(RIGHT(SPACE(4)+LTRIM(RTRIM(ISNULL(cl.PROVINCIA,''))),4),SPACE(4)),cl.CPOSTAL,
                NULLIF(RIGHT(SPACE(4)+LTRIM(RTRIM(ISNULL(cl.DOCUMENTO_TIPO,''))),4),SPACE(4)),LEFT(cl.NUMERO_DOCUMENTO,13),
                @CondicionIva,@CondicionVenta,c.CLASEPRECIO,c.OBSERVACIONES,
                @TcOrigen,@CpteOrigen,0,@Total,@Neto,@Motivo,c.IdVendedor,@NetoInsumos,0,@NetoOtros,@Iva1,@NetoGravado,@NetoNoGravado,c.IdDeposito,
                @MotivoStock,c.IdLista,@Alicuota,@Iva2,@Alicuota2,@Iva3,@Alicuota3,@Moneda,1,ISNULL(c.SucursalCuenta,0),@Sucursal,@Numero,@Letra,
                @Unidad,@Usuario,@Unidad,GETDATE(),CONVERT(nvarchar(4),@TipoAfip),-999,@ExentoCabecera,@Internos
            FROM {fuenteCabecera};
            SELECT ID FROM @Insertado;
            """, p, tx, cancellationToken: ct));
        if (plan.EnReparto)
        {
            // Reparto/acopio: IdReparto = -1 deja la mercadería pendiente de entrega (V_mv_vta); solo si la base tiene la columna.
            await cn.ExecuteAsync(new CommandDefinition("""
                IF COL_LENGTH('dbo.V_MV_CPTE','IdReparto') IS NOT NULL
                    EXEC sp_executesql N'UPDATE dbo.V_MV_CPTE SET IdReparto=-1 WHERE ID=@Id', N'@Id int', @Id=@Id;
                """, new { Id = id }, tx, cancellationToken: ct));
        }
        if (plan.Directa is { } entrega && (!string.IsNullOrWhiteSpace(entrega.LugarEntrega) || entrega.FechaEntrega.HasValue))
        {
            // Lugar de entrega como V_mv_vta (FrmDatosReparto): 100 caracteres en TRANSPORTE_NOMBRE y 100 en TRANSPORTE_DOMICILIO.
            var lugar = (entrega.LugarEntrega ?? "").Replace("'", " ").Trim();
            if (lugar.Length > 0)
                await cn.ExecuteAsync(new CommandDefinition("""
                    IF COL_LENGTH('dbo.V_MV_CPTE','TRANSPORTE_NOMBRE') IS NOT NULL AND COL_LENGTH('dbo.V_MV_CPTE','TRANSPORTE_DOMICILIO') IS NOT NULL
                        EXEC sp_executesql N'UPDATE dbo.V_MV_CPTE SET TRANSPORTE_NOMBRE=@N,TRANSPORTE_DOMICILIO=@D WHERE ID=@Id',
                            N'@N nvarchar(100),@D nvarchar(100),@Id int', @N=@Nombre, @D=@Domicilio, @Id=@Id;
                    """, new { Id = id, Nombre = lugar.Length > 100 ? lugar[..100] : lugar,
                        Domicilio = lugar.Length > 100 ? lugar[100..Math.Min(lugar.Length, 200)] : "" }, tx, cancellationToken: ct));
            if (entrega.FechaEntrega.HasValue)
                await cn.ExecuteAsync(new CommandDefinition("""
                    IF COL_LENGTH('dbo.V_MV_CPTE','FechaEntrega') IS NOT NULL
                        EXEC sp_executesql N'UPDATE dbo.V_MV_CPTE SET FechaEntrega=@F WHERE ID=@Id', N'@F datetime,@Id int', @F=@Fecha, @Id=@Id;
                    """, new { Id = id, Fecha = entrega.FechaEntrega.Value.Date }, tx, cancellationToken: ct));
        }
        // AuxCoeficiente es un coeficiente en el detalle comercial (VB6 12431), no la cantidad base de stock.
        var secuencia = 0;
        // Misma escritura de detalle/stock: solo difiere la fuente de los datos de entrada.
        var fuenteDetalle = plan.Directa is null ? "dbo.V_MV_CPTEINSUMOS i WHERE i.ID=@Linea" : """
            (SELECT a.ID,a.IDARTICULO,a.DESCRIPCION,COALESCE(@UnidadDirecta,a.IDUNIDAD) IDUNIDAD,a.IDUNIDAD IDUNIDADBASE,@FactorDirecta CANTIDADUD,@EquivalenciaReferencia EQUIV_UDBASE,
                COALESCE(@CostoReferencia,a.COSTO) COSTO,
                @PrecioDirecta IMPORTE,@NetoDirecta IMPORTE_S_IVA,@ListaDirecta IdLista,@ClaseDirecta CLASEPRECIO,
                @DescuentoDirecta PorcDto,@DepositoDirecta IdDeposito,@CantidadReferencia CANTIDAD,@BultosReferencia CANT_BL,
                @KilosReferencia CANT_KG,@MetrosCubicosReferencia CANT_M3
             FROM dbo.V_MA_ARTICULOS a WHERE LTRIM(RTRIM(a.IDARTICULO))=@ArticuloDirecta) i
            """;
        foreach (var linea in liquidacion.Lineas)
        {
            var original = plan.Origen.Lineas.Single(x => x.Id == linea.LineaId);
            if (original.EsConcepto)
            {
                // Igual que V_mv_vta (grilla "Otros"): TIPO_OBS 'OC', importe con y sin IVA, sin stock ni aplicación.
                p.Add("Secuencia", ++secuencia); p.Add("Observacion", original.Descripcion);
                p.Add("ImporteObs", plan.Letra == "C" ? linea.Total : decimal.Round(original.PrecioSinIva + (linea.Exento ? 0 : linea.Iva), 4, MidpointRounding.ToEven));
                p.Add("ImporteObsSinIva", plan.Letra == "C" ? linea.Total : original.PrecioSinIva);
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.V_MV_CPTE_OBSERV(TC,IDCOMPROBANTE,IDCOMPLEMENTO,TIPO_OBS,OBSERVACION,IMPORTE,IMPORTE_S_IVA,Transmision,Recepcion,SECUENCIA)
                    VALUES(@Tc,@Comprobante,0,'OC',@Observacion,@ImporteObs,@ImporteObsSinIva,0,0,@Secuencia);
                    """, p, tx, cancellationToken: ct));
                continue;
            }
            var parteOrigen = plan.Directa is null ? plan.Partes.Single(x => x.Origen.Lineas.Any(l => l.Id == linea.LineaId)) : null;
            p.Add("TcOrigenLinea", parteOrigen is null ? plan.Asociado is null ? null : CargaComprobantesTipos.TcAsociado(plan.Tc) : parteOrigen.Origen.Tc.Trim());
            p.Add("CpteOrigenLinea", parteOrigen?.Origen.Comprobante ?? plan.AsociadoComprobante);
            p.Add("Linea", linea.LineaId); p.Add("Secuencia", ++secuencia); p.Add("Cantidad", linea.Cantidad);
            var importeLinea = CargaComprobantesTipos.EsProforma(plan.Tc) && linea.Iva == 0 ? original.PrecioSinIva : original.Precio;
            // Como V_mv_vta: TOTAL = IMPORTE (precio final, con internos) x cantidad; ImporteDto = TOTAL x Dto%;
            // TotalFinal = TOTAL - ImporteDto a centavos; PrecioOld = precio neto de lista antes de editarlo.
            var totalBruto = decimal.Round(importeLinea * linea.Cantidad, 4, MidpointRounding.ToEven);
            var importeDto = decimal.Round(totalBruto * original.Descuento / 100, 4, MidpointRounding.ToEven);
            p.Add("TotalLinea", original.EsConcepto ? linea.Total : totalBruto); p.Add("NetoLinea", linea.Neto);
            p.Add("TotalFinalLinea", Red(totalBruto - importeDto));
            p.Add("DtoUnitario", importeDto);
            p.Add("PrecioOld", Red(original.PrecioReferenciaNeto ?? original.PrecioSinIva));
            p.Add("InternoUnitario", original.ImpuestoInternoUnitario);
            p.Add("ArticuloDirecta", original.Articulo);
            // Unidad de venta distinta de la base (V_mv_vta): IDUNIDAD = la elegida, CANTIDADUD = su coeficiente a la base.
            p.Add("UnidadDirecta", original.UnidadBase is null ? null : original.Unidad.Trim(), System.Data.DbType.String);
            p.Add("FactorDirecta", original.FactorUnidad == 0 ? 1m : original.FactorUnidad);
            p.Add("PrecioDirecta", importeLinea);
            p.Add("NetoDirecta", original.PrecioSinIva); p.Add("DescuentoDirecta", original.Descuento);
            p.Add("ExentoLinea", linea.Exento); p.Add("AlicuotaLinea", linea.Alicuota);
            p.Add("CantidadReferencia", original.CantidadReferencia);
            p.Add("EquivalenciaReferencia", original.EquivalenciaReferencia == 0 ? 1 : original.EquivalenciaReferencia);
            p.Add("CostoReferencia", original.CostoReferencia, System.Data.DbType.Decimal);
            p.Add("BultosReferencia", original.BultosReferencia); p.Add("KilosReferencia", original.KilosReferencia);
            p.Add("MetrosCubicosReferencia", original.MetrosCubicosReferencia);
            p.Add("ReferenciaOrigenId", original.ReferenciaOrigenId == 0 ? (int?)null : original.ReferenciaOrigenId);
            var detalleId = await cn.ExecuteScalarAsync<int>(new CommandDefinition($"""
                DECLARE @DetalleInsertado TABLE(ID int);
                INSERT INTO dbo.V_MV_CPTEINSUMOS
                (TC,IDCOMPROBANTE,IDCOMPLEMENTO,SECUENCIA,IDARTICULO,DESCRIPCION,IDUNIDAD,IDUNIDADBASE,CANTIDAD,CANTIDADUD,
                 EQUIV_UDBASE,COSTO,IMPORTE,IMPORTE_S_IVA,IMPUESTOS,TOTAL,TotalFinal,EXENTO,IdLista,CLASEPRECIO,
                 TipoLista,PorcDto,ImporteDto,AlicIVA,IDCAJA,IdDeposito,CANTIDAD_ORIGEN,Recepcion,
                 CANTIDADPREPARADA,CANTIDADPREPARADAUD,CANTIDADAFACTURAR,CANTIDADAFACTURARUD,CANT_BL,CANT_KG,CANT_M3,PrecioOld)
                OUTPUT inserted.ID INTO @DetalleInsertado
                SELECT @Tc,@Comprobante,0,@Secuencia,i.IDARTICULO,i.DESCRIPCION,i.IDUNIDAD,i.IDUNIDADBASE,@Cantidad,i.CANTIDADUD,
                    i.EQUIV_UDBASE,i.COSTO,@PrecioDirecta,@NetoDirecta,@InternoUnitario,@TotalLinea,@TotalFinalLinea,@ExentoLinea,i.IdLista,i.CLASEPRECIO,
                    'V',@DescuentoDirecta,@DtoUnitario,@AlicuotaLinea,@Caja,i.IdDeposito,
                    i.CANTIDAD,-999,0,0,0,0,COALESCE(i.CANT_BL*@Cantidad/NULLIF(i.CANTIDAD,0),0),
                    COALESCE(i.CANT_KG*@Cantidad/NULLIF(i.CANTIDAD,0),0),COALESCE(i.CANT_M3*@Cantidad/NULLIF(i.CANTIDAD,0),0),@PrecioOld
                FROM {fuenteDetalle};
                SELECT ID FROM @DetalleInsertado;
                """, p, tx, cancellationToken: ct));
            if(plan.Origenes is not null)
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT dbo.ALFACORE_VENTAS_CARGA_ORIGEN_LINEA(DetalleDestinoId,OrigenId,DetalleOrigenId)
                    VALUES(@DetalleDestinoId,@OrigenId,@DetalleOrigenId);
                    """,new { DetalleDestinoId=detalleId,OrigenId=parteOrigen!.OrigenId,DetalleOrigenId=linea.LineaId },tx,cancellationToken:ct));
            if (plan.DescargaStock)
                await cn.ExecuteAsync(new CommandDefinition($"""
                    INSERT INTO dbo.V_MV_STOCK
                    (TC,IDCOMPROBANTE,IDCOMPLEMENTO,SECUENCIA,FECHA,IDArticulo,Descripcion,IDUnidad,IdUnidadBase,
                     Cantidad,CantidadUD,EQUIV_UDBASE,Costo,PrecioVenta,IMPORTE_S_IVA,IVARI,IVARNI,IMPUESTOS,
                     IdLista,ClasePrecio,CuentaProveedor,IdDeposito,IdMotivoStock,UNEGOCIO,TC_Origen,
                     IdComprobante_Origen,IdComplemento_Origen,Id_Origen,ArtMoneda,ArtCotizacion,IDCAJA,DtoItem,CANT_BL,CANT_KG,CANT_M3)
                    SELECT @Tc,@Comprobante,0,@Secuencia,@Fecha,i.IDARTICULO,i.DESCRIPCION,{(plan.Directa is null ? "i.IDUNIDAD" : "i.IDUNIDADBASE")},i.IDUNIDADBASE,
                        @SignoStock*@Cantidad*@FactorDirecta,@SignoStock*@Cantidad*@FactorDirecta,1,i.COSTO,@PrecioDirecta,@NetoDirecta,@AlicuotaLinea,0,0,i.IdLista,i.CLASEPRECIO,
                        @Cuenta,i.IdDeposito,@MotivoStock,@Unidad,@TcOrigenLinea,@CpteOrigenLinea,0,{(plan.Directa is null ? "i.ID" : "@ReferenciaOrigenId")},@Moneda,1,@Caja,@DescuentoDirecta,
                        COALESCE(i.CANT_BL*@Cantidad/NULLIF(i.CANTIDAD,0),0),COALESCE(i.CANT_KG*@Cantidad/NULLIF(i.CANTIDAD,0),0),
                        COALESCE(i.CANT_M3*@Cantidad/NULLIF(i.CANTIDAD,0),0)
                    FROM {fuenteDetalle};
                    """, p, tx, cancellationToken: ct));
        }
        // Como ActualizaStock del legacy: los insumos de las fórmulas bajan en un PE (solo con STOCK_INSUMOS_CARGA_VENTAS = SI).
        if (plan.DescargaStock)
            await new StockComprobanteService().RegistrarInsumosCargaAsync(cn, tx, StockComprobanteReglas.CircuitoVentas, plan.Tc, comprobante, ct);
        await cn.ExecuteAsync(new CommandDefinition("""
            UPDATE dbo.V_MV_CPTE SET BL=(SELECT SUM(CANT_BL) FROM dbo.V_MV_CPTEINSUMOS WHERE TC=@Tc AND IDCOMPROBANTE=@Comprobante),
                KG=(SELECT SUM(CANT_KG) FROM dbo.V_MV_CPTEINSUMOS WHERE TC=@Tc AND IDCOMPROBANTE=@Comprobante),
                M3=(SELECT SUM(CANT_M3) FROM dbo.V_MV_CPTEINSUMOS WHERE TC=@Tc AND IDCOMPROBANTE=@Comprobante) WHERE ID=@FacturaId;
            """, Agregar(p, "FacturaId", id), tx, cancellationToken: ct));
        if (plan.Directa is null)
            foreach (var parte in plan.Partes)
                await actualizador.ActualizarAsync(cn, tx, parte.Origen, parte.Cantidades, ct);
        // Numeración de asiento serializada dentro del ejercicio/mes/subdiario.
        // PR/NP/RM (y proformas con UsaFacturaProformaSinRegistracion) no generan asiento.
        int? numeroAsiento = null;
        if (plan.GeneraAsiento)
        {
            var asiento = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                SELECT ISNULL(MAX([NUMERO ASIENTO]),0)+1 FROM dbo.MV_ASIENTOS WITH(UPDLOCK,HOLDLOCK)
                WHERE PERIODO=@Periodo AND MES_OPERATIVO=@Mes AND TIPO_REG=@Subdiario;
                """, p, tx, cancellationToken: ct));
            p.Add("Asiento", asiento);
            var asientoSec = 0;
            var debeCliente = plan.SentidoContable != "H";
            foreach (var renglon in new[] { (plan.CuentaCliente, debeCliente ? "D" : "H", total),
                (plan.CuentaIva, debeCliente ? "H" : "D", iva), (plan.CuentaVentas, debeCliente ? "H" : "D", netoInsumos),
                (plan.CuentaOtros ?? plan.CuentaVentas, debeCliente ? "H" : "D", netoOtros),
                (plan.CuentaInternos ?? "", debeCliente ? "H" : "D", fiscal.Internos) }.Where(x => x.Item3 != 0))
            {
                p.Add("CuentaAsiento", renglon.Item1.Trim());
                p.Add("Dh", renglon.Item2); p.Add("ImpAsiento", renglon.Item3); p.Add("SecAsiento", ++asientoSec);
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.MV_ASIENTOS
                    (CUENTA,SECUENCIA,MES_OPERATIVO,[NUMERO ASIENTO],FECHA,FechaSubdiario,DETALLE,TC,SUCURSAL,NUMERO,LETRA,
                     [DEBE-HABER],IMPORTE,MONEDA,COTIZACION,PERIODO,CABIMPORTE,VENCIMIENTO,TIPO_REG,USUARIO_LOGEADO,UNEGOCIO,
                     IdCajas,IdVendedor,IDMOTIVO,Tc_Origen,Cpte_Origen,CABCUENTA,CABNOMBRE,CABCUIT,CABCONDIVA,
                     LIVA_TIPO,LIVA_ImpNetoGrav,LIVA_ImpNetoNGrav,LIVA_EXENTO,LIVA_AlicIVA,LIVA_ImpIVA,LIVA_AlicIva2,LIVA_ImpIva2,LIVA_AlicIVA3,LIVA_ImpIVA3,LIVA_TOTAL,NroCAI,FhVtoCAI,FechaHora_Grabacion)
                    SELECT @CuentaAsiento,@SecAsiento,@Mes,@Asiento,@Fecha,@Fecha,LEFT(c.NOMBRE,200),@TcCont,@Sucursal,@Numero,@Letra,
                        @Dh,@ImpAsiento,@Moneda,1,@Periodo,@Total,@Vencimiento,@Subdiario,@Usuario,@Unidad,@Caja,c.IdVendedor,@Motivo,
                        @TcOrigen,@CpteOrigen,CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN c.CUENTA END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN c.NOMBRE END,CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN c.DOCUMENTONUMERO END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @CondicionIva END,CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN 'Ventas' END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@NetoGravado END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@NetoLibroNoGravado END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@ExentoLibro END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @Alicuota END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@Iva1 END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @Alicuota2 END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@Iva2 END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @Alicuota3 END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@Iva3 END,
                        CASE WHEN @SecAsiento=1 AND @AfectaIva=1 THEN @SignoLibro*@Total END,@Cae,@VtoCae,GETDATE()
                    FROM dbo.V_MV_CPTE c WHERE c.ID=@FacturaId;
                    """, Agregar(p, "FacturaId", id), tx, cancellationToken: ct));
            }
            var balance = await cn.ExecuteScalarAsync<decimal>(new CommandDefinition("""
                SELECT SUM(CASE WHEN [DEBE-HABER]='D' THEN IMPORTE ELSE -IMPORTE END) FROM dbo.MV_ASIENTOS
                WHERE PERIODO=@Periodo AND MES_OPERATIVO=@Mes AND TIPO_REG=@Subdiario AND [NUMERO ASIENTO]=@Asiento;
                """, p, tx, cancellationToken: ct));
            if (balance != 0) throw new CargaComprobantesReglaException("El asiento no balancea; se revierte toda la grabación.");
            numeroAsiento = asiento;
        }
        if (plan.Directa?.FacturacionAutomaticaCuenta is { Length: > 0 } cuentaAutomatica)
        {
            // Mismo efecto que V_mv_vta en v_FacturacionAutomatica: fecha de la última factura automática
            // y una cuota más en los conceptos en cuotas que se facturaron (cuota pendiente). Solo la sucursal
            // facturada: cada sucursal es una factura aparte y no puede quedar marcada por la de otra.
            p.Add("CuentaAutomatica", cuentaAutomatica);
            await cn.ExecuteAsync(new CommandDefinition("""
                UPDATE dbo.MA_CUENTAS_AUTOCPTES SET FechaUltMov=@Fecha WHERE Cuenta=@CuentaAutomatica AND ISNULL(SucursalCuenta,0)=@SucursalCuenta;
                UPDATE dbo.MA_CUENTAS_AUTOCPTESDET SET NroUltimaCuota=ISNULL(NroUltimaCuota,1)+1
                WHERE Cuenta=@CuentaAutomatica AND ISNULL(SucursalCuenta,0)=@SucursalCuenta AND ISNULL(Cuotas,0)>0 AND ISNULL(NroUltimaCuota,0)<=Cuotas;
                """, p, tx, cancellationToken: ct));
        }
        if (plan.Origenes is not null)
        {
            var aplicado = 0m;
            for (var indice = 0; indice < plan.Partes.Count; indice++)
            {
                var parte = plan.Partes[indice];
                var ids = parte.Cantidades.Where(x => x.Cantidad > 0).Select(x => x.LineaId).ToHashSet();
                var importe = indice == plan.Partes.Count - 1 ? neto - aplicado : Red(liquidacion.Lineas.Where(x => ids.Contains(x.LineaId)).Sum(x => x.Neto));
                aplicado += importe;
                p.Add("TcAplicado", parte.Origen.Tc.Trim()); p.Add("CpteAplicado", parte.Origen.Comprobante); p.Add("ImporteAplicado", importe);
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.MV_APLICACION
                    (CUENTA,TC,SUCURSAL,NUMERO,LETRA,TCO_ORIGEN,SUCURSAL_ORIGEN,NUMERO_ORIGEN,LETRA_ORIGEN,IMPORTE,IDCOMPROBANTE,IDCOMPROBANTE_ORIGEN,IDCOMPLEMENTO_ORIGEN,UNEGOCIO)
                    VALUES(@Cuenta,@Tc,@Sucursal,@Numero,@Letra,@TcAplicado,LEFT(@CpteAplicado,4),SUBSTRING(@CpteAplicado,5,8),RIGHT(@CpteAplicado,1),@ImporteAplicado,@Comprobante,@CpteAplicado,0,@Unidad);
                    """,p,tx,cancellationToken:ct));
            }
        }
        await cn.ExecuteAsync(new CommandDefinition("""
            IF @TcOrigen IS NOT NULL
            INSERT INTO dbo.MV_APLICACION
            (CUENTA,TC,SUCURSAL,NUMERO,LETRA,TCO_ORIGEN,SUCURSAL_ORIGEN,NUMERO_ORIGEN,LETRA_ORIGEN,
             IMPORTE,IDCOMPROBANTE,IDCOMPROBANTE_ORIGEN,IDCOMPLEMENTO_ORIGEN,UNEGOCIO)
            VALUES(@Cuenta,@Tc,@Sucursal,@Numero,@Letra,@TcOrigen,LEFT(@CpteOrigen,4),SUBSTRING(@CpteOrigen,5,8),RIGHT(@CpteOrigen,1),
                CASE WHEN @TipoDestino IN ('NC','ND','NCFP') THEN @Total ELSE @Neto END,@Comprobante,@CpteOrigen,0,@Unidad);
            IF @RegistraElectronico=1
            INSERT INTO dbo.V_MV_CPTE_ELECTRONICOS
            (IdRequerimiento,CantReg,Presta_Serv,TC,IdComprobante,Tipo_Doc,Nro_Doc,Tipo_Cpte,Punto_Vta,Cpte_Desde,Cpte_Hasta,
             Imp_Total,Imp_NoGrav,Imp_NetoGrav,Imp_ImpuestoLiquidado,Imp_Impuestos_Rni,Imp_OPExentas,Fecha_Cpte,Resultado,CAE,VtoCAE,Archivado)
            VALUES(@Operacion,1,0,@Tc,@Comprobante,@DocTipo,@DocNro,@TipoAfip,@Punto,@Numero,@Numero,@Total,0,@NetoGravado,@Iva,@Internos,@NetoNoGravado,@Fecha,'A',@Cae,@VtoCae,0);
            """, p, tx, cancellationToken: ct));
        // Venta de contado: cobranza (CBCT/CBFP), su asiento y la aplicación, en la misma transacción.
        var cobranza = plan.Cobranza is { Count: > 0 }
            ? await CargaComprobantesCobranzaContado.GrabarAsync(cn, tx, plan, id, comprobante, total, ct) : null;
        // ARCA determina el número; GrabaUltimoCpte legacy conserva el siguiente (número + 1).
        // Columna de la letra del comprobante (whitelist validada en el plan).
        if (!CargaComprobantesTipos.LetraConNumeracion(plan.Letra))
            throw new CargaComprobantesReglaException($"La letra {plan.Letra} no tiene numeración en la tabla de comprobantes.");
        var columnaNumero = plan.Letra + "_ULTIMO_NRO";
        await cn.ExecuteAsync(new CommandDefinition($"""
            UPDATE dbo.V_TA_CPTE SET {columnaNumero}=CASE WHEN ISNULL({columnaNumero},0)<@NumeroFiscal+1 THEN @NumeroFiscal+1 ELSE {columnaNumero} END
            WHERE LTRIM(RTRIM(CODIGO))=@TipoDestino AND Talonario=@Talonario;
            """, Agregar(p, "Talonario", plan.Talonario), tx, cancellationToken: ct));
        // Historial de acciones del comprobante (V_MV_CpteAcciones), como V_mv_vta al grabar: el alta con usuario,
        // asiento y cuenta. En la misma transacción: la vista previa (que revierte) no deja rastro.
        if (edicion is not null) await CargaComprobantesEdicion.RepuntearAsync(cn, tx, edicion.Id, id, ct);
        await ComprobanteAcciones.RegistrarAsync(cn, tx, plan.Tc, comprobante, edicion is null ? ComprobanteAcciones.Alta : ComprobanteAcciones.Modificacion, plan.Usuario,
            plan.Directa?.FacturacionAutomaticaCuenta is { Length: > 0 } ? "AlfaCore · Facturación automática" : "AlfaCore · Carga de comprobantes", ct,
            comentario: edicion is null ? "Alta desde AlfaCore" : "Modificado desde AlfaCore", asiento: numeroAsiento,
            periodo: string.IsNullOrWhiteSpace(plan.Periodo) ? null : plan.Periodo.Trim(),
            tipoReg: string.IsNullOrWhiteSpace(plan.Subdiario) ? null : plan.Subdiario, fecha: plan.Fecha, cuenta: plan.Origen.Cuenta.Trim());
        return new() { Operacion = operacion, OrigenId = plan.OrigenId, Borrador = plan.Directa?.Borrador, UnidadNegocio = plan.UnidadNegocio,
            Tc = plan.Tc, FacturaAsociadaId = plan.Directa?.FacturaAsociadaId,
            Estado = "GRABADA", FacturaId = id, Comprobante = comprobante, NumeroAsiento = numeroAsiento, Cobranza = cobranza,
            Cae = plan.EsElectronico && (!plan.Manual || !string.IsNullOrWhiteSpace(cae)) ? cae : null,
            Vencimiento = plan.EsElectronico && (!plan.Manual || !string.IsNullOrWhiteSpace(cae)) ? vencimientoCae : null };
    }

    private static DynamicParameters Agregar(DynamicParameters p, string key, object value) { p.Add(key, value); return p; }
}
