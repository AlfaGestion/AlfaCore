-- Producción: turno (Mañana / Tarde) en las órdenes de producción. Vacío = sin turno (cuenta como mañana en el plan).
IF OBJECT_ID(N'dbo.PROD_OP', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.PROD_OP', N'Turno') IS NULL
    ALTER TABLE dbo.PROD_OP ADD Turno nvarchar(10) NOT NULL CONSTRAINT DF_PROD_OP_Turno DEFAULT (N'');
GO
