/*
Conversaciones: transcripción de audios a pedido del operador (botón "Transcribir").
La transcripción es interna (solo la ve el equipo) y se guarda para no pagarla dos veces.
Idempotente.
*/

IF OBJECT_ID(N'dbo.CONV_ADJUNTOS', N'U') IS NULL
    RETURN;

IF COL_LENGTH(N'dbo.CONV_ADJUNTOS', N'Transcripcion') IS NULL
    ALTER TABLE dbo.CONV_ADJUNTOS ADD Transcripcion nvarchar(max) NULL;

IF COL_LENGTH(N'dbo.CONV_ADJUNTOS', N'TranscripcionFecha') IS NULL
    ALTER TABLE dbo.CONV_ADJUNTOS ADD TranscripcionFecha datetime NULL;

IF COL_LENGTH(N'dbo.CONV_ADJUNTOS', N'TranscripcionUsuario') IS NULL
    ALTER TABLE dbo.CONV_ADJUNTOS ADD TranscripcionUsuario nvarchar(100) NULL;
GO
