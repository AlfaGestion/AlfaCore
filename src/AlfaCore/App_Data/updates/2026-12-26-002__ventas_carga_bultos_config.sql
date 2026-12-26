-- Carga de comprobantes de ventas: bultos como el legacy.
-- CARGA-VENTAS-PIDE-BULTOS: SI = la fila de ingreso pasa por los bultos en cualquier artículo (vacío = automático). NO = solo si el artículo pide equivalencia.
-- CARGA-VENTAS-BULTOS-IGUAL-CANTIDAD: SI = sin equivalencia en BL (S_TA_EQUIV) los bultos toman la misma cantidad.
IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'CARGA-VENTAS-PIDE-BULTOS')
        INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'VENTAS', N'CARGA-VENTAS-PIDE-BULTOS', N'NO', GETDATE());
    IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'CARGA-VENTAS-BULTOS-IGUAL-CANTIDAD')
        INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'VENTAS', N'CARGA-VENTAS-BULTOS-IGUAL-CANTIDAD', N'SI', GETDATE());
END
GO
