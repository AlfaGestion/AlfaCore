/*
    2026-12-11 · Producción, fase 4: órdenes de producción (Stock > Órdenes de producción, /stock/ordenes-produccion).
    1. PROD_OP / PROD_OP_LINEA: la orden (Planificada, En producción, Confirmada, Anulada) con la cantidad planificada y la real
       de cada artículo. Al confirmar, el ingreso del producto y (si se configura) la salida de insumos se graban con el motor de
       Movimientos de stock (IR y VS); acá queda el comprobante generado. Sin FKs.
    2. TA_CONFIGURACION (grupo PRODUCCION), solo si falta: PROD_DESCUENTA_INSUMOS = NO (descontar las materias primas al confirmar).
    3. Menú web D80-PRODOP bajo Stock (D80). Permiso inicial: quienes ya tienen D80-PRODPLAN.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_OP', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_OP
    (
        IdOp          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PROD_OP PRIMARY KEY,
        Fecha         datetime NOT NULL,                  -- fecha de producción
        Sector        nvarchar(40) NOT NULL CONSTRAINT DF_PROD_OP_Sector DEFAULT (N''),
        Estado        tinyint NOT NULL CONSTRAINT DF_PROD_OP_Estado DEFAULT (0),   -- 0 Planificada, 1 En producción, 2 Confirmada, 3 Anulada
        Responsable   nvarchar(60) NOT NULL CONSTRAINT DF_PROD_OP_Resp DEFAULT (N''),
        Observaciones nvarchar(300) NULL,
        UsuarioAlta   nvarchar(60) NOT NULL CONSTRAINT DF_PROD_OP_UsrAlta DEFAULT (N''),
        FechaAlta     datetime NOT NULL CONSTRAINT DF_PROD_OP_FAlta DEFAULT (GETDATE()),
        FechaInicio   datetime NULL,
        FechaFin      datetime NULL,
        CpteIngreso   nvarchar(40) NULL,                  -- p. ej. IR 000100000012X
        CpteEgreso    nvarchar(40) NULL
    );
    CREATE INDEX IX_PROD_OP_Estado ON dbo.PROD_OP (Estado, Fecha);
END
GO
IF OBJECT_ID(N'dbo.PROD_OP_LINEA', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_OP_LINEA
    (
        IdOpLinea     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PROD_OP_LINEA PRIMARY KEY,
        IdOp          int NOT NULL,
        Articulo      nvarchar(30) NOT NULL,
        Descripcion   nvarchar(150) NOT NULL CONSTRAINT DF_PROD_OP_LINEA_Desc DEFAULT (N''),
        Unidad        nvarchar(10) NOT NULL CONSTRAINT DF_PROD_OP_LINEA_Un DEFAULT (N''),
        CantidadPlan  decimal(18,4) NOT NULL,
        CantidadReal  decimal(18,4) NULL
    );
    CREATE INDEX IX_PROD_OP_LINEA_Op ON dbo.PROD_OP_LINEA (IdOp);
END
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'PROD_DESCUENTA_INSUMOS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'PRODUCCION', N'PROD_DESCUENTA_INSUMOS', N'NO', GETDATE());
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODOP'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D80-PRODOP'', N''D80'', N''Órdenes de producción'', N''/stock/ordenes-produccion'', N''StockOrdenesProduccion'', N''bi-clipboard2-check'', 1, 26, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D80'', NombreWeb = N''Órdenes de producción'', RutaWeb = N''/stock/ordenes-produccion'', Componente = N''StockOrdenesProduccion'',
    Icono = N''bi-clipboard2-check'', HabilitadoWeb = 1, OrdenWeb = 26
WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODOP'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Órdenes de producción: planificar, iniciar y confirmar con la cantidad real; al confirmar ingresa el producto al stock.''
    WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODOP'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N''D80-PRODOP'', GETDATE(), N''SYSTEM''
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N''D80-PRODPLAN''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N''D80-PRODOP'');';
