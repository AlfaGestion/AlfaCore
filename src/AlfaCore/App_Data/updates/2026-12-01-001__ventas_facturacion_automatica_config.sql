-- Clientes > vista Facturación automática por cliente: tarjeta «Sin aumento».
-- Meses sin cambio de importe a partir de los cuales un abono se considera desactualizado.
-- Idempotente: solo inserta la clave si no existe; nunca pisa un valor ya configurado.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'FACTAUTO-MESES-SIN-AUMENTO')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'VENTAS-FACTURACION', N'FACTAUTO-MESES-SIN-AUMENTO', N'6', N'Facturación automática: meses sin cambio de importe para marcar un abono como desactualizado (tarjeta Sin aumento de la vista de clientes).', GETDATE());
GO

-- Mail de facturación: vigencia (días) del enlace personal al Portal Cliente de la marca <PORTAL>.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'VENTAS-MAIL-PORTAL-DIAS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'VENTAS', N'VENTAS-MAIL-PORTAL-DIAS', N'30', N'Mail de facturación: días de vigencia del enlace personal al Portal Cliente (marca <PORTAL>), de 1 a 90.', GETDATE());
GO
