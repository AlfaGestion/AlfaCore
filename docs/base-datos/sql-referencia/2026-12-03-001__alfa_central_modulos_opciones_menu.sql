-- Ejecutar en ALFA_CENTRAL antes de guardar opciones de menú en los módulos comerciales.
-- Las raíces históricas siguen en dbo.Modulos.MenuKeyRaiz.
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.Modulos', N'U') IS NULL
    THROW 50000, N'La base central debe tener instalado el catálogo de módulos.', 1;

IF OBJECT_ID(N'dbo.ModulosOpcionesMenu', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ModulosOpcionesMenu
    (
        IdModulo int NOT NULL,
        Clave nvarchar(100) NOT NULL,
        CONSTRAINT PK_ModulosOpcionesMenu PRIMARY KEY (IdModulo, Clave),
        CONSTRAINT FK_ModulosOpcionesMenu_Modulos FOREIGN KEY (IdModulo) REFERENCES dbo.Modulos(Id)
    );
END;
