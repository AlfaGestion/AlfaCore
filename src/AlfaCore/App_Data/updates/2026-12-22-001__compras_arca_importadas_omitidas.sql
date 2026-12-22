-- Compras: marca de "omitida" para los comprobantes importados de ARCA que no se van a completar con su detalle.
-- La compra y su asiento no se tocan: solo dejan de figurar en «Desde Recepción > Importados de ARCA pendientes». Idempotente.
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_COMPRA_ARCA_OMITIDA', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ALFACORE_COMPRA_ARCA_OMITIDA
    (
        CompraId int NOT NULL CONSTRAINT PK_ALFACORE_COMPRA_ARCA_OMITIDA PRIMARY KEY,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_COMPRA_ARCA_OMITIDA_Fecha DEFAULT (GETDATE()),
        Usuario nvarchar(50) NOT NULL CONSTRAINT DF_ALFACORE_COMPRA_ARCA_OMITIDA_Usuario DEFAULT (N'')
    );
END
GO
