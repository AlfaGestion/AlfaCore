/*
    2026-12-09 · Consultas con IA pasa a llamarse Asistente IA y puede hacer tareas.

    El Asistente IA prepara tareas que cambian datos (cambio de precios por lote, alta de articulos). No hace nada solo:
    la tarea queda en la respuesta como pendiente, con la vista previa, y se ejecuta cuando el usuario toca Confirmar,
    con las mismas rutinas que la pantalla de Articulos. La tarea queda guardada en CONSULTAS_IA_MENSAJE.HerramientasJson.

    Permiso por usuario: CONSULTAS_IA_USUARIO.HaceTareas (sin fila: el administrador del sistema). Ademas tiene que ver
    Archivos > Maestros > Articulos en su menu.

    Menu web: el modulo D-WEB-CONSULTAS-IA se muestra como "Asistente IA" (la clave, la ruta y el modulo contratable
    CONSULTAS_IA no cambian).

    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.CONSULTAS_IA_USUARIO', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.CONSULTAS_IA_USUARIO', N'HaceTareas') IS NULL
    ALTER TABLE dbo.CONSULTAS_IA_USUARIO ADD HaceTareas bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_USUARIO_HaceTareas DEFAULT (0);
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NOT NULL
EXEC sys.sp_executesql N'
UPDATE dbo.ALFACORE_MENU_WEB
SET NombreWeb = N''Asistente IA'',
    Observacion = N''Asistente con IA: responde preguntas sobre ventas, compras, stock y deudas, y prepara tareas (precios, alta de articulos) que el usuario confirma.''
WHERE Menu = N''ALFA'' AND Clave = N''D-WEB-CONSULTAS-IA'';

UPDATE dbo.ALFACORE_MENU_WEB
SET NombreWeb = N''Configurar Asistente IA''
WHERE Menu = N''ALFA'' AND Clave = N''D-WEB-CONSULTAS-IA-CONFIG'';';
GO
