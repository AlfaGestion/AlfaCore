/*
    2026-12-17 · Producción: comandas y cierre por sector (Ventas > Preparación de pedidos > Comandas por sector).
    1. PROD_PEDIDO_SECTOR: qué sector terminó su parte de cada nota de pedido (NP), cuántos bultos dejó, dónde y quién lo
       preparó; y si ya se reunieron los bultos (F9). Una fila por pedido y sector. El comprobante no se toca. Sin FKs.
    2. Clave PROD_HORA_CORTE_TURNO (grupo PRODUCCION): hora desde la que una entrega cuenta como turno tarde (13 = 13:00).
    3. Menú web D60-PEDSECTOR bajo Ventas (D60), con permiso inicial para quienes ya tienen D60-PEDIDOS.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_PEDIDO_SECTOR', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_PEDIDO_SECTOR
    (
        IdCpte        int NOT NULL,                      -- V_MV_CPTE.ID de la NP
        Sector        nvarchar(60) NOT NULL,
        IdComprobante nvarchar(30) NOT NULL,
        Bultos        int NOT NULL CONSTRAINT DF_PROD_PEDIDO_SECTOR_Bultos DEFAULT (1),
        Ubicacion     nvarchar(120) NOT NULL CONSTRAINT DF_PROD_PEDIDO_SECTOR_Ubic DEFAULT (N''),
        Operario      nvarchar(80) NOT NULL CONSTRAINT DF_PROD_PEDIDO_SECTOR_Oper DEFAULT (N''),
        FechaHora     datetime NOT NULL CONSTRAINT DF_PROD_PEDIDO_SECTOR_Fecha DEFAULT (GETDATE()),
        Usuario       nvarchar(60) NOT NULL CONSTRAINT DF_PROD_PEDIDO_SECTOR_Usuario DEFAULT (N''),
        Reunido       bit NOT NULL CONSTRAINT DF_PROD_PEDIDO_SECTOR_Reunido DEFAULT (0),
        FechaReunion  datetime NULL,
        CONSTRAINT PK_PROD_PEDIDO_SECTOR PRIMARY KEY (IdCpte, Sector)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'PROD_HORA_CORTE_TURNO')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'PRODUCCION', N'PROD_HORA_CORTE_TURNO', N'13', GETDATE());
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDSECTOR'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D60-PEDSECTOR'', N''D60'', N''Comandas por sector'', N''/ventas/pedidos/sectores'', N''VentasPedidosSectores'', N''bi-qr-code'', 1, 60011, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D60'', NombreWeb = N''Comandas por sector'', RutaWeb = N''/ventas/pedidos/sectores'', Componente = N''VentasPedidosSectores'',
    Icono = N''bi-qr-code'', HabilitadoWeb = 1, OrdenWeb = 60011
WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDSECTOR'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Comandas impresas por pedido y sector con QR, cierre de cada sector con bultos y ubicación, y reunión de bultos (F9).''
    WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDSECTOR'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N''D60-PEDSECTOR'', GETDATE(), N''SYSTEM''
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N''D60-PEDIDOS''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N''D60-PEDSECTOR'');';
