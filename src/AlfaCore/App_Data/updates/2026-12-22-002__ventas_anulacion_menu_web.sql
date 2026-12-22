/*
    2026-12-22 · Ventas → Anulación de comprobantes (/ventas/anulacion): port de V_MV_ANULACIONES del Alfa Gestión
    (opciones legacy D6007 y D600401…D600406). Anula FC no electrónicas, NC, ND, RM, CB y CBCT como el legacy.
    1. Tabla ALFACORE_VENTA_ANULACION: una fila por anulación web, para no anular dos veces (doble clic o reconexión).
    2. Menú web: D60-ANULACION «Anulación de comprobantes» bajo Ventas (D60).
    3. Acciones por tipo (D60-ANULACION-FC, -NC, -ND, -RM, -CB, -CBCT) debajo de la pantalla, sin ruta.
    4. Permisos: a los usuarios con permisos web explícitos se les da la pantalla si en el legacy tenían D6007 o alguna
       D600401…D600406, y cada tipo si tenían D6007 (todos) o la opción de ese tipo. Los usuarios sin filas en
       ALFACORE_TAREAS_WEB ya ven todo.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

-- 1. Anulaciones web de ventas
IF OBJECT_ID(N'dbo.ALFACORE_VENTA_ANULACION', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_VENTA_ANULACION (
        Operacion uniqueidentifier NOT NULL CONSTRAINT PK_ALFACORE_VENTA_ANULACION PRIMARY KEY,
        TC nvarchar(4) NOT NULL,
        IdComprobante nvarchar(13) NOT NULL,
        Importe decimal(18, 2) NOT NULL,
        Contraasiento nvarchar(80) NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_VENTA_ANULACION_FechaHora DEFAULT (GETDATE())
    );
IF OBJECT_ID(N'dbo.ALFACORE_VENTA_ANULACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ALFACORE_VENTA_ANULACION') AND name = N'IX_ALFACORE_VENTA_ANULACION_Cpte')
    CREATE INDEX IX_ALFACORE_VENTA_ANULACION_Cpte ON dbo.ALFACORE_VENTA_ANULACION (TC, IdComprobante);

-- 2. Menú web
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D60-ANULACION'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D60-ANULACION'', N''D60'', N''Anulación de comprobantes'', N''/ventas/anulacion'', N''VentasAnulacion'', N''bi-x-octagon'', 1, 60070, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D60'', NombreWeb = N''Anulación de comprobantes'', RutaWeb = N''/ventas/anulacion'',
    Componente = N''VentasAnulacion'', Icono = N''bi-x-octagon'', HabilitadoWeb = 1, OrdenWeb = 60070
WHERE Menu = N''ALFA'' AND Clave = N''D60-ANULACION'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Anula facturas no electrónicas, notas de crédito y débito, remitos y cobranzas, como Anulación del Alfa Gestión.''
    WHERE Menu = N''ALFA'' AND Clave = N''D60-ANULACION'';';

-- 3. Acciones por tipo de comprobante (sin ruta: se administran en Autorización de tareas)
INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
SELECT N'ALFA', v.Clave, N'D60-ANULACION', v.NombreWeb, NULL, NULL, N'bi-x-octagon', 1, v.OrdenWeb, 0
FROM (VALUES
    (N'D60-ANULACION-FC', N'FC · Anular facturas', 600701),
    (N'D60-ANULACION-NC', N'NC · Anular notas de crédito', 600702),
    (N'D60-ANULACION-ND', N'ND · Anular notas de débito', 600703),
    (N'D60-ANULACION-RM', N'RM · Anular remitos', 600704),
    (N'D60-ANULACION-CB', N'CB · Anular cobranzas', 600705),
    (N'D60-ANULACION-CBCT', N'CBCT · Anular cobranzas contado', 600706)
) v(Clave, NombreWeb, OrdenWeb)
WHERE NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB w WHERE w.Menu = N'ALFA' AND UPPER(LTRIM(RTRIM(w.Clave))) = v.Clave);

UPDATE w
SET PadreClave = N'D60-ANULACION', NombreWeb = v.NombreWeb, RutaWeb = NULL, Componente = NULL, Icono = N'bi-x-octagon',
    HabilitadoWeb = 1, OrdenWeb = v.OrdenWeb, EsFavoritoDefault = 0
FROM dbo.ALFACORE_MENU_WEB w
JOIN (VALUES
    (N'D60-ANULACION-FC', N'FC · Anular facturas', 600701),
    (N'D60-ANULACION-NC', N'NC · Anular notas de crédito', 600702),
    (N'D60-ANULACION-ND', N'ND · Anular notas de débito', 600703),
    (N'D60-ANULACION-RM', N'RM · Anular remitos', 600704),
    (N'D60-ANULACION-CB', N'CB · Anular cobranzas', 600705),
    (N'D60-ANULACION-CBCT', N'CBCT · Anular cobranzas contado', 600706)
) v(Clave, NombreWeb, OrdenWeb) ON UPPER(LTRIM(RTRIM(w.Clave))) = v.Clave
WHERE w.Menu = N'ALFA';

-- 4. Permisos iniciales: solo usuarios con restricciones web, según lo que tenían en el legacy
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NULL OR OBJECT_ID(N'dbo.TA_TAREAS', N'U') IS NULL RETURN;

INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), v.Clave, GETDATE(), N'SYSTEM'
FROM dbo.ALFACORE_TAREAS_WEB w
JOIN (VALUES
    (N'D60-ANULACION', N''),
    (N'D60-ANULACION-FC', N'D600401'),
    (N'D60-ANULACION-NC', N'D600402'),
    (N'D60-ANULACION-ND', N'D600403'),
    (N'D60-ANULACION-RM', N'D600404'),
    (N'D60-ANULACION-CB', N'D600405'),
    (N'D60-ANULACION-CBCT', N'D600406')
) v(Clave, Tarea) ON 1 = 1
WHERE ISNULL(w.Clave, N'') <> N''
  AND EXISTS (SELECT 1 FROM dbo.TA_TAREAS t
              WHERE UPPER(LTRIM(RTRIM(t.USUARIO))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                AND UPPER(LTRIM(RTRIM(t.SISTEMA))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                AND (UPPER(LTRIM(RTRIM(t.TAREA))) = N'D6007'
                     OR (v.Tarea = N'' AND UPPER(LTRIM(RTRIM(t.TAREA))) IN (N'D600401', N'D600402', N'D600403', N'D600404', N'D600405', N'D600406'))
                     OR UPPER(LTRIM(RTRIM(t.TAREA))) = v.Tarea))
  AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                  WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                    AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                    AND UPPER(LTRIM(RTRIM(x.Clave))) = v.Clave);
