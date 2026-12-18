-- Recordatorios de Alfi en la charla (2026-12-17): el aviso ("Te recuerdo: ...") y lo que marca el usuario (Listo, posponer)
-- quedan como mensajes de la conversación donde se pidió el recordatorio. Idempotente; compatible con nivel 80/100.
IF OBJECT_ID(N'dbo.ALFACORE_RECORDATORIOS', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ALFACORE_RECORDATORIOS', N'IdConversacionIa') IS NULL
    ALTER TABLE dbo.ALFACORE_RECORDATORIOS ADD IdConversacionIa int NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_RECORDATORIOS', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ALFACORE_RECORDATORIOS', N'AvisoEnCharla') IS NULL
    ALTER TABLE dbo.ALFACORE_RECORDATORIOS ADD AvisoEnCharla bit NOT NULL CONSTRAINT DF_ALFACORE_RECORDATORIOS_AvisoEnCharla DEFAULT (0);
GO
