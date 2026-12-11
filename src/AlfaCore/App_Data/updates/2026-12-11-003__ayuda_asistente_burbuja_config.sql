/*
    Asistente Alfa: burbuja de ayuda flotante (2026-12-11).
    Claves de TA_CONFIGURACION, grupo AYUDA. Solo se insertan si faltan (nunca se pisan valores cargados):
    - AYUDA_BURBUJA_HABILITADA = S   (N la apaga en toda la base)
    - AYUDA_BURBUJA_RUTAS_OCULTAS = /ventas/punto-venta;/conversaciones   (pantallas sin burbuja, separadas por ;)
    - AYUDA_SOPORTE_WHATSAPP = (vacío)   (número de WhatsApp de soporte, con código de país, solo dígitos;
      vacío: "Hablar con soporte" sólo indica que se comuniquen por los canales de siempre)
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_BURBUJA_HABILITADA')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_BURBUJA_HABILITADA', N'S', N'AYUDA', GETDATE(), GETDATE());
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_BURBUJA_RUTAS_OCULTAS')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_BURBUJA_RUTAS_OCULTAS', N'/ventas/punto-venta;/conversaciones', N'AYUDA', GETDATE(), GETDATE());
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_SOPORTE_WHATSAPP')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_SOPORTE_WHATSAPP', N'', N'AYUDA', GETDATE(), GETDATE());
GO
