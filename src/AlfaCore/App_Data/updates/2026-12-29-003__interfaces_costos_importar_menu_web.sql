-- Interfaces > Importar listas y artículos: entrada en el menú para la pantalla de Costos (/costos),
-- que importa listas de proveedores (Excel/CSV/TXT), las cruza con los artículos y aplica el lote.
-- Antes solo se llegaba por URL o desde Alfi. Cuelga de Interfaces (D0160), dentro de Archivos.
-- Permiso inicial: quienes ya tienen Importar Comprobantes (D016023) en los permisos web. Solo menú/permisos web. Idempotente.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL RETURN;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''DINTERFACES-COSTOS'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''DINTERFACES-COSTOS'', N''D0160'', N''Importar listas y artículos'', N''/costos'', N''Costos'', N''bi-file-earmark-arrow-up'', 1, 16100, 0);';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Importá la lista de un proveedor (Excel, CSV o TXT), cruzala con los artículos y aplicá el lote de costos.''
    WHERE Menu = N''ALFA'' AND Clave = N''DINTERFACES-COSTOS'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N''DINTERFACES-COSTOS'', GETDATE(), N''SYSTEM''
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N''D016023''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N''DINTERFACES-COSTOS'');';
