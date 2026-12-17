-- Producción: el promedio de mostrador deja afuera las ventas que salieron de un pedido (valor por defecto del plan). NO = como antes.
IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'PROD_MOSTRADOR_SIN_ENCARGOS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'PRODUCCION', N'PROD_MOSTRADOR_SIN_ENCARGOS', N'SI', GETDATE());
GO
