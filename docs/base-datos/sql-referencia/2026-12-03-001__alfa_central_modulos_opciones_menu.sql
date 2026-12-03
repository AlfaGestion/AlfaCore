-- AlfaCore lo aplica en la conexión ALFA_CENTRAL al guardar opciones por primera vez.
-- También se puede ejecutar a mano en ALFA_CENTRAL.
-- Las raíces históricas siguen en dbo.Modulos.MenuKeyRaiz.
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.Modulos', N'U') IS NULL
    THROW 50000, N'La base central debe tener instalado el catálogo de módulos.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @Bloqueo int;
    EXEC @Bloqueo = sys.sp_getapplock
        @Resource = N'AlfaCore.ModulosOpcionesMenu',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 15000;

    IF @Bloqueo < 0
        THROW 50001, N'No se pudo obtener el bloqueo para actualizar las opciones de menú.', 1;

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

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
