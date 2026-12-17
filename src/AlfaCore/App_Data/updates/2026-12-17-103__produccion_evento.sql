-- Producción: eventos con venta esperada propia (Navidad, Día de la Madre...). Se toma la venta del mismo evento del año anterior más un porcentaje.
IF OBJECT_ID(N'dbo.PROD_EVENTO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_EVENTO (
        IdEvento   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PROD_EVENTO PRIMARY KEY,
        Nombre     nvarchar(80)  NOT NULL,
        Desde      datetime      NOT NULL,
        Hasta      datetime      NOT NULL,
        RefDesde   datetime      NOT NULL,
        Porcentaje decimal(9,2)  NOT NULL CONSTRAINT DF_PROD_EVENTO_Pct DEFAULT (0),
        Activo     bit           NOT NULL CONSTRAINT DF_PROD_EVENTO_Activo DEFAULT (1)
    );
END
GO
