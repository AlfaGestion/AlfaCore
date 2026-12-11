-- Stock > Reportes > Consumo vs mínimo: días de consumo que debería cubrir el stock mínimo sugerido.
-- Mínimo sugerido = consumo promedio diario x esta cantidad de días (por defecto 1: lo que se vende en un día).
-- Idempotente: solo inserta la clave si no existe; nunca pisa un valor ya configurado.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'STOCK_DIAS_COBERTURA_MINIMO')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'STOCK', N'STOCK_DIAS_COBERTURA_MINIMO', N'1', N'Reporte Consumo vs mínimo: días de consumo que debería cubrir el stock mínimo sugerido (consumo promedio diario x días). Por defecto 1.', GETDATE());
GO
