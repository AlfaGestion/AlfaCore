/*
    2026-12-15 · "Dashboard de Ventas" (D6000, Tableros) abría el Punto de Venta (REN-FOR).
    2026-07-02-001 lo dejaba en /ventas, que desde 2026-09-22-006 redirige al selector de puntos de venta;
    2026-10-13-001 lo pasó a /ventas-dashboard, pero en las bases donde los scripts se aplicaron en otro orden
    (salteados que corren tarde) D6000 volvió a /ventas. Solo corrige si quedó en una ruta vieja
    (no pisa una ruta puesta a mano). Idempotente. No escribe TA_MENU. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL
    RETURN;

UPDATE dbo.ALFACORE_MENU_WEB
SET RutaWeb = N'/ventas-dashboard',
    Componente = N'Ventas'
WHERE Menu = N'ALFA'
  AND Clave = N'D6000'
  AND LTRIM(RTRIM(ISNULL(RutaWeb, N''))) IN (N'', N'/ventas', N'/ventas/', N'/ventas/punto-venta', N'/shell/D6000');
