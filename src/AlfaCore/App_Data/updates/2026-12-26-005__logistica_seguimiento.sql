/*
    2026-12-26 · Logística web: seguimiento del reparto (el chofer marca las entregas desde el celular en /{empresa}/reparto/{clave}).
    1. ALFACORE_LOGISTICA_SEGUIMIENTO: una fila por guía compartida con el chofer: cuándo salió, cuándo terminó y su última posición.
       Id es la referencia del enlace público (ALFA_CENTRAL.dbo.ALFA_PUBLIC_LINK, tipo REPARTO).
    2. ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA: cómo le fue en cada parada. Estado: E entregada, P entregada en parte, N no entregada,
       vacío si el chofer deshizo la marca.
    Requiere 2026-12-26-003. No modifica tablas del Alfa Gestión. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_SEGUIMIENTO', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ALFACORE_LOGISTICA_SEGUIMIENTO PRIMARY KEY,
        IdComprobante nvarchar(13) NOT NULL CONSTRAINT UQ_ALFACORE_LOGISTICA_SEGUIMIENTO UNIQUE,
        Inicio datetime NULL,
        Fin datetime NULL,
        Latitud float NULL,
        Longitud float NULL,
        PrecisionMetros int NULL,
        PosicionFecha datetime NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_SEGUIMIENTO_FechaHora DEFAULT (GETDATE())
    );

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA (
        IdComprobante nvarchar(13) NOT NULL,
        Cuenta nvarchar(15) NOT NULL,
        ClaveDomicilio nvarchar(110) NOT NULL,
        Estado nvarchar(1) NOT NULL,
        Motivo nvarchar(60) NOT NULL,
        Recibio nvarchar(60) NOT NULL,
        Observacion nvarchar(200) NOT NULL,
        Latitud float NULL,
        Longitud float NULL,
        PrecisionMetros int NULL,
        FechaHora datetime NOT NULL,
        CONSTRAINT PK_ALFACORE_LOGISTICA_SEGUIMIENTO_ENTREGA PRIMARY KEY (IdComprobante, Cuenta, ClaveDomicilio)
    );
