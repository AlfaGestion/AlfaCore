-- Ejecutar manualmente en ALFA_CENTRAL. No colocar en App_Data/updates:
-- el actualizador de AlfaCore ejecuta esos scripts sobre las bases de cada cliente.
-- Alfa GO: habilitación por cliente, configuración por base, usuarios y sesiones persistentes.
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.bases', N'U') IS NULL OR OBJECT_ID(N'dbo.users', N'U') IS NULL
    THROW 51000, 'ABORTADO: esta no parece ALFA_CENTRAL.', 1;

IF OBJECT_ID(N'dbo.ALFAGO_BASE_CONFIG', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFAGO_BASE_CONFIG
    (
        IdBase int NOT NULL CONSTRAINT PK_ALFAGO_BASE_CONFIG PRIMARY KEY,
        Email nvarchar(200) NOT NULL CONSTRAINT DF_ALFAGO_BASE_CONFIG_Email DEFAULT (N''),
        VersionApi nvarchar(50) NOT NULL CONSTRAINT DF_ALFAGO_BASE_CONFIG_VersionApi DEFAULT (N''),
        Ddns nvarchar(250) NOT NULL CONSTRAINT DF_ALFAGO_BASE_CONFIG_Ddns DEFAULT (N''),
        Habilitado bit NOT NULL CONSTRAINT DF_ALFAGO_BASE_CONFIG_Habilitado DEFAULT (0),
        FechaAlta datetime NOT NULL CONSTRAINT DF_ALFAGO_BASE_CONFIG_FechaAlta DEFAULT (GETUTCDATE()),
        FechaModificacion datetime NULL,
        UsuarioModificacion nvarchar(100) NULL
    );
END;

IF OBJECT_ID(N'dbo.ALFAGO_CLIENTE_CONFIG', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFAGO_CLIENTE_CONFIG
    (
        IdCliente nvarchar(50) NOT NULL CONSTRAINT PK_ALFAGO_CLIENTE_CONFIG PRIMARY KEY,
        Habilitado bit NOT NULL CONSTRAINT DF_ALFAGO_CLIENTE_CONFIG_Habilitado DEFAULT (0),
        FechaAlta datetime NOT NULL CONSTRAINT DF_ALFAGO_CLIENTE_CONFIG_FechaAlta DEFAULT (GETUTCDATE()),
        FechaModificacion datetime NULL,
        UsuarioModificacion nvarchar(100) NULL
    );
END;

IF OBJECT_ID(N'dbo.ALFAGO_ACCESO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFAGO_ACCESO
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ALFAGO_ACCESO PRIMARY KEY,
        Email nvarchar(200) NOT NULL,
        IdBase int NOT NULL,
        Activo bit NOT NULL CONSTRAINT DF_ALFAGO_ACCESO_Activo DEFAULT (1),
        FechaAlta datetime NOT NULL CONSTRAINT DF_ALFAGO_ACCESO_FechaAlta DEFAULT (GETUTCDATE()),
        FechaModificacion datetime NULL
    );
    CREATE UNIQUE INDEX UX_ALFAGO_ACCESO_Email_IdBase ON dbo.ALFAGO_ACCESO(Email, IdBase);
END;

-- Un email Alfa GO puede estar habilitado en varias bases del mismo cliente.
-- La asociación única es por email y base.
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ALFAGO_ACCESO') AND name = N'UX_ALFAGO_ACCESO_Email')
    DROP INDEX UX_ALFAGO_ACCESO_Email ON dbo.ALFAGO_ACCESO;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ALFAGO_ACCESO') AND name = N'UX_ALFAGO_ACCESO_Email_IdBase')
    CREATE UNIQUE INDEX UX_ALFAGO_ACCESO_Email_IdBase ON dbo.ALFAGO_ACCESO(Email, IdBase);

IF OBJECT_ID(N'dbo.ALFAGO_SESIONES', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFAGO_SESIONES
    (
        Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ALFAGO_SESIONES PRIMARY KEY,
        TokenHash char(64) NOT NULL,
        Email nvarchar(200) NOT NULL,
        IdCliente nvarchar(50) NOT NULL,
        IdBase int NOT NULL,
        UsuarioLocal nvarchar(100) NOT NULL,
        ExpiraUtc datetime2 NOT NULL,
        CreadaUtc datetime2 NOT NULL CONSTRAINT DF_ALFAGO_SESIONES_CreadaUtc DEFAULT (SYSUTCDATETIME()),
        Revocada bit NOT NULL CONSTRAINT DF_ALFAGO_SESIONES_Revocada DEFAULT (0)
    );
    CREATE UNIQUE INDEX UX_ALFAGO_SESIONES_TokenHash ON dbo.ALFAGO_SESIONES(TokenHash);
    CREATE INDEX IX_ALFAGO_SESIONES_Email ON dbo.ALFAGO_SESIONES(Email, Revocada, ExpiraUtc);
END;

IF COL_LENGTH(N'dbo.ALFAGO_SESIONES', N'SuperAdmin') IS NULL
    ALTER TABLE dbo.ALFAGO_SESIONES ADD SuperAdmin bit NOT NULL CONSTRAINT DF_ALFAGO_SESIONES_SuperAdmin DEFAULT (0);
