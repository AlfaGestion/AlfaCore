/*
    2026-12-04 · Consultas con IA: envio de emails.

    El cliente elige en Consultas IA > Configuracion como se mandan (TA_CONFIGURACION CONSULTAS_IA_EMAIL, la graba la pantalla):
      NO     no se mandan emails.
      BOTON  boton "Enviar por email" debajo de cada tabla (el usuario escribe destinatario y mensaje). Es el valor sin configurar.
      IA     el boton y, ademas, la IA puede preparar el email; sale recien cuando el usuario lo revisa y toca Enviar.
    Ademas el usuario necesita el permiso "Envia emails" (CONSULTAS_IA_USUARIO.EnviaEmails; sin fila: el administrador del sistema).

    CONSULTAS_IA_MENSAJE.EmailJson guarda el email que preparo la IA en esa respuesta (pendiente, enviado o descartado).
    Los envios quedan en V_MA_EMAILMOV, el mismo historial de mails del sistema.
    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.CONSULTAS_IA_USUARIO', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.CONSULTAS_IA_USUARIO', N'EnviaEmails') IS NULL
    ALTER TABLE dbo.CONSULTAS_IA_USUARIO ADD EnviaEmails bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_USUARIO_EnviaEmails DEFAULT (0);
GO

IF OBJECT_ID(N'dbo.CONSULTAS_IA_MENSAJE', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.CONSULTAS_IA_MENSAJE', N'EmailJson') IS NULL
    ALTER TABLE dbo.CONSULTAS_IA_MENSAJE ADD EmailJson nvarchar(max) NULL;
GO
