-- Compras: cuenta contable del descuento general de la carga de comprobantes (/compras/carga).
-- Vacía: el descuento se acredita a la cuenta de compra del motivo (V_TA_INPUT_COMPRAS.C_CFI_CTACPRA).
-- Idempotente: solo inserta la clave si no existe; nunca pisa un valor ya configurado.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'COMPRAS-CUENTA-DESCUENTO')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'COMPRAS', N'COMPRAS-CUENTA-DESCUENTO', N'', N'Cuenta contable del descuento general en la carga de compras. Vacío: se acredita la cuenta de compra del motivo.', GETDATE());
GO
