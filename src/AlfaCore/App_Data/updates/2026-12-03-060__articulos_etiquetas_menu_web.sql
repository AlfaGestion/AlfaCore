SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010115-WEB-ETIQUETAS'')
    INSERT dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D010115-WEB-ETIQUETAS'', N''D010115'', N''Etiquetas'', N''/articulos/etiquetas'',
            N''ArticulosEtiquetas'', N''bi-upc-scan'', 1, 10118, 0);

IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010115-WEB-ETIQUETAS-CONFIG'')
    INSERT dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D010115-WEB-ETIQUETAS-CONFIG'', N''D010115-WEB-ETIQUETAS'', N''Configurar modelos de etiquetas'',
            NULL, NULL, N''bi-sliders'', 1, 10119, 0);

UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010115'', NombreWeb = N''Etiquetas'', RutaWeb = N''/articulos/etiquetas'',
    Componente = N''ArticulosEtiquetas'', Icono = N''bi-upc-scan'', HabilitadoWeb = 1, OrdenWeb = 10118
WHERE Menu = N''ALFA'' AND Clave = N''D010115-WEB-ETIQUETAS'';

UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010115-WEB-ETIQUETAS'', NombreWeb = N''Configurar modelos de etiquetas'', RutaWeb = NULL,
    Componente = NULL, Icono = N''bi-sliders'', HabilitadoWeb = 1, OrdenWeb = 10119
WHERE Menu = N''ALFA'' AND Clave = N''D010115-WEB-ETIQUETAS-CONFIG'';';

-- Los usuarios restringidos que ya tienen Artículos reciben el permiso de imprimir.
-- El de configurar es de asignación explícita en Autorización de tareas.
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    INSERT dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(t.Usuario)), LTRIM(RTRIM(t.Sistema)), N'D010115-WEB-ETIQUETAS', GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB t
    WHERE UPPER(LTRIM(RTRIM(t.Clave))) = N'D010115'
      AND NOT EXISTS (
          SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
          WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(t.Usuario)))
            AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(t.Sistema)))
            AND UPPER(LTRIM(RTRIM(x.Clave))) = N'D010115-WEB-ETIQUETAS'
      );
