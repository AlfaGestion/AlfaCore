/*
    Plantillas básicas de WhatsApp (2026-12-29): al conectar un número nuevo se crean y se mandan a aprobar a Meta solas.
    Clave nueva de TA_CONFIGURACION, grupo CONVERSACIONES. Solo se inserta si falta (nunca se pisa el valor cargado):
    - CONV_PLANTILLAS_INICIALES_AUTO = S    (N: no crearlas solas; el botón de la pantalla y Alfi siguen andando)
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'CONV_PLANTILLAS_INICIALES_AUTO')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'CONV_PLANTILLAS_INICIALES_AUTO', N'S', N'CONVERSACIONES', GETDATE(), GETDATE());
GO
