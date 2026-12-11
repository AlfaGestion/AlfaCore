/*
    2026-12-11 · Producción, fase 3: plan de producción (Stock > Plan de producción, /stock/plan-produccion).
    1. PROD_ARTICULO: por artículo, unidades por tanda y sector. Sin FKs. (El stock mínimo y máximo siguen en PUNTOPEDIDO/PUNTOMAXIMO.)
    2. Claves de TA_CONFIGURACION (grupo PRODUCCION), solo si faltan: PROD_SEMANAS_VENTA_ESPERADA (4), PROD_USA_VENTA_ESPERADA (SI),
       PROD_DIAS_ANTICIPO_PLAN (0), PROD_DIAS_ATRASADOS_PLAN (7).
    3. Menú web D80-PRODPLAN bajo Stock (D80). Permiso inicial: quienes ya tienen Reportes de stock (D80-RPTSTOCK).
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_ARTICULO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_ARTICULO
    (
        Articulo  nvarchar(30) NOT NULL CONSTRAINT PK_PROD_ARTICULO PRIMARY KEY,
        Tanda     decimal(18,4) NOT NULL CONSTRAINT DF_PROD_ARTICULO_Tanda DEFAULT (0),
        Sector    nvarchar(40) NOT NULL CONSTRAINT DF_PROD_ARTICULO_Sector DEFAULT (N''),
        FechaHora datetime NOT NULL CONSTRAINT DF_PROD_ARTICULO_Fecha DEFAULT (GETDATE())
    );
END
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
BEGIN
    DECLARE @cfg TABLE (Clave nvarchar(100), Valor nvarchar(150));
    INSERT INTO @cfg VALUES (N'PROD_SEMANAS_VENTA_ESPERADA', N'4'), (N'PROD_USA_VENTA_ESPERADA', N'SI'),
                            (N'PROD_DIAS_ANTICIPO_PLAN', N'0'), (N'PROD_DIAS_ATRASADOS_PLAN', N'7');
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion)
    SELECT N'PRODUCCION', c.Clave, c.Valor, GETDATE() FROM @cfg c
    WHERE NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION t WHERE UPPER(LTRIM(RTRIM(t.CLAVE))) = c.Clave);
END
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODPLAN'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D80-PRODPLAN'', N''D80'', N''Plan de producción'', N''/stock/plan-produccion'', N''StockPlanProduccion'', N''bi-calendar2-check'', 1, 25, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D80'', NombreWeb = N''Plan de producción'', RutaWeb = N''/stock/plan-produccion'', Componente = N''StockPlanProduccion'',
    Icono = N''bi-calendar2-check'', HabilitadoWeb = 1, OrdenWeb = 25
WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODPLAN'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Cuántas unidades fabricar por artículo: pedidos, venta esperada, stock mínimo, stock y órdenes pendientes, con las materias primas necesarias.''
    WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODPLAN'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N''D80-PRODPLAN'', GETDATE(), N''SYSTEM''
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N''D80-RPTSTOCK''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N''D80-PRODPLAN'');';
