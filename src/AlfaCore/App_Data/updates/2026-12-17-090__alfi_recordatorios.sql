/*
    Recordatorios personales de Alfi (2026-12-17): "recordame mañana a las 9 mandarle un mensaje a Carlos".
    Una fila por recordatorio. A la hora indicada el job RecordatoriosHostedService manda la notificación al celular / PC
    (si el usuario las activó) y la burbuja de Alfi lo avisa en pantalla (sonido y movimiento) hasta que lo marque Listo.
    Estados: PENDIENTE (todavía no llegó la hora), AVISADO (ya se mandó la notificación), HECHO, CANCELADO.

    Claves nuevas de TA_CONFIGURACION, grupo AYUDA. Solo se insertan si faltan (nunca se pisan valores cargados):
    - ALFI_RECORDATORIOS_SONIDO = S          (N: la burbuja avisa sin sonido)
    - ALFI_RECORDATORIOS_REVISAR_SEG = 30    (cada cuántos segundos la burbuja abierta revisa si hay alguno vencido)
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_RECORDATORIOS', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFACORE_RECORDATORIOS (
        IdRecordatorio bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ALFACORE_RECORDATORIOS PRIMARY KEY,
        Usuario nvarchar(50) NOT NULL,
        Texto nvarchar(500) NOT NULL,
        FechaHora datetime NOT NULL,
        Estado varchar(15) NOT NULL CONSTRAINT DF_ALFACORE_RECORDATORIOS_Estado DEFAULT ('PENDIENTE'),
        Origen varchar(20) NOT NULL CONSTRAINT DF_ALFACORE_RECORDATORIOS_Origen DEFAULT ('ALFI'),
        FechaHoraAlta datetime NOT NULL CONSTRAINT DF_ALFACORE_RECORDATORIOS_Alta DEFAULT (GETDATE()),
        FechaHoraAviso datetime NULL,
        PushEnviados int NULL,
        FechaHoraCierre datetime NULL
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ALFACORE_RECORDATORIOS_Estado' AND object_id = OBJECT_ID(N'dbo.ALFACORE_RECORDATORIOS'))
    CREATE INDEX IX_ALFACORE_RECORDATORIOS_Estado ON dbo.ALFACORE_RECORDATORIOS (Estado, FechaHora);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ALFACORE_RECORDATORIOS_Usuario' AND object_id = OBJECT_ID(N'dbo.ALFACORE_RECORDATORIOS'))
    CREATE INDEX IX_ALFACORE_RECORDATORIOS_Usuario ON dbo.ALFACORE_RECORDATORIOS (Usuario, Estado, FechaHora);
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'ALFI_RECORDATORIOS_SONIDO')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'ALFI_RECORDATORIOS_SONIDO', N'S', N'AYUDA', GETDATE(), GETDATE());
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'ALFI_RECORDATORIOS_REVISAR_SEG')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'ALFI_RECORDATORIOS_REVISAR_SEG', N'30', N'AYUDA', GETDATE(), GETDATE());
GO
