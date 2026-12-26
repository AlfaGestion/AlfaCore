/*
    2026-12-26 · Logística web: recorrido de la guía de carga (/logistica/guias-carga/recorrido).
    1. ALFACORE_LOGISTICA_UBICACION: coordenadas de cada domicilio de entrega de un cliente. Las confirmadas del domicilio principal
       se graban además en MA_CUENTASADIC (X = latitud, Y = longitud), que son las que usa la app de pedidos.
    2. ALFACORE_LOGISTICA_SALIDA: punto de salida habitual de cada unidad de negocio.
    3. ALFACORE_LOGISTICA_RECORRIDO y ALFACORE_LOGISTICA_RECORRIDO_PARADA: salida y orden de entrega de cada guía.
    No modifica tablas del Alfa Gestión. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_UBICACION', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_UBICACION (
        Cuenta nvarchar(15) NOT NULL,
        ClaveDomicilio nvarchar(110) NOT NULL,
        Latitud float NOT NULL,
        Longitud float NOT NULL,
        Confirmada bit NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_UBICACION_FechaHora DEFAULT (GETDATE()),
        CONSTRAINT PK_ALFACORE_LOGISTICA_UBICACION PRIMARY KEY (Cuenta, ClaveDomicilio)
    );

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_SALIDA', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_SALIDA (
        Unidad nvarchar(15) NOT NULL CONSTRAINT PK_ALFACORE_LOGISTICA_SALIDA PRIMARY KEY,
        Domicilio nvarchar(100) NOT NULL,
        Localidad nvarchar(100) NOT NULL,
        Latitud float NULL,
        Longitud float NULL,
        Vuelve bit NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_SALIDA_FechaHora DEFAULT (GETDATE())
    );

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_RECORRIDO', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_RECORRIDO (
        IdComprobante nvarchar(13) NOT NULL CONSTRAINT PK_ALFACORE_LOGISTICA_RECORRIDO PRIMARY KEY,
        Domicilio nvarchar(100) NOT NULL,
        Localidad nvarchar(100) NOT NULL,
        Latitud float NULL,
        Longitud float NULL,
        Vuelve bit NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_RECORRIDO_FechaHora DEFAULT (GETDATE())
    );

IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA (
        IdComprobante nvarchar(13) NOT NULL,
        Cuenta nvarchar(15) NOT NULL,
        ClaveDomicilio nvarchar(110) NOT NULL,
        Orden int NOT NULL,
        CONSTRAINT PK_ALFACORE_LOGISTICA_RECORRIDO_PARADA PRIMARY KEY (IdComprobante, Cuenta, ClaveDomicilio)
    );
