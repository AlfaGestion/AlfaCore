SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA', N'U') IS NULL
    RETURN;

-- Muestra u oculta la etiqueta "Oferta $..." sobre los artículos del punto de venta.
-- El precio de oferta se sigue cobrando igual: solo cambia lo que se ve en el mosaico.
IF COL_LENGTH(N'dbo.POS_PUNTOVENTA', N'MOSTRAR_BADGE_OFERTA') IS NULL
    ALTER TABLE dbo.POS_PUNTOVENTA ADD MOSTRAR_BADGE_OFERTA bit NOT NULL
        CONSTRAINT DF_POS_PUNTOVENTA_MOSTRAR_BADGE_OFERTA DEFAULT (1);
GO
