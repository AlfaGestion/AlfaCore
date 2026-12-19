SET NOCOUNT ON;

-- Opciones de pantalla por punto de venta: teclado al costado del ticket, renglones compactos
-- y remitos pendientes solo del día. Todas apagadas: cada puesto sigue igual hasta que se activen.
IF OBJECT_ID(N'dbo.POS_PUNTOVENTA', N'U') IS NULL
    RETURN;

IF COL_LENGTH(N'dbo.POS_PUNTOVENTA', N'TECLADO_AL_COSTADO') IS NULL
    ALTER TABLE dbo.POS_PUNTOVENTA ADD TECLADO_AL_COSTADO bit NULL;

IF COL_LENGTH(N'dbo.POS_PUNTOVENTA', N'TICKET_COMPACTO') IS NULL
    ALTER TABLE dbo.POS_PUNTOVENTA ADD TICKET_COMPACTO bit NULL;

IF COL_LENGTH(N'dbo.POS_PUNTOVENTA', N'REMITOS_SOLO_DIA') IS NULL
    ALTER TABLE dbo.POS_PUNTOVENTA ADD REMITOS_SOLO_DIA bit NULL;
