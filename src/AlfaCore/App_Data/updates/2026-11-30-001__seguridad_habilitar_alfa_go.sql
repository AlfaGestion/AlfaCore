-- Agrega el permiso explícito "Habilitar Alfa GO" a Seguridad > Autorización de tareas.
-- No se asigna a ningún usuario automáticamente: debe habilitarse de forma expresa.
-- Idempotente y sin escrituras sobre TA_MENU ni TA_TAREAS.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

-- 1. Guardia: bases que todavía no tienen menú web no pueden instalar este permiso.
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL
    RETURN;

-- 2. Columnas necesarias en bases antiguas.
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD DescripcionWeb nvarchar(300) NULL;
GO

-- 3. Alta idempotente de la acción bajo Archivos > Seguridad (D0150).
IF NOT EXISTS (
    SELECT 1
    FROM dbo.ALFACORE_MENU_WEB
    WHERE UPPER(LTRIM(RTRIM(Clave))) = N'D015-WEB-ALFAGO'
)
BEGIN
    INSERT INTO dbo.ALFACORE_MENU_WEB
        (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono,
         HabilitadoWeb, OrdenWeb, EsFavoritoDefault, DescripcionWeb)
    VALUES
        (N'ALFA', N'D015-WEB-ALFAGO', N'D0150', N'Habilitar Alfa GO', NULL, NULL,
         N'bi-box-arrow-up-right', 1, 15005, 0,
         N'Permite que el usuario utilice Alfa GO. Se da solo si se tilda.');
END;
GO

-- 4. Actualización idempotente de la opción existente.
UPDATE dbo.ALFACORE_MENU_WEB
SET Menu = N'ALFA',
    PadreClave = N'D0150',
    NombreWeb = N'Habilitar Alfa GO',
    RutaWeb = NULL,
    Componente = NULL,
    Icono = N'bi-box-arrow-up-right',
    HabilitadoWeb = 1,
    OrdenWeb = 15005,
    EsFavoritoDefault = 0,
    DescripcionWeb = N'Permite que el usuario utilice Alfa GO. Se da solo si se tilda.'
WHERE UPPER(LTRIM(RTRIM(Clave))) = N'D015-WEB-ALFAGO';
GO

-- 5. Es un permiso explícito: no se da automáticamente a usuarios restringidos ni a todos.
