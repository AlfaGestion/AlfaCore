/*
    2026-12-18 · Movimientos de caja y bancos web (/caja-bancos/movimientos): ingreso y egreso de caja, depósito de
    cheques, ingreso y egreso de banco y emisión de cheques (port de CyB.exe, opción legacy D7501). Graba en
    MV_ASIENTOS con los comprobantes EQU_CYB_* de TA_CONFIGURACION, igual que el legacy.
    1. Tabla ALFACORE_CAJA_MOV_OPERACION: una fila por grabación/anulación web, para no grabar dos veces la misma
       operación (doble clic o reconexión).
    2. Menú web: D75-MOVCAJA «Movimientos de caja y bancos» bajo Caja y Bancos (D75).
    3. Permisos: a los usuarios con permisos web explícitos se les da D75-MOVCAJA si en el legacy tenían D7501.
       Los usuarios sin filas en ALFACORE_TAREAS_WEB ya ven todo el menú web.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

-- 1. Operaciones web de caja y bancos
IF OBJECT_ID(N'dbo.ALFACORE_CAJA_MOV_OPERACION', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_CAJA_MOV_OPERACION (
        Operacion uniqueidentifier NOT NULL CONSTRAINT PK_ALFACORE_CAJA_MOV_OPERACION PRIMARY KEY,
        Accion nchar(1) NOT NULL,
        TC nvarchar(4) NOT NULL,
        IdComprobante nvarchar(13) NOT NULL,
        Periodo nvarchar(6) NOT NULL,
        Mes int NOT NULL,
        Asiento int NOT NULL,
        TipoReg nvarchar(4) NULL,
        Total decimal(18, 2) NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_CAJA_MOV_OPERACION_FechaHora DEFAULT (GETDATE())
    );
IF OBJECT_ID(N'dbo.ALFACORE_CAJA_MOV_OPERACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ALFACORE_CAJA_MOV_OPERACION') AND name = N'IX_ALFACORE_CAJA_MOV_OPERACION_Cpte')
    CREATE INDEX IX_ALFACORE_CAJA_MOV_OPERACION_Cpte ON dbo.ALFACORE_CAJA_MOV_OPERACION (TC, IdComprobante);

-- 2. Menú web
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D75-MOVCAJA'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D75-MOVCAJA'', N''D75'', N''Movimientos de caja y bancos'', N''/caja-bancos/movimientos'', N''CajaMovimientos'', N''bi-cash-coin'', 1, 5, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D75'', NombreWeb = N''Movimientos de caja y bancos'', RutaWeb = N''/caja-bancos/movimientos'',
    Componente = N''CajaMovimientos'', Icono = N''bi-cash-coin'', HabilitadoWeb = 1, OrdenWeb = 5
WHERE Menu = N''ALFA'' AND Clave = N''D75-MOVCAJA'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Ingresos y egresos de caja y de banco, depósito de cheques de la cartera y emisión de cheques propios.''
    WHERE Menu = N''ALFA'' AND Clave = N''D75-MOVCAJA'';';

-- 3. Permisos: solo usuarios con restricciones web que tenían Movimientos de Caja y Banco (D7501) en el legacy
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.TA_TAREAS', N'U') IS NOT NULL
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N'D75-MOVCAJA', GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE ISNULL(w.Clave, N'') <> N''
      AND EXISTS (SELECT 1 FROM dbo.TA_TAREAS t
                  WHERE UPPER(LTRIM(RTRIM(t.USUARIO))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                    AND UPPER(LTRIM(RTRIM(t.SISTEMA))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                    AND UPPER(LTRIM(RTRIM(t.TAREA))) = N'D7501')
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N'D75-MOVCAJA');
