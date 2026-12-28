-- Módulo Producción: agrupa el circuito de pedidos y producción (antes repartido entre Ventas y Stock).
-- Mueve los nodos existentes bajo la raíz DPRODUCCION conservando sus claves (y por lo tanto los permisos):
-- D60-PEDPANEL, D80-PRODPLAN, D80-PRODOP, D60-PEDSECTOR y D60-PEDIDOS. Solo menú web (ALFACORE_MENU_WEB). Idempotente.
-- Las raíces de módulo se licencian por Modulos.MenuKeyRaiz en ALFA_CENTRAL: en clientes con módulos contratados hay que
-- definir un módulo "Producción" con MenuKeyRaiz = DPRODUCCION para que el menú aparezca.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL RETURN;

-- Raíz del módulo.
EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''DPRODUCCION'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''DPRODUCCION'', N''D'', N''Producción'', N''/produccion'', N''VentasPedidosPanel'', N''bi-diagram-3'', 1, 65, 0);';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Del pedido a la entrega: mandar a producción, preparar por sector, reunir los bultos y entregar.''
    WHERE Menu = N''ALFA'' AND Clave = N''DPRODUCCION'';';

-- Nodos existentes: misma clave, nuevo padre y nueva ruta.
EXEC sys.sp_executesql N'
UPDATE dbo.ALFACORE_MENU_WEB SET PadreClave = N''DPRODUCCION'', NombreWeb = N''Pedidos y producción'',   RutaWeb = N''/produccion/pedidos'',     OrdenWeb = 10 WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDPANEL'';
UPDATE dbo.ALFACORE_MENU_WEB SET PadreClave = N''DPRODUCCION'', NombreWeb = N''Plan de producción'',     RutaWeb = N''/produccion/plan'',        OrdenWeb = 20 WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODPLAN'';
UPDATE dbo.ALFACORE_MENU_WEB SET PadreClave = N''DPRODUCCION'', NombreWeb = N''Órdenes de producción'',  RutaWeb = N''/produccion/ordenes'',     OrdenWeb = 30 WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODOP'';
UPDATE dbo.ALFACORE_MENU_WEB SET PadreClave = N''DPRODUCCION'', NombreWeb = N''Comandas por sector'',     RutaWeb = N''/produccion/comandas'',    OrdenWeb = 40 WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDSECTOR'';
UPDATE dbo.ALFACORE_MENU_WEB SET PadreClave = N''DPRODUCCION'', NombreWeb = N''Preparación de pedidos'', RutaWeb = N''/produccion/preparacion'', OrdenWeb = 50 WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDIDOS'';';
