/*
    2026-12-12 · El tablero D60-PEDIDOS pasa a llamarse «Preparación de pedidos», para no confundirlo con la carga de
    notas de pedido. Solo cambia el texto del menú web: la clave, la ruta y los permisos quedan igual.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL RETURN;

EXEC sys.sp_executesql N'
UPDATE dbo.ALFACORE_MENU_WEB SET NombreWeb = N''Preparación de pedidos''
WHERE Menu = N''ALFA'' AND Clave = N''D60-PEDIDOS'';';
