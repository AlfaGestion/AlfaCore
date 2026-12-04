-- Archivos > Tablas: Tabla de Motivos de Venta (D010320, /archivos/motivos-venta) y de Motivos de Compra (D010330,
-- /archivos/motivos-compra), con las mismas claves que el menú del Alfa Gestión (V_TA_IMPUTCtas).
-- Permisos: los reciben quienes ya ven Tablas de referencia (D010301), usuarios y perfiles.
-- Solo menú/permisos web (ALFACORE_MENU_WEB / ALFACORE_TAREAS_WEB / ALFACORE_PERFILES_WEB_CLAVES). No toca TA_MENU.
-- Idempotente. Compatible con compatibility level 80/100.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
GO
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D0103') RETURN;

-- 1) Permisos (antes del menú: se calculan con quien ya tiene Tablas de referencia).
IF OBJECT_ID(N'tempdb..#map') IS NOT NULL DROP TABLE #map;
CREATE TABLE #map (Origen nvarchar(50) COLLATE DATABASE_DEFAULT NOT NULL, Nueva nvarchar(50) COLLATE DATABASE_DEFAULT NOT NULL);
-- Solo la primera vez: si la clave nueva ya está en el menú web, alguien pudo haber sacado el permiso a propósito.
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D010320')
    INSERT INTO #map VALUES (N'D010301', N'D010320');
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D010330')
    INSERT INTO #map VALUES (N'D010301', N'D010330');

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM #map)
BEGIN
    DECLARE @conPerfil bit = CASE WHEN COL_LENGTH(N'dbo.ALFACORE_TAREAS_WEB', N'IdPerfil') IS NULL THEN 0 ELSE 1 END;
    DECLARE @sql nvarchar(max) = N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion'
        + CASE WHEN @conPerfil = 1 THEN N', IdPerfil' ELSE N'' END + N')
    SELECT DISTINCT LTRIM(RTRIM(t.Usuario)), LTRIM(RTRIM(t.Sistema)), m.Nueva, GETDATE(), N''SYSTEM'''
        + CASE WHEN @conPerfil = 1 THEN N', t.IdPerfil' ELSE N'' END + N'
    FROM dbo.ALFACORE_TAREAS_WEB t
    JOIN #map m ON UPPER(LTRIM(RTRIM(t.Clave))) = m.Origen
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(t.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(t.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave)))   = m.Nueva);';
    EXEC sys.sp_executesql @sql;
END

IF OBJECT_ID(N'dbo.ALFACORE_PERFILES_WEB_CLAVES', N'U') IS NOT NULL AND EXISTS (SELECT 1 FROM #map)
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_PERFILES_WEB_CLAVES (IdPerfil, Clave)
    SELECT DISTINCT c.IdPerfil, m.Nueva
    FROM dbo.ALFACORE_PERFILES_WEB_CLAVES c
    JOIN #map m ON UPPER(LTRIM(RTRIM(c.Clave))) = m.Origen
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_PERFILES_WEB_CLAVES x
                      WHERE x.IdPerfil = c.IdPerfil AND UPPER(LTRIM(RTRIM(x.Clave))) = m.Nueva);';
DROP TABLE #map;
GO

-- 2) Menú.
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D0103') RETURN;

EXEC sys.sp_executesql N'
DECLARE @m TABLE (Clave nvarchar(50), Nombre nvarchar(150), Ruta nvarchar(200), Componente nvarchar(100), Orden int);
INSERT INTO @m VALUES
 (N''D010320'', N''Motivos de venta'',  N''/archivos/motivos-venta'',  N''ArchivosMotivosVenta'',  10320),
 (N''D010330'', N''Motivos de compra'', N''/archivos/motivos-compra'', N''ArchivosMotivosCompra'', 10330);

INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
SELECT N''ALFA'', m.Clave, N''D0103'', m.Nombre, m.Ruta, m.Componente, N''bi-diagram-3'', 1, m.Orden, 0
FROM @m m
WHERE NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB w WHERE w.Menu = N''ALFA'' AND w.Clave = m.Clave);

UPDATE w SET w.PadreClave = N''D0103'', w.NombreWeb = m.Nombre, w.RutaWeb = m.Ruta, w.Componente = m.Componente,
             w.Icono = N''bi-diagram-3'', w.HabilitadoWeb = 1, w.OrdenWeb = m.Orden
FROM dbo.ALFACORE_MENU_WEB w JOIN @m m ON m.Clave = w.Clave
WHERE w.Menu = N''ALFA'';';
GO
