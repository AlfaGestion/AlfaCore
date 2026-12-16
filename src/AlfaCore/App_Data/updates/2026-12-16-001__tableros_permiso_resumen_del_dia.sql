/*
    2026-12-16 · Franja "Hoy" del Inicio: permiso "Ver resumen del día" bajo Tableros.
    Es una acción sin ruta (no es una entrada del menú). Los administradores lo tienen por defecto
    (lo resuelve PermissionService con TA_USUARIOS.Administrador), así que no se cargan permisos acá.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD DescripcionWeb nvarchar(300) NULL;
GO
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''DTABLEROS-WEB-RESUMEN-DIA'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, DescripcionWeb)
    VALUES (N''ALFA'', N''DTABLEROS-WEB-RESUMEN-DIA'', N''DTABLEROS'', N''Ver resumen del día'', NULL, NULL, N''bi-speedometer2'', 1, 1, 0,
            N''Muestra en el Inicio lo vendido y cobrado hoy, el efectivo en caja y los artículos para reponer.'');';
