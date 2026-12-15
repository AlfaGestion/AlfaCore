/*
    2026-12-11 · Producción, fase 2: tablero de pedidos (Ventas > Pedidos, /ventas/pedidos).
    1. PROD_PEDIDO_ESTADO: historial del estado de producción de cada nota de pedido (NP). El comprobante no se toca:
       Entregado / Anulado salen de FINALIZADA / ANULADA del legacy y Atrasado se calcula. Sin FKs.
       Estado: 0 Nuevo, 1 Planificado, 2 En producción, 3 Listo.
    2. Menú web D60-PEDIDOS «Pedidos» bajo Ventas (D60). Permiso inicial: quienes ya tienen el reclamo de saldos (D6008) o
       el menú de ventas web.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_PEDIDO_ESTADO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_PEDIDO_ESTADO
    (
        IdEstado      bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_PROD_PEDIDO_ESTADO PRIMARY KEY,
        IdCpte        int NOT NULL,                      -- V_MV_CPTE.ID de la NP
        IdComprobante nvarchar(30) NOT NULL,
        Estado        tinyint NOT NULL,
        FechaHora     datetime NOT NULL CONSTRAINT DF_PROD_PEDIDO_ESTADO_Fecha DEFAULT (GETDATE()),
        Usuario       nvarchar(60) NOT NULL CONSTRAINT DF_PROD_PEDIDO_ESTADO_Usuario DEFAULT (N''),
        Nota          nvarchar(300) NULL
    );
    CREATE INDEX IX_PROD_PEDIDO_ESTADO_Cpte ON dbo.PROD_PEDIDO_ESTADO (IdCpte, FechaHora DESC);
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
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDIDOS'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D60-PEDIDOS'', N''D60'', N''Pedidos'', N''/ventas/pedidos'', N''VentasPedidos'', N''bi-kanban'', 1, 60010, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D60'', NombreWeb = N''Pedidos'', RutaWeb = N''/ventas/pedidos'', Componente = N''VentasPedidos'',
    Icono = N''bi-kanban'', HabilitadoWeb = 1, OrdenWeb = 60010
WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDIDOS'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Notas de pedido por estado de producción: nuevo, planificado, en producción, listo, entregado y atrasado.''
    WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDIDOS'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N''D60-PEDIDOS'', GETDATE(), N''SYSTEM''
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) IN (N''D6008'', N''D60'')
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N''D60-PEDIDOS'');';
