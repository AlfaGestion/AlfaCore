/*
Mail de facturación por módulo contratado: a ese mail van los avisos de cobro.
Ejecutar manualmente contra ALFA_CENTRAL antes de publicar. Idempotente.
Ver docs/modulos/cobro-suscripciones.md.
*/
IF COL_LENGTH(N'dbo.ClienteModulos', N'EmailFacturacion') IS NULL
    ALTER TABLE dbo.ClienteModulos ADD EmailFacturacion nvarchar(200) NULL;
GO
