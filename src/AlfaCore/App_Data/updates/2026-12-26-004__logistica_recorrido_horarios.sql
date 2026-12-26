/*
    2026-12-26 · Logística web: armado automático del recorrido de una guía de carga.
    1. ALFACORE_LOGISTICA_ENTREGA y ALFACORE_LOGISTICA_ENTREGA_HORARIO: minutos de descarga, indicaciones y horarios en que recibe cada
       domicilio de entrega. Día 1 = lunes … 7 = domingo; las horas van en minutos desde la medianoche. Sin horarios, recibe siempre.
    2. Hora de salida en el recorrido y en la salida habitual, y paradas fijas (no se mueven al armar el recorrido).
    Requiere 2026-12-26-003. No modifica tablas del Alfa Gestión. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_ENTREGA', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_ENTREGA (
        Cuenta nvarchar(15) NOT NULL,
        ClaveDomicilio nvarchar(110) NOT NULL,
        Minutos smallint NULL,
        Indicaciones nvarchar(200) NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_ENTREGA_FechaHora DEFAULT (GETDATE()),
        CONSTRAINT PK_ALFACORE_LOGISTICA_ENTREGA PRIMARY KEY (Cuenta, ClaveDomicilio)
    );

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_ENTREGA_HORARIO', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_ENTREGA_HORARIO (
        Cuenta nvarchar(15) NOT NULL,
        ClaveDomicilio nvarchar(110) NOT NULL,
        Dia tinyint NOT NULL,
        Desde smallint NOT NULL,
        Hasta smallint NOT NULL,
        CONSTRAINT PK_ALFACORE_LOGISTICA_ENTREGA_HORARIO PRIMARY KEY (Cuenta, ClaveDomicilio, Dia, Desde)
    );

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_RECORRIDO', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ALFACORE_LOGISTICA_RECORRIDO', N'HoraSalida') IS NULL
    ALTER TABLE dbo.ALFACORE_LOGISTICA_RECORRIDO ADD HoraSalida smallint NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_RECORRIDO_HoraSalida DEFAULT (480);
IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_SALIDA', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ALFACORE_LOGISTICA_SALIDA', N'HoraSalida') IS NULL
    ALTER TABLE dbo.ALFACORE_LOGISTICA_SALIDA ADD HoraSalida smallint NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_SALIDA_HoraSalida DEFAULT (480);
IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA', N'Fija') IS NULL
    ALTER TABLE dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA ADD Fija bit NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_RECORRIDO_PARADA_Fija DEFAULT (0);
