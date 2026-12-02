-- POS: la clave de autorización se separa por motivo.
--   TPV_ClaveCancelar         cancelar la venta, vaciar el carrito, cerrar la facturación (ya existía)
--   TPV_ClaveCantidadNegativa cargar una cantidad negativa (antes usaba TPV_ClaveCancelar)
--   TPV_ClaveNotaCredito      emitir una nota de crédito NC / NCFP
-- Idempotente: solo inserta lo que falta y nunca pisa un valor ya configurado. Para no cambiar el comportamiento actual,
-- la clave de cantidad negativa nace con el valor que ya tenía TPV_ClaveCancelar (vacía si no había ninguna).
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'TPV_CLAVECANTIDADNEGATIVA')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (
        ISNULL((SELECT TOP (1) GRUPO FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'TPV_CLAVECANCELAR'), N'PUNTOVENTA'),
        N'TPV_ClaveCantidadNegativa',
        ISNULL((SELECT TOP (1) VALOR FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'TPV_CLAVECANCELAR'), N''),
        N'POS: clave de autorización para cargar una cantidad negativa. Vacía = no pide clave.',
        GETDATE());
GO

IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'TPV_CLAVENOTACREDITO')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (
        ISNULL((SELECT TOP (1) GRUPO FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'TPV_CLAVECANCELAR'), N'PUNTOVENTA'),
        N'TPV_ClaveNotaCredito', N'',
        N'POS: clave de autorización para emitir una nota de crédito (NC o NCFP). Vacía = no pide clave.',
        GETDATE());
GO
