SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA', N'U') IS NULL
    RETURN;
GO

-- Nuevos valores por defecto de las cantidades rápidas del panel de ingreso rápido: 0,25 · 0,5 · 1 · 6 · 12
-- (la sexta queda en 0 = no se muestra). Solo se cambian los puntos de venta que siguen con los valores
-- originales (0,1 · 0,25 · 0,5 · 1 · 6 · 12): una configuración que el usuario ya personalizó no se toca.
IF COL_LENGTH(N'dbo.POS_PUNTOVENTA', N'GOUR_CANTIDAD6') IS NOT NULL
UPDATE dbo.POS_PUNTOVENTA
SET GOUR_CANTIDAD1 = 0.25,
    GOUR_CANTIDAD2 = 0.5,
    GOUR_CANTIDAD3 = 1,
    GOUR_CANTIDAD4 = 6,
    GOUR_CANTIDAD5 = 12,
    GOUR_CANTIDAD6 = 0
WHERE GOUR_CANTIDAD1 = 0.1 AND GOUR_CANTIDAD2 = 0.25 AND GOUR_CANTIDAD3 = 0.5
  AND GOUR_CANTIDAD4 = 1 AND GOUR_CANTIDAD5 = 6 AND GOUR_CANTIDAD6 = 12;
GO
