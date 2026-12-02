-- Stock: la Carga de ventas y la Carga de compras pueden descargar los insumos de la fórmula (PE) como el legacy
-- (ClsCmnCptes.ActualizaStock / ProcesaInsumos). Nacen en NO para activarlas circuito por circuito después de probarlas.
-- Idempotente: solo inserta la clave si no existe; nunca pisa un valor ya configurado.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'STOCK_INSUMOS_CARGA_VENTAS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'STOCK', N'STOCK_INSUMOS_CARGA_VENTAS', N'NO', N'Carga de ventas: SI = al facturar descarga también los insumos de la fórmula de cada artículo en un PE (como el legacy). NO = no los descarga.', GETDATE());
GO

IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'STOCK_INSUMOS_CARGA_COMPRAS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'STOCK', N'STOCK_INSUMOS_CARGA_COMPRAS', N'NO', N'Carga de compras: SI = al registrar una factura o remito de mercadería ingresa también los insumos de la fórmula de cada artículo en un PE (como el legacy). NO = no los ingresa.', GETDATE());
GO
