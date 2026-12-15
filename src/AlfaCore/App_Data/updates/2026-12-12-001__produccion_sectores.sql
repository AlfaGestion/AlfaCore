/*
    2026-12-12 · Producción: sectores (Panadería, Confitería...).
    1. PROD_RUBRO_SECTOR: sector por defecto de cada rubro. La excepción por artículo sigue en PROD_ARTICULO.Sector. Sin FKs.
    2. Clave PROD_SECTORES (grupo PRODUCCION), solo si falta: lista de sectores separada por punto y coma. Vacía: cada
       cliente carga los suyos desde Stock > Plan de producción > Sectores.
    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_RUBRO_SECTOR', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_RUBRO_SECTOR
    (
        Rubro     nvarchar(20) NOT NULL CONSTRAINT PK_PROD_RUBRO_SECTOR PRIMARY KEY,
        Sector    nvarchar(40) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_PROD_RUBRO_SECTOR_Fecha DEFAULT (GETDATE())
    );
END
GO

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NULL RETURN;

INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion)
SELECT N'PRODUCCION', N'PROD_SECTORES', N'', GETDATE()
WHERE NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION t WHERE UPPER(LTRIM(RTRIM(t.CLAVE))) = N'PROD_SECTORES');
