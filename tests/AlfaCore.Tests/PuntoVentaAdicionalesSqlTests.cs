using System.Reflection;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AlfaCore.Tests;

[Collection("CargaComprobantes SQL")]
public sealed class PuntoVentaAdicionalesSqlTests
{
    [PuntoVentaAdicionalesSqlFact]
    public async Task ConfiguracionPermiteAsignarEditarYDetectaCambiosConcurrentes()
    {
        var cadena = Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL")!;
        var basePruebas = Environment.GetEnvironmentVariable("ALFACORE_POS_ADICIONALES_TEST_DB")!;
        Assert.Equal(basePruebas, new SqlConnectionStringBuilder(cadena).InitialCatalog, ignoreCase: true);
        await using var cn = new SqlConnection(cadena);
        await cn.OpenAsync();
        Assert.Equal(basePruebas, cn.Database, ignoreCase: true);

        var marca = "Ensayo adicionales " + Guid.NewGuid().ToString("N");
        var sesion = new PlanCuentasAbmSqlTests.Sesion(cadena);
        var usuario = DispatchProxy.Create<IAppUserSessionService, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)usuario).Handler = (metodo, _) => metodo.Name switch
        {
            "get_IsAuthenticated" or nameof(IAppUserSessionService.IsAuthorizedForSession) => true,
            "get_CurrentUser" => new AppUserSessionInfo { UserName = marca, SuperAdmin = true },
            nameof(IAppUserSessionService.GetCurrentUserName) => marca,
            _ => throw new NotSupportedException(metodo.Name)
        };
        var eventos = new PlanCuentasAbmSqlTests.Eventos();
        var servicio = new ConfiguracionAdicionalesService(sesion, usuario, eventos);
        var codigo = await cn.QueryFirstAsync<string>("SELECT TOP (1) LTRIM(RTRIM(IDARTICULO)) FROM dbo.V_MA_ARTICULOS ORDER BY IDARTICULO;");
        var id = 0;
        try
        {
            var sinPermiso = new ConfiguracionAdicionalesService(sesion, new PlanCuentasAbmSqlTests.Usuario(marca), eventos);
            Assert.False((await sinPermiso.EstadoAsync()).PuedeEditar);
            var articulo = (await servicio.BuscarArticulosAsync(codigo)).First(a => a.Codigo == codigo);
            articulo.Orden = 4;
            var nuevo = new GrupoAdicionalConfiguracion
            {
                Nombre = marca,
                Minimo = 1,
                Opciones = [new() { Descripcion = "Opción de ensayo", Precio = 500m, Predeterminado = true }],
                Articulos = [articulo]
            };
            await Assert.ThrowsAnyAsync<InvalidOperationException>(() => sinPermiso.GuardarGrupoAsync(nuevo));
            id = await servicio.GuardarGrupoAsync(nuevo);
            var primero = await servicio.ObtenerAsync(id);
            var anterior = await servicio.ObtenerAsync(id);
            Assert.Equal(4, Assert.Single(primero.Articulos).Orden);
            Assert.Equal(500m, Assert.Single(primero.Opciones).Precio);

            primero.Modo = "QUITAR";
            await servicio.GuardarGrupoAsync(primero);
            var actualizado = await servicio.ObtenerAsync(id);
            Assert.Equal("QUITAR", actualizado.Modo);
            Assert.Equal(0m, Assert.Single(actualizado.Opciones).Precio);
            Assert.False(Assert.Single(actualizado.Opciones).Predeterminado);
            var conflicto = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => servicio.GuardarGrupoAsync(anterior));
            Assert.Contains("Otro usuario cambió el grupo", conflicto.Message);

            var listado = await servicio.ListarAsync(marca, 1, 1, true);
            Assert.Equal(1, listado.Total);
            Assert.Equal(id, Assert.Single(listado.Items).Id);
        }
        finally
        {
            await cn.ExecuteAsync("""
                DELETE FROM dbo.POS_ARTICULO_OPC_GRUPO WHERE IDGRUPO=@Id;
                DELETE FROM dbo.POS_OPC_ITEM WHERE IDGRUPO=@Id;
                DELETE FROM dbo.POS_OPC_GRUPO WHERE ID=@Id AND NOMBRE=@Marca;
                """, new { Id = id, Marca = marca });
        }
    }

    [PuntoVentaAdicionalesSqlFact]
    public async Task DosLineasDelMismoArticuloConservanPrecioYOpcionesSeparadas()
    {
        var cadena = Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL")!;
        var basePruebas = Environment.GetEnvironmentVariable("ALFACORE_POS_ADICIONALES_TEST_DB")!;
        var conexion = new SqlConnectionStringBuilder(cadena);
        Assert.Equal(basePruebas, conexion.InitialCatalog, ignoreCase: true);

        await using var cn = new SqlConnection(conexion.ConnectionString);
        await cn.OpenAsync();
        Assert.Equal(basePruebas, cn.Database, ignoreCase: true);

        var hashSolicitud = System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray());
        using var resultado = await cn.QueryMultipleAsync(EnsayoSql, new { HashSolicitud = hashSolicitud });
        var lineas = (await resultado.ReadAsync<LineaEnsayo>()).ToArray();
        var reversion = await resultado.ReadSingleAsync<string>();

        Assert.Collection(lineas,
            linea => VerificarLinea(linea, 1, "Adicional A", "Primera combinación"),
            linea => VerificarLinea(linea, 2, "Adicional B", "Segunda combinación"));
        Assert.Equal("Reversión de filas confirmada", reversion);
    }

    [PuntoVentaAdicionalesSqlFact]
    public async Task SalonValidaYConservaDosCombinacionesEnLaComandaYElComprobante()
    {
        const string clave = "POS-ADICIONALES-HABILITADO";
        var cadena = Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL")!;
        var basePruebas = Environment.GetEnvironmentVariable("ALFACORE_POS_ADICIONALES_TEST_DB")!;
        Assert.Equal(basePruebas, new SqlConnectionStringBuilder(cadena).InitialCatalog, ignoreCase: true);

        await using var cn = new SqlConnection(cadena);
        await cn.OpenAsync();
        Assert.Equal(basePruebas, cn.Database, ignoreCase: true);
        var sesion = new PlanCuentasAbmSqlTests.Sesion(cadena);
        var eventos = new PlanCuentasAbmSqlTests.Eventos();
        var config = new ConfigurationBuilder().Build();
        var precios = DispatchProxy.Create<IPuntoVentaService, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)precios).Handler = (metodo, argumentos) =>
            metodo.Name == nameof(IPuntoVentaService.GetArticuloPorCodigoAsync)
                ? Task.FromResult<PuntoVentaArticleDto?>(new() { IdArticulo = (string)argumentos![0]!, PrecioUnitario = 8000m })
                : throw new NotSupportedException(metodo.Name);
        var salon = new PuntoVentaSalonService(config, sesion, eventos, precios, NullLogger<PuntoVentaSalonService>.Instance);
        var catalogo = new PuntoVentaAdicionalesService(config, sesion, eventos);
        var cocina = new PuntoVentaCocinaService(config, sesion, eventos, NullLogger<PuntoVentaCocinaService>.Instance);
        var arcaConfig = DispatchProxy.Create<IArcaConfigService, CargaComprobantesUiTests.EventOnlyProxy>();
        ((CargaComprobantesUiTests.EventOnlyProxy)(object)arcaConfig).Handler = (metodo, _) =>
            metodo.Name == nameof(IArcaConfigService.ResolveModoFalloCaeAsync)
                ? Task.FromResult(ArcaModoFalloCae.Estricto) : throw new NotSupportedException(metodo.Name);
        var ventas = new PuntoVentaService(config, sesion, new PlanCuentasAbmSqlTests.Usuario("TEST"), eventos,
            DispatchProxy.Create<IWebHostEnvironment, CargaComprobantesUiTests.EventOnlyProxy>(), arcaConfig,
            DispatchProxy.Create<IArcaFacturacionElectronicaService, CargaComprobantesUiTests.EventOnlyProxy>(),
            new ArticuloPrecioResolverService(), NullLogger<PuntoVentaService>.Instance);

        var contexto = await cn.QuerySingleAsync<(int Punto, string Articulo)>("""
            SELECT TOP (1) p.ID, a.IDARTICULO
            FROM dbo.POS_PUNTOVENTA p CROSS JOIN dbo.V_MA_ARTICULOS a
            WHERE p.ACTIVO=1 AND UPPER(a.TalleDefault) LIKE N'%C%'
              AND NOT EXISTS (SELECT 1 FROM dbo.POS_ARTICULO_AGOTADO x WHERE x.IDPUNTOVENTA=p.ID AND LTRIM(RTRIM(x.IDARTICULO))=LTRIM(RTRIM(a.IDARTICULO)))
              AND NOT EXISTS (SELECT 1 FROM dbo.POS_ARTICULO_OPC_GRUPO g WHERE LTRIM(RTRIM(g.IDARTICULO))=LTRIM(RTRIM(a.IDARTICULO)))
            ORDER BY p.ID, a.IDARTICULO;
            """);

        var marca = Guid.NewGuid().ToString("N");
        var idGrupo = 0;
        var idPedido = 0;
        var ultimaUbicacion = await cn.ExecuteScalarAsync<int>("SELECT ISNULL(MAX(ID),0) FROM dbo.S_TA_UBICACIONES_VENDEDOR;");
        try
        {
            await cn.ExecuteAsync("""
                IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE=@Clave)
                    INSERT dbo.TA_CONFIGURACION (GRUPO,CLAVE,VALOR,DESCRIPCION) VALUES (N'VENTAS',@Clave,N'SI',@Marca);
                """, new { Clave = clave, Marca = marca });
            idGrupo = await cn.ExecuteScalarAsync<int>("""
                INSERT dbo.POS_OPC_GRUPO(NOMBRE,TIPO,MODO,MINIMO,MAXIMO)
                VALUES (N'Prueba de adicionales',N'UNICA',N'AGREGAR',1,1);
                SELECT CONVERT(int,SCOPE_IDENTITY());
                """);
            await cn.ExecuteAsync("""
                INSERT dbo.POS_OPC_ITEM(IDGRUPO,DESCRIPCION,PRECIO_ADICIONAL) VALUES (@Grupo,N'Opción A',500),(@Grupo,N'Opción B',500);
                INSERT dbo.POS_ARTICULO_OPC_GRUPO(IDARTICULO,IDGRUPO) VALUES (@Articulo,@Grupo);
                """, new { contexto.Articulo, Grupo = idGrupo });
            idPedido = await cn.ExecuteScalarAsync<int>("""
                INSERT dbo.POS_PEDIDO(IDPUNTOVENTA,MODALIDAD,NOMBRECLIENTE,ESTADO,USUARIO)
                VALUES (@Punto,N'SALON',@Marca,N'ABIERTA',N'TEST');
                SELECT CONVERT(int,SCOPE_IDENTITY());
                """, new { contexto.Punto, Marca = marca });

            var grupos = await catalogo.GetGruposAsync(contexto.Articulo);
            var opciones = Assert.Single(grupos).Opciones;
            var items = opciones.Select(opcion =>
            {
                Assert.True(PuntoVentaAdicionalesService.TryResolver(grupos, [opcion.Id], out var aplicados, out var error), error);
                return new PuntoVentaPedidoItemDto
                {
                    IdArticulo = contexto.Articulo.Trim(), Descripcion = "Artículo de ensayo", Cantidad = 1,
                    Precio = 8500m, Observaciones = opcion.Descripcion, Adicionales = aplicados
                };
            }).ToArray();

            items[0].Precio = 8000m;
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                salon.AgregarItemsAsync(idPedido, items, true, PuntoVentaSalonOrigenKeys.Mozo));
            items[0].Precio = 8500m;
            await salon.AgregarItemsAsync(idPedido, items, true, PuntoVentaSalonOrigenKeys.Mozo);

            var mesa = await salon.GetMesaDetalleAsync(idPedido);
            Assert.NotNull(mesa);
            Assert.Equal(2, mesa.Lineas.Count);
            Assert.All(mesa.Lineas, linea => Assert.Equal(8500m, linea.Precio));
            var idComanda = await cn.QuerySingleAsync<int>("SELECT ID FROM dbo.POS_COMANDA WHERE IDPEDIDO=@Id", new { Id = idPedido });
            var comanda = await cocina.GetComandaAsync(idComanda);
            Assert.NotNull(comanda);
            Assert.Collection(comanda.Lineas,
                linea => Assert.Equal("Opción A", Assert.Single(linea.Adicionales).Descripcion),
                linea => Assert.Equal("Opción B", Assert.Single(linea.Adicionales).Descripcion));

            var destino = await cn.QueryFirstAsync<(string Cuenta, string Sucursal)>("""
                SELECT LTRIM(RTRIM(c.CUENTA)), c.SUCURSAL
                FROM dbo.V_MV_CPTE c
                JOIN dbo.VT_CLIENTES v ON LTRIM(RTRIM(v.CODIGO))=LTRIM(RTRIM(c.CUENTA))
                WHERE c.TC=N'RM' AND c.IDCOMPLEMENTO=0 AND c.SUCURSAL IS NOT NULL
                ORDER BY c.ID DESC;
                """);
            var renglones = mesa.Lineas.Select(l => new PuntoVentaCartItemDto
            {
                IdArticulo = l.IdArticulo, Cantidad = l.Cantidad, PrecioUnitario = l.Precio, Adicionales = l.Adicionales,
                IdLineaPedidoSalon = l.Id, Observaciones = l.Observaciones
            }).ToArray();
            PuntoVentaSaleRequestDto Cierre(IReadOnlyList<PuntoVentaCartItemDto> detalle) => new()
            {
                IdPedidoSalon = idPedido, Items = detalle, TipoComprobante = "RM",
                CuentaCliente = destino.Cuenta, Sucursal = destino.Sucursal, Observaciones = marca
            };

            var articuloInexistente = "!" + marca[..18];
            var errorCierre = await Assert.ThrowsAsync<InvalidOperationException>(() => ventas.CreateSaleAsync(Cierre(
                [.. renglones, new() { IdArticulo = articuloInexistente, Cantidad = 1, PrecioUnitario = 1m }])));
            Assert.Contains("no existe en la base activa", errorCierre.Message);
            Assert.Equal(0, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.POS_VENTA_OPERACION WHERE IDPEDIDO=@Id", new { Id = idPedido }));
            Assert.Equal(0, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MV_CPTE WHERE TC=N'RM' AND CONVERT(nvarchar(250),COMENTARIOS)=@Marca", new { Marca = marca }));

            var cierre = await ventas.CreateSaleAsync(Cierre(renglones));
            Assert.True(cierre.PedidoSalonCerrado);
            Assert.Equal(17000m, cierre.Total);
            Assert.Equal(PuntoVentaPedidoEstadoKeys.Entregado, (await salon.GetMesaDetalleAsync(idPedido))?.Estado);
            var lineasFiscal = (await cn.QueryAsync<(int IdPedido, decimal Precio, string Opcion, string Etapa)>("""
                SELECT l.IDLINEA_PEDIDO, d.IMPORTE, o.DESCRIPCION, v.ETAPA
                FROM dbo.POS_CPTE_LINEA l
                JOIN dbo.POS_CPTE_LINEA_OPC o ON o.IDLINEA_CPTE=l.IDLINEA_CPTE
                JOIN dbo.POS_VENTA_OPERACION v ON v.IDOPERACION=l.IDOPERACION
                JOIN dbo.V_MV_CPTEINSUMOS d ON d.ID=l.IDLINEA_CPTE AND d.SECUENCIA=l.SECUENCIA
                WHERE l.IDCPTE=@Id AND v.IDPEDIDO=@Pedido
                ORDER BY l.POSICION;
                """, new { Id = cierre.IdComprobante, Pedido = idPedido })).ToArray();
            Assert.Equal([(mesa.Lineas[0].Id, 8500m, "Opción A", "COMPLETA"), (mesa.Lineas[1].Id, 8500m, "Opción B", "COMPLETA")], lineasFiscal);
            var intentoRepetido = await Assert.ThrowsAsync<InvalidOperationException>(() => ventas.CreateSaleAsync(Cierre(renglones)));
            Assert.Contains("ya se cobró", intentoRepetido.Message);
            Assert.Equal(1, await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.V_MV_CPTE WHERE TC=N'RM' AND CONVERT(nvarchar(250),COMENTARIOS)=@Marca", new { Marca = marca }));
        }
        finally
        {
            await cn.ExecuteAsync("""
                DELETE o FROM dbo.POS_CPTE_LINEA_OPC o JOIN dbo.POS_CPTE_LINEA d ON d.IDLINEA_CPTE=o.IDLINEA_CPTE
                    JOIN dbo.POS_VENTA_OPERACION v ON v.IDOPERACION=d.IDOPERACION WHERE v.IDPEDIDO=@Pedido;
                DELETE d FROM dbo.POS_CPTE_LINEA d JOIN dbo.POS_VENTA_OPERACION v ON v.IDOPERACION=d.IDOPERACION WHERE v.IDPEDIDO=@Pedido;
                DELETE FROM dbo.POS_VENTA_OPERACION WHERE IDPEDIDO=@Pedido;
                DELETE u FROM dbo.S_TA_UBICACIONES_VENDEDOR u JOIN dbo.V_MV_CPTE c ON c.IDCOMPROBANTE=u.IDCOMPROBANTE
                    WHERE u.ID>@UltimaUbicacion AND c.TC=N'RM' AND CONVERT(nvarchar(250),c.COMENTARIOS)=@Marca;
                DELETE d FROM dbo.V_MV_CPTEINSUMOS d JOIN dbo.V_MV_CPTE c
                    ON c.TC=d.TC AND c.IDCOMPROBANTE=d.IDCOMPROBANTE AND c.IDCOMPLEMENTO=d.IDCOMPLEMENTO
                    WHERE c.TC=N'RM' AND CONVERT(nvarchar(250),c.COMENTARIOS)=@Marca;
                DELETE FROM dbo.V_MV_CPTE WHERE TC=N'RM' AND CONVERT(nvarchar(250),COMENTARIOS)=@Marca;
                DELETE o FROM dbo.POS_PEDIDO_DET_OPC o JOIN dbo.POS_PEDIDO_DET d ON d.ID=o.IDLINEA WHERE d.IDPEDIDO=@Pedido;
                DELETE FROM dbo.POS_PEDIDO_DET WHERE IDPEDIDO=@Pedido;
                DELETE FROM dbo.POS_COMANDA WHERE IDPEDIDO=@Pedido;
                DELETE FROM dbo.POS_PEDIDO WHERE ID=@Pedido AND NOMBRECLIENTE=@Marca;
                DELETE FROM dbo.POS_ARTICULO_OPC_GRUPO WHERE IDGRUPO=@Grupo;
                DELETE FROM dbo.POS_OPC_ITEM WHERE IDGRUPO=@Grupo;
                DELETE FROM dbo.POS_OPC_GRUPO WHERE ID=@Grupo;
                DELETE FROM dbo.TA_CONFIGURACION WHERE CLAVE=@Clave AND DESCRIPCION=@Marca;
                """, new { Pedido = idPedido, Grupo = idGrupo, Clave = clave, Marca = marca, UltimaUbicacion = ultimaUbicacion });
        }
    }

    private static void VerificarLinea(LineaEnsayo linea, int posicion, string adicional, string nota)
    {
        Assert.Equal(posicion, linea.Linea);
        Assert.Equal(adicional, linea.Adicional);
        Assert.Equal(nota, linea.Nota);
        Assert.Equal(8500m, linea.PrecioFinal);
        Assert.Equal(8500m, linea.TotalFinal);
    }

    private sealed class LineaEnsayo
    {
        public int Linea { get; set; }
        public string Adicional { get; set; } = string.Empty;
        public string Nota { get; set; } = string.Empty;
        public decimal PrecioFinal { get; set; }
        public decimal TotalFinal { get; set; }
    }

    private const string EnsayoSql = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;

        DECLARE @IdComprobante int, @IdLinea1 int, @IdLinea2 int, @Resultado smallint, @Mensaje varchar(255);
        DECLARE @Tc nvarchar(4)=N'FP', @Cuenta nvarchar(15), @Vendedor nvarchar(4), @Sucursal nvarchar(4), @Letra nvarchar(1);
        DECLARE @Fecha datetime=GETDATE(), @Articulo nvarchar(25), @IdOperacion uniqueidentifier=NEWID();
        DECLARE @IdGrupo int, @IdItem1 int, @IdItem2 int, @Precio money=8500;

        SELECT TOP (1)
            @Cuenta=LTRIM(RTRIM(c.CUENTA)), @Vendedor=c.IDVENDEDOR, @Sucursal=c.SUCURSAL, @Letra=c.LETRA,
            @Articulo=LTRIM(RTRIM(i.IDARTICULO))
        FROM dbo.V_MV_CPTE c
        JOIN dbo.V_MV_CPTEINSUMOS i ON i.TC=c.TC AND i.IDCOMPROBANTE=c.IDCOMPROBANTE AND i.IDCOMPLEMENTO=c.IDCOMPLEMENTO
        JOIN dbo.VT_CLIENTES v ON LTRIM(RTRIM(v.CODIGO))=LTRIM(RTRIM(c.CUENTA))
        JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO=i.IDARTICULO
        WHERE c.TC=@Tc AND c.IDCOMPLEMENTO=0 AND ISNULL(a.EXENTO,0)=0
          AND c.SUCURSAL IS NOT NULL AND c.LETRA IS NOT NULL
        ORDER BY c.ID DESC, i.ID DESC;

        IF @Articulo IS NULL
        BEGIN
            RAISERROR(N'Sin comprobante de referencia para preparar el ensayo.',16,1);
            RETURN;
        END;

        BEGIN TRY
            BEGIN TRANSACTION;
            EXEC dbo.sp_web_Alta_Comprobante @pCliente=@Cuenta, @pVendedor=@Vendedor, @pFecha=@Fecha,
                @pObservaciones=N'Ensayo POS adicionales con reversión', @pTC=@Tc, @pSucursal=@Sucursal,
                @pLetra=@Letra, @pResultado=@Resultado OUTPUT, @pMensaje=@Mensaje OUTPUT,
                @pIdComprobanteRES=@IdComprobante OUTPUT;
            IF ISNULL(@Resultado,0) <> 11 OR @IdComprobante IS NULL OR @@TRANCOUNT <> 1
                RAISERROR(N'Falló el alta de cabecera: %s',16,1,@Mensaje);

            INSERT dbo.POS_OPC_GRUPO (NOMBRE,TIPO,MODO,MINIMO,MAXIMO) VALUES (N'Ensayo',N'UNICA',N'AGREGAR',1,1);
            SET @IdGrupo=CONVERT(int,SCOPE_IDENTITY());

            INSERT dbo.POS_OPC_ITEM (IDGRUPO,DESCRIPCION,PRECIO_ADICIONAL) VALUES (@IdGrupo,N'Adicional A',500);
            SET @IdItem1=CONVERT(int,SCOPE_IDENTITY());

            INSERT dbo.POS_OPC_ITEM (IDGRUPO,DESCRIPCION,PRECIO_ADICIONAL) VALUES (@IdGrupo,N'Adicional B',500);
            SET @IdItem2=CONVERT(int,SCOPE_IDENTITY());

            INSERT dbo.POS_VENTA_OPERACION (IDOPERACION,HASH_SOLICITUD,IDCPTE,ETAPA)
            VALUES (@IdOperacion,@HashSolicitud,@IdComprobante,N'ENSAYO');

            EXEC dbo.sp_web_CpteInsumos @pIdCpte=@IdComprobante, @pIdArticulo=@Articulo, @pCantidad=1,
                @pImporteUnitario=@Precio, @pPorcDescuento='0', @pResultado=@Resultado OUTPUT,
                @pMensaje=@Mensaje OUTPUT, @pIdVMVCpteInsumosRES=@IdLinea1 OUTPUT;
            IF ISNULL(@Resultado,0) <> 11 OR @IdLinea1 IS NULL OR @@TRANCOUNT <> 1
                RAISERROR(N'Falló la primera línea: %s',16,1,@Mensaje);

            EXEC dbo.sp_web_CpteInsumos @pIdCpte=@IdComprobante, @pIdArticulo=@Articulo, @pCantidad=1,
                @pImporteUnitario=@Precio, @pPorcDescuento='0', @pResultado=@Resultado OUTPUT,
                @pMensaje=@Mensaje OUTPUT, @pIdVMVCpteInsumosRES=@IdLinea2 OUTPUT;
            IF ISNULL(@Resultado,0) <> 11 OR @IdLinea2 IS NULL OR @IdLinea1=@IdLinea2 OR @@TRANCOUNT <> 1
                RAISERROR(N'Falló la segunda línea o el ID se repitió: %s',16,1,@Mensaje);

            INSERT dbo.POS_CPTE_LINEA (IDLINEA_CPTE,IDOPERACION,POSICION,IDCPTE,TC,IDCOMPROBANTE,IDCOMPLEMENTO,IDARTICULO,SECUENCIA,OBSERVACIONES)
            SELECT i.ID,@IdOperacion,s.Posicion,c.ID,LTRIM(RTRIM(i.TC)),i.IDCOMPROBANTE,i.IDCOMPLEMENTO,i.IDARTICULO,i.SECUENCIA,s.Observacion
            FROM (VALUES (@IdLinea1,1,N'Primera combinación'),(@IdLinea2,2,N'Segunda combinación')) s(Id,Posicion,Observacion)
            JOIN dbo.V_MV_CPTEINSUMOS i ON i.ID=s.Id
            JOIN dbo.V_MV_CPTE c ON c.TC=i.TC AND c.IDCOMPROBANTE=i.IDCOMPROBANTE AND c.IDCOMPLEMENTO=i.IDCOMPLEMENTO
            WHERE c.ID=@IdComprobante AND LTRIM(RTRIM(i.IDARTICULO))=@Articulo AND i.CANTIDAD=1;
            IF @@ROWCOUNT <> 2
                RAISERROR(N'Los IDs devueltos no corresponden a las líneas del comprobante.',16,1);

            INSERT dbo.POS_CPTE_LINEA_OPC (IDLINEA_CPTE,IDITEM,GRUPO,DESCRIPCION,ACCION,PRECIO_APLICADO,ORDEN)
            SELECT v.IdLinea,i.ID,N'Ensayo',i.DESCRIPCION,N'AGREGAR',i.PRECIO_ADICIONAL,0
            FROM (VALUES (@IdLinea1,@IdItem1),(@IdLinea2,@IdItem2)) v(IdLinea,IdItem)
            JOIN dbo.POS_OPC_ITEM i ON i.ID=v.IdItem;

            IF (SELECT COUNT(DISTINCT SECUENCIA) FROM dbo.POS_CPTE_LINEA WHERE IDOPERACION=@IdOperacion) <> 2
                RAISERROR(N'La secuencia fiscal no distingue las dos líneas.',16,1);

            IF (SELECT COUNT(*) FROM dbo.V_MV_CPTEINSUMOS WHERE ID IN (@IdLinea1,@IdLinea2) AND ABS(IMPORTE-@Precio)<0.02 AND ABS(TOTALFINAL-@Precio)<0.02) <> 2
                RAISERROR(N'Los importes de línea no coinciden con el unitario final de ensayo.',16,1);

            IF EXISTS (SELECT 1 FROM dbo.V_MV_CPTE WHERE ID=@IdComprobante AND
                (DATALENGTH(TC)<>DATALENGTH(RTRIM(TC)) OR DATALENGTH(CUENTA)<>DATALENGTH(RTRIM(CUENTA))))
                RAISERROR(N'La cabecera de ensayo contiene relleno a la derecha.',16,1);

            SELECT l.POSICION AS Linea, o.DESCRIPCION AS Adicional, l.OBSERVACIONES AS Nota, i.IMPORTE AS PrecioFinal,
                   i.IMPORTE_S_IVA AS UnitarioSinIva, i.CANTIDAD, i.TOTALFINAL
            FROM dbo.POS_CPTE_LINEA l
            JOIN dbo.POS_CPTE_LINEA_OPC o ON o.IDLINEA_CPTE=l.IDLINEA_CPTE
            JOIN dbo.V_MV_CPTEINSUMOS i ON i.ID=l.IDLINEA_CPTE
            WHERE l.IDOPERACION=@IdOperacion ORDER BY l.POSICION;

            ROLLBACK TRANSACTION;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
            DECLARE @Error nvarchar(2048)=ERROR_MESSAGE();
            RAISERROR(N'%s',16,1,@Error);
            RETURN;
        END CATCH;

        IF EXISTS (SELECT 1 FROM dbo.POS_VENTA_OPERACION WHERE IDOPERACION=@IdOperacion)
            OR EXISTS (SELECT 1 FROM dbo.V_MV_CPTE WHERE ID=@IdComprobante)
            OR EXISTS (SELECT 1 FROM dbo.V_MV_CPTEINSUMOS WHERE ID IN (@IdLinea1,@IdLinea2))
            OR EXISTS (SELECT 1 FROM dbo.POS_OPC_GRUPO WHERE ID=@IdGrupo)
            RAISERROR(N'El rollback dejó filas del ensayo.',16,1);
        ELSE
            SELECT N'Reversión de filas confirmada' AS Resultado;
        """;
}

public sealed class PuntoVentaAdicionalesSqlFactAttribute : FactAttribute
{
    public PuntoVentaAdicionalesSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ALFACORE_TEST_SQL"))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ALFACORE_POS_ADICIONALES_TEST_DB")))
            Skip = "Requiere una copia aislada con migraciones instaladas, ALFACORE_TEST_SQL y ALFACORE_POS_ADICIONALES_TEST_DB.";
    }
}
