-- Sectores de producción pasa a ser una tabla de referencia más: Archivos > Tablas (antes en Stock).
-- Conserva la clave D80-PRODSECTOR (y con ella los permisos). Quien la tiene recibe también los grupos D01 y D0103.
-- Solo menú/permisos web. Idempotente. Compatible con compatibility level 80/100.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D0103') RETURN;

EXEC sys.sp_executesql N'
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D0103'', RutaWeb = N''/archivos/sectores-produccion'', OrdenWeb = 10360
WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODSECTOR'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
BEGIN
    DECLARE @conPerfil bit = CASE WHEN COL_LENGTH(N'dbo.ALFACORE_TAREAS_WEB', N'IdPerfil') IS NULL THEN 0 ELSE 1 END;
    DECLARE @sql nvarchar(max) = N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion'
        + CASE WHEN @conPerfil = 1 THEN N', IdPerfil' ELSE N'' END + N')
    SELECT DISTINCT LTRIM(RTRIM(t.Usuario)), LTRIM(RTRIM(t.Sistema)), g.Clave, GETDATE(), N''SYSTEM'''
        + CASE WHEN @conPerfil = 1 THEN N', t.IdPerfil' ELSE N'' END + N'
    FROM dbo.ALFACORE_TAREAS_WEB t
    CROSS JOIN (SELECT N''D01'' AS Clave UNION ALL SELECT N''D0103'') g
    WHERE UPPER(LTRIM(RTRIM(t.Clave))) = N''D80-PRODSECTOR''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(t.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(t.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave)))   = g.Clave);';
    EXEC sys.sp_executesql @sql;
END

IF OBJECT_ID(N'dbo.ALFACORE_PERFILES_WEB_CLAVES', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_PERFILES_WEB_CLAVES (IdPerfil, Clave)
    SELECT DISTINCT c.IdPerfil, g.Clave
    FROM dbo.ALFACORE_PERFILES_WEB_CLAVES c
    CROSS JOIN (SELECT N''D01'' AS Clave UNION ALL SELECT N''D0103'') g
    WHERE UPPER(LTRIM(RTRIM(c.Clave))) = N''D80-PRODSECTOR''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_PERFILES_WEB_CLAVES x
                      WHERE x.IdPerfil = c.IdPerfil AND UPPER(LTRIM(RTRIM(x.Clave))) = g.Clave);';
GO
