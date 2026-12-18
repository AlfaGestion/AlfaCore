-- Registra Familias de artículos en el editor de Tablas de referencia (Archivos > Tablas).
-- Los datos siguen en V_TA_FAMILIAS (la del Alfa Gestión). Idempotente.
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_TABLAS_REFERENCIA', N'U') IS NULL OR OBJECT_ID(N'dbo.V_TA_FAMILIAS', N'U') IS NULL RETURN;

IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TABLAS_REFERENCIA WHERE Clave = N'FAMILIAS')
    INSERT INTO dbo.ALFACORE_TABLAS_REFERENCIA
        (Clave, NombreVisible, TablaFisica, ColumnaId, ColumnaCodigo, ColumnaDescripcion, ColumnaColor, Orden)
    VALUES
        (N'FAMILIAS', N'Familias de artículos', N'V_TA_FAMILIAS', N'IdFamilia', N'IdFamilia', N'Descripcion', NULL, 3);
GO
