/*
    2026-12-22 · Compras → Anulación de comprobantes (/compras/anulacion): port de la rama de compras de
    V_MV_ANULACIONES del Alfa Gestión (opciones legacy D5009 y D500301, D500302, D500304, D500306, D500307).
    Anula FCC, NCC, NDC, RMC, RC (borrado físico, como el legacy) y PG (queda marcado como anulado).
    1. Tabla ALFACORE_COMPRA_ANULACION_COPIA: una fila por anulación web, con la copia en JSON de todo lo que se
       borró (para reconstruir el comprobante si hiciera falta) y para no anular dos veces (doble clic o reconexión).
    2. Menú web: D50-ANULACION «Anulación de comprobantes» bajo Compras (D50).
    3. Acciones por tipo (D50-ANULACION-FCC, -NCC, -NDC, -RMC, -RC, -PG) debajo de la pantalla, sin ruta.
    4. Permisos: a los usuarios con permisos web explícitos se les da la pantalla si en el legacy tenían D5009 o
       alguna opción por tipo, y cada tipo si tenían D5009 (todos) o la opción de ese tipo (RC solo con D5009).
       Los usuarios sin filas en ALFACORE_TAREAS_WEB ya ven todo.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

-- 1. Copias de las anulaciones web de compras
IF OBJECT_ID(N'dbo.ALFACORE_COMPRA_ANULACION_COPIA', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_COMPRA_ANULACION_COPIA (
        Operacion uniqueidentifier NOT NULL CONSTRAINT PK_ALFACORE_COMPRA_ANULACION_COPIA PRIMARY KEY,
        TC nvarchar(4) NOT NULL,
        IdComprobante nvarchar(13) NOT NULL,
        Cuenta nvarchar(20) NOT NULL,
        Importe decimal(18, 2) NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_COMPRA_ANULACION_COPIA_FechaHora DEFAULT (GETDATE()),
        Copia nvarchar(max) NOT NULL
    );
IF OBJECT_ID(N'dbo.ALFACORE_COMPRA_ANULACION_COPIA', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ALFACORE_COMPRA_ANULACION_COPIA') AND name = N'IX_ALFACORE_COMPRA_ANULACION_COPIA_Cpte')
    CREATE INDEX IX_ALFACORE_COMPRA_ANULACION_COPIA_Cpte ON dbo.ALFACORE_COMPRA_ANULACION_COPIA (TC, IdComprobante, Cuenta);

-- 2. Menú web
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D50-ANULACION'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D50-ANULACION'', N''D50'', N''Anulación de comprobantes'', N''/compras/anulacion'', N''ComprasAnulacion'', N''bi-x-octagon'', 1, 50090, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D50'', NombreWeb = N''Anulación de comprobantes'', RutaWeb = N''/compras/anulacion'',
    Componente = N''ComprasAnulacion'', Icono = N''bi-x-octagon'', HabilitadoWeb = 1, OrdenWeb = 50090
WHERE Menu = N''ALFA'' AND Clave = N''D50-ANULACION'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Anula facturas, notas de crédito y débito, remitos, recibos y pagos de proveedores, como Anulación del Alfa Gestión.''
    WHERE Menu = N''ALFA'' AND Clave = N''D50-ANULACION'';';

-- 3. Acciones por tipo de comprobante (sin ruta: se administran en Autorización de tareas)
INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
SELECT N'ALFA', v.Clave, N'D50-ANULACION', v.NombreWeb, NULL, NULL, N'bi-x-octagon', 1, v.OrdenWeb, 0
FROM (VALUES
    (N'D50-ANULACION-FCC', N'FCC · Anular facturas de compra', 500901),
    (N'D50-ANULACION-NCC', N'NCC · Anular notas de crédito', 500902),
    (N'D50-ANULACION-NDC', N'NDC · Anular notas de débito', 500903),
    (N'D50-ANULACION-RMC', N'RMC · Anular remitos de compra', 500904),
    (N'D50-ANULACION-RC', N'RC · Anular recibos de proveedores', 500905),
    (N'D50-ANULACION-PG', N'PG · Anular pagos', 500906)
) v(Clave, NombreWeb, OrdenWeb)
WHERE NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB w WHERE w.Menu = N'ALFA' AND UPPER(LTRIM(RTRIM(w.Clave))) = v.Clave);

UPDATE w
SET PadreClave = N'D50-ANULACION', NombreWeb = v.NombreWeb, RutaWeb = NULL, Componente = NULL, Icono = N'bi-x-octagon',
    HabilitadoWeb = 1, OrdenWeb = v.OrdenWeb, EsFavoritoDefault = 0
FROM dbo.ALFACORE_MENU_WEB w
JOIN (VALUES
    (N'D50-ANULACION-FCC', N'FCC · Anular facturas de compra', 500901),
    (N'D50-ANULACION-NCC', N'NCC · Anular notas de crédito', 500902),
    (N'D50-ANULACION-NDC', N'NDC · Anular notas de débito', 500903),
    (N'D50-ANULACION-RMC', N'RMC · Anular remitos de compra', 500904),
    (N'D50-ANULACION-RC', N'RC · Anular recibos de proveedores', 500905),
    (N'D50-ANULACION-PG', N'PG · Anular pagos', 500906)
) v(Clave, NombreWeb, OrdenWeb) ON UPPER(LTRIM(RTRIM(w.Clave))) = v.Clave
WHERE w.Menu = N'ALFA';

-- 4. Permisos iniciales: solo usuarios con restricciones web, según lo que tenían en el legacy
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NULL OR OBJECT_ID(N'dbo.TA_TAREAS', N'U') IS NULL RETURN;

INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), v.Clave, GETDATE(), N'SYSTEM'
FROM dbo.ALFACORE_TAREAS_WEB w
JOIN (VALUES
    (N'D50-ANULACION', N''),
    (N'D50-ANULACION-FCC', N'D500301'),
    (N'D50-ANULACION-NCC', N'D500302'),
    (N'D50-ANULACION-NDC', N'D500304'),
    (N'D50-ANULACION-RMC', N'D500306'),
    (N'D50-ANULACION-RC', N'-'),
    (N'D50-ANULACION-PG', N'D500307')
) v(Clave, Tarea) ON 1 = 1
WHERE ISNULL(w.Clave, N'') <> N''
  AND EXISTS (SELECT 1 FROM dbo.TA_TAREAS t
              WHERE UPPER(LTRIM(RTRIM(t.USUARIO))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                AND UPPER(LTRIM(RTRIM(t.SISTEMA))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                AND (UPPER(LTRIM(RTRIM(t.TAREA))) = N'D5009'
                     OR (v.Tarea = N'' AND UPPER(LTRIM(RTRIM(t.TAREA))) IN (N'D500301', N'D500302', N'D500304', N'D500306', N'D500307'))
                     OR UPPER(LTRIM(RTRIM(t.TAREA))) = v.Tarea))
  AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                  WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                    AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                    AND UPPER(LTRIM(RTRIM(x.Clave))) = v.Clave);
