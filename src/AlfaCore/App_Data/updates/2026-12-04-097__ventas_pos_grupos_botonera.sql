/*
    2026-12-04 · Navegación por grupos y rubros en la botonera táctil, por punto de venta.
    Los grupos son propios de la botonera: no cambian familias, rubros ni artículos. Con la opción apagada
    (valor por defecto) el Punto de Venta navega por rubros como antes. Idempotente.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA_VISTA', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.POS_PUNTOVENTA_VISTA', N'NAVEGAR_GRUPOS') IS NULL
    ALTER TABLE dbo.POS_PUNTOVENTA_VISTA ADD NAVEGAR_GRUPOS bit NOT NULL CONSTRAINT DF_POS_PV_VISTA_GRUPOS DEFAULT (0);
GO

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.POS_PUNTOVENTA_GRUPO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.POS_PUNTOVENTA_GRUPO
    (
        IDPUNTOVENTA int NOT NULL,
        IDGRUPO nvarchar(12) NOT NULL,
        NOMBRE nvarchar(60) NOT NULL,
        COLOR int NULL,                   -- misma codificación que V_TA_Rubros.COLOR
        ORDEN int NOT NULL CONSTRAINT DF_POS_PV_GRUPO_ORDEN DEFAULT (0), -- orden inicial; el de pantalla es el de la botonera
        USUARIO nvarchar(100) NULL,
        FECHAHORA datetime NOT NULL CONSTRAINT DF_POS_PV_GRUPO_FECHA DEFAULT (GETDATE()),
        CONSTRAINT PK_POS_PUNTOVENTA_GRUPO PRIMARY KEY (IDPUNTOVENTA, IDGRUPO)
    );
END;
GO

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.POS_PUNTOVENTA_GRUPO_RUBRO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.POS_PUNTOVENTA_GRUPO_RUBRO
    (
        IDPUNTOVENTA int NOT NULL,
        IDRUBRO nvarchar(50) NOT NULL,    -- un rubro está en un solo grupo del puesto
        IDGRUPO nvarchar(12) NOT NULL,
        CONSTRAINT PK_POS_PUNTOVENTA_GRUPO_RUBRO PRIMARY KEY (IDPUNTOVENTA, IDRUBRO)
    );
END;
GO
