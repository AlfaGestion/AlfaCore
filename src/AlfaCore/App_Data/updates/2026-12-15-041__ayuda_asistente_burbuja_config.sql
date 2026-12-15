/*
    Asistente Alfa: burbuja de ayuda flotante (2026-12-11; 2026-12-14 se muestra también en el punto de venta).
    Claves de TA_CONFIGURACION, grupo AYUDA. Solo se insertan si faltan (nunca se pisan valores cargados):
    - AYUDA_BURBUJA_HABILITADA = S   (N la apaga en toda la base)
    - AYUDA_BURBUJA_RUTAS_OCULTAS = =/conversaciones   (pantallas sin burbuja, separadas por ;. "/x" oculta esa
      pantalla y las de abajo; "=/x" sólo esa: la bandeja de Conversaciones, no su configuración)
    - AYUDA_SOPORTE_WHATSAPP = 5491151480148   (WhatsApp de soporte de AlfaCore, con código de país, solo dígitos;
      se puede cambiar por base. Vacío: "Hablar con soporte" sólo indica que se comuniquen por los canales de siempre.
      Si quedó vacío de la primera versión, se completa; un número cargado a mano no se toca)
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
    VALUES (N'AYUDA_BURBUJA_RUTAS_OCULTAS', N'=/conversaciones', N'AYUDA', GETDATE(), GETDATE());
GO

-- Bases de prueba que tomaron el valor de la primera versión (oculta en punto de venta y en toda Conversaciones):
-- se cambia sólo si sigue exactamente igual (un valor cargado a mano no se toca).
IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
    UPDATE dbo.TA_CONFIGURACION
       SET VALOR = N'=/conversaciones', FechaHora_Modificacion = GETDATE()
     WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_BURBUJA_RUTAS_OCULTAS'
       AND LTRIM(RTRIM(ISNULL(VALOR, N''))) = N'/ventas/punto-venta;/conversaciones';
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_SOPORTE_WHATSAPP')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_SOPORTE_WHATSAPP', N'5491151480148', N'AYUDA', GETDATE(), GETDATE());
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
    UPDATE dbo.TA_CONFIGURACION
       SET VALOR = N'5491151480148', FechaHora_Modificacion = GETDATE()
     WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_SOPORTE_WHATSAPP'
       AND LTRIM(RTRIM(ISNULL(VALOR, N''))) = N'';
GO
