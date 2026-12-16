/*
    Asistente Alfa (2026-12-16): lo que la burbuja recuerda de cada usuario, guardado en la base y no en el navegador
    (antes se perdía al cambiar de computadora): si ya vio la bienvenida, si la escondió, el rubro que eligió,
    las tareas del recorrido que marcó como hechas, los "¿Sabías que…?" que ya vio y los días que entró.
    Una fila por usuario y dato. No guarda nada sensible.

    Claves nuevas de TA_CONFIGURACION, grupo AYUDA. Solo se insertan si faltan (nunca se pisan valores cargados):
    - AYUDA_EMPRESA_EN_USO_COMPROBANTES = 30   (desde cuántos comprobantes de venta y compra la empresa ya usa el
      sistema: entonces la burbuja no ofrece primeros pasos ni pregunta el rubro, y no se abre sola)
    - AYUDA_TIPS_HABILITADOS = S   (N apaga los "¿Sabías que…?" en toda la base)
    - AYUDA_TIPS_CADA_DIAS = 2   (cada cuántos días, como mínimo, se le muestra un "¿Sabías que…?" a cada usuario)
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_AYUDA_USUARIO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFACORE_AYUDA_USUARIO (
        Usuario nvarchar(50) NOT NULL,
        Clave nvarchar(50) NOT NULL,
        Valor nvarchar(2000) NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_AYUDA_USUARIO_FechaHora DEFAULT (GETDATE()),
        CONSTRAINT PK_ALFACORE_AYUDA_USUARIO PRIMARY KEY (Usuario, Clave)
    );
END;
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_EMPRESA_EN_USO_COMPROBANTES')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_EMPRESA_EN_USO_COMPROBANTES', N'30', N'AYUDA', GETDATE(), GETDATE());
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_TIPS_HABILITADOS')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_TIPS_HABILITADOS', N'S', N'AYUDA', GETDATE(), GETDATE());
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_TIPS_CADA_DIAS')
    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    VALUES (N'AYUDA_TIPS_CADA_DIAS', N'2', N'AYUDA', GETDATE(), GETDATE());
GO
