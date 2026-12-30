-- Importar listas y artículos (/costos): aplicación como Interface_Art de Alfa Gestión.
--  - IA_Costos_Importacion_CAB.Transmision: número de transmisión tipo 'P' (MV_Transmisiones) con el que se aplicó el lote;
--    sirve para anular exacto desde la foto de precios (V_MV_PreciosSnapshot).
--  - V_MV_PreciosSnapshot: foto de precios previa por transmisión. Mismo diseño que crea Interface_Art, así el Anular del legacy
--    y el de la web se entienden entre sí. Solo se crea si no existe.
-- Idempotente. No toca menú ni permisos.
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.IA_Costos_Importacion_CAB', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.IA_Costos_Importacion_CAB', N'Transmision') IS NULL
    EXEC sys.sp_executesql N'ALTER TABLE dbo.IA_Costos_Importacion_CAB ADD Transmision INT NULL;';

IF OBJECT_ID(N'dbo.V_MV_PreciosSnapshot', N'U') IS NULL
BEGIN
    EXEC sys.sp_executesql N'
    CREATE TABLE dbo.V_MV_PreciosSnapshot (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_V_MV_PreciosSnapshot PRIMARY KEY,
        Transmision INT NOT NULL,
        FechaHora DATETIME NOT NULL CONSTRAINT DF_V_MV_PreciosSnapshot_FechaHora DEFAULT (GETDATE()),
        IdArticulo NVARCHAR(25) NOT NULL,
        IdLista NVARCHAR(4) NOT NULL,
        TipoLista NVARCHAR(4) NOT NULL,
        Costo MONEY NULL, Impuestos MONEY NULL,
        Precio1 MONEY NULL, Precio2 MONEY NULL, Precio3 MONEY NULL, Precio4 MONEY NULL,
        Precio5 MONEY NULL, Precio6 MONEY NULL, Precio7 MONEY NULL, Precio8 MONEY NULL,
        Utilidad FLOAT NULL, TasaIVA FLOAT NULL, FhUltimoCosto DATETIME NULL, Usuario NVARCHAR(50) NULL);
    CREATE INDEX IX_V_MV_PreciosSnapshot_Transmision ON dbo.V_MV_PreciosSnapshot (Transmision, IdArticulo);';
END
