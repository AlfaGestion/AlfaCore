/*
    2026-12-30 · Tickets > Asistencia remota: bases del cliente.
    Los datos de conexion a la base SQL de cada cliente (servidor, base, usuario, clave) ya estan en
    ALFA_CENTRAL.dbo.bases (los usa AlfaCore para entrar a cada base); Asistencia remota los muestra y
    solo se usan desde la base de ALFA NET. Esta tabla guarda cual de esas bases es la PRINCIPAL del
    cliente (la del servidor), para mostrarla primero y para que la herramienta de soporte
    (Soporte\herramientas\tickets.py conexion) sepa a donde conectarse. Sin marca se elige sola
    (IP de WireGuard, sin "PRUEBA" en el nombre, la mas antigua).
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ASIS_BASE_PRINCIPAL', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ASIS_BASE_PRINCIPAL (
        Cuenta   nvarchar(20)  NOT NULL CONSTRAINT PK_ASIS_BASE_PRINCIPAL PRIMARY KEY,
        IdBase   int           NOT NULL,   -- ALFA_CENTRAL.dbo.bases.id
        Fecha    datetime      NOT NULL CONSTRAINT DF_ASIS_BASE_PRINCIPAL_Fecha DEFAULT (GETDATE()),
        Usuario  nvarchar(100) NOT NULL CONSTRAINT DF_ASIS_BASE_PRINCIPAL_Usuario DEFAULT (N'')
    );
END;
GO
