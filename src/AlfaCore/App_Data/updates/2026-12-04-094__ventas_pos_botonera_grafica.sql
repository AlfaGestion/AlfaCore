/*
    2026-12-04 · Distribución gráfica de la botonera táctil del Punto de Venta (rubros y artículos), por punto de venta.
    Solo guarda posiciones: no toca artículos, rubros, precios, stock ni la lista Top (GOUR_TOPVTAS).
    El permiso «Editar botonera» es de asignación explícita en Autorización de tareas.
    No escribe TA_MENU ni TA_TAREAS. Idempotente.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.POS_PUNTOVENTA_BOTON', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.POS_PUNTOVENTA_BOTON
    (
        IDPUNTOVENTA int NOT NULL,
        GRUPO nvarchar(20) NOT NULL,      -- @RUBROS@ (barra de rubros), @TOP@ o el código del rubro
        CODIGO nvarchar(50) NOT NULL,     -- código de rubro o de artículo
        POSICION int NULL,                -- NULL = botón quitado de ese grupo
        AGREGADO bit NOT NULL CONSTRAINT DF_POS_PUNTOVENTA_BOTON_AGREGADO DEFAULT (0), -- puesto a mano
        USUARIO nvarchar(100) NULL,
        FECHAHORA datetime NOT NULL CONSTRAINT DF_POS_PUNTOVENTA_BOTON_FECHA DEFAULT (GETDATE()),
        CONSTRAINT PK_POS_PUNTOVENTA_BOTON PRIMARY KEY (IDPUNTOVENTA, GRUPO, CODIGO)
    );
END;
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D6054-WEB-BOTONERA'')
    INSERT dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D6054-WEB-BOTONERA'', N''D6054'', N''Editar botonera táctil'', NULL, NULL, N''bi-grid-3x3-gap'', 1, 20, 0);

UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D6054'', NombreWeb = N''Editar botonera táctil'', RutaWeb = NULL, Componente = NULL, HabilitadoWeb = 1
WHERE Menu = N''ALFA'' AND Clave = N''D6054-WEB-BOTONERA'';';
