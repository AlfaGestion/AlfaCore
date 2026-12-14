/*
Cobro de suscripciones por adelantado con link de Mercado Pago.
Ejecutar manualmente contra ALFA_CENTRAL ANTES de publicar AlfaCore (no forma parte de
App_Data/updates). Idempotente. Ver docs/modulos/cobro-suscripciones.md.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH(N'dbo.Planes', N'CobroAdelantado') IS NULL
    ALTER TABLE dbo.Planes ADD CobroAdelantado bit NOT NULL CONSTRAINT DF_Planes_CobroAdelantado DEFAULT (0);
GO

IF COL_LENGTH(N'dbo.Cargos', N'AvisoCargoUtc') IS NULL
    ALTER TABLE dbo.Cargos ADD AvisoCargoUtc datetime NULL;
GO

IF COL_LENGTH(N'dbo.Cargos', N'AvisoVencimientoUtc') IS NULL
    ALTER TABLE dbo.Cargos ADD AvisoVencimientoUtc datetime NULL;
GO

-- Un pago de Mercado Pago se registra una sola vez aunque el aviso llegue repetido.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Pagos_ProviderPaymentId' AND object_id = OBJECT_ID(N'dbo.Pagos'))
    CREATE UNIQUE INDEX UX_Pagos_ProviderPaymentId ON dbo.Pagos (Provider, ProviderPaymentId) WHERE ProviderPaymentId IS NOT NULL;
GO
