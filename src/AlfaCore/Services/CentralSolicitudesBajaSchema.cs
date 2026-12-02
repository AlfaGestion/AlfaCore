namespace AlfaCore.Services;

/// <summary>
/// Tabla de pedidos del botón de baja y del botón de arrepentimiento en ALFA_CENTRAL (2026-11-30).
/// Texto idéntico a docs/base-datos/sql-referencia/2026-11-30-001__alfa_central_solicitudes_baja.sql
/// (lo verifica un test). <see cref="SolicitudBajaService"/> lo aplica la primera vez que se usa. Idempotente.
/// </summary>
public static class CentralSolicitudesBajaSchema
{
    internal const string Script = """
-- Ejecutar contra ALFA_CENTRAL. No ejecutar en las bases de clientes.
-- AlfaCore lo aplica solo la primera vez que alguien usa el botón de baja o de arrepentimiento
-- (CentralSolicitudesBajaSchema, mismo texto); también se puede correr a mano. Idempotente.
-- Botón de baja y botón de arrepentimiento de la web pública (2026-11-30, Defensa del Consumidor):
-- cada pedido queda registrado con un código de trámite que se le manda al cliente por email.
-- ALFA NET lo procesa a mano (corta el abono o devuelve el pago) y marca el Estado.
--
-- SOLICITUD_BAJA_WEB: una fila por pedido.
--   Tipo BAJA o ARREPENTIMIENTO. Estado PENDIENTE, PROCESADA o RECHAZADA.
--   Codigo: código de trámite que se informa al cliente (único).
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.SOLICITUD_BAJA_WEB', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SOLICITUD_BAJA_WEB
    (
        IdSolicitud     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_SOLICITUD_BAJA_WEB PRIMARY KEY,
        Codigo          varchar(20)     NOT NULL,
        Tipo            varchar(20)     NOT NULL,
        Nombre          nvarchar(150)   NOT NULL,
        Email           nvarchar(150)   NOT NULL,
        Cuit            varchar(13)     NULL,
        Telefono        nvarchar(40)    NULL,
        Servicio        nvarchar(100)   NULL,
        Motivo          nvarchar(1000)  NULL,
        Ip              varchar(45)     NULL,
        Estado          varchar(15)     NOT NULL CONSTRAINT DF_SOLICITUD_BAJA_WEB_Estado DEFAULT ('PENDIENTE'),
        AvisoEnviado    bit             NOT NULL CONSTRAINT DF_SOLICITUD_BAJA_WEB_Aviso DEFAULT (0),
        FechaUtc        datetime        NOT NULL CONSTRAINT DF_SOLICITUD_BAJA_WEB_Fecha DEFAULT (GETUTCDATE()),
        ProcesadaPor    nvarchar(100)   NULL,
        FechaProceso    datetime        NULL,
        Observaciones   nvarchar(1000)  NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.SOLICITUD_BAJA_WEB') AND name = N'UX_SOLICITUD_BAJA_WEB_Codigo')
    CREATE UNIQUE INDEX UX_SOLICITUD_BAJA_WEB_Codigo ON dbo.SOLICITUD_BAJA_WEB (Codigo);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.SOLICITUD_BAJA_WEB') AND name = N'IX_SOLICITUD_BAJA_WEB_Ip')
    CREATE INDEX IX_SOLICITUD_BAJA_WEB_Ip ON dbo.SOLICITUD_BAJA_WEB (Ip, FechaUtc);
""";

    internal const string VerificacionSql = "SELECT CASE WHEN OBJECT_ID(N'dbo.SOLICITUD_BAJA_WEB', N'U') IS NULL THEN 0 ELSE 1 END;";
}
