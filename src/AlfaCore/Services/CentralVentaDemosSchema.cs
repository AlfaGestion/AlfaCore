namespace AlfaCore.Services;

/// <summary>
/// Tabla de demos de venta en ALFA_CENTRAL. Texto idéntico a docs/base-datos/sql-referencia/venta_demos.sql
/// (lo verifica un test). <see cref="VentaDemoAdminService"/> lo aplica la primera vez que se usa. Idempotente.
/// </summary>
public static class CentralVentaDemosSchema
{
    internal const string Script = """
-- Ejecutar contra ALFA_CENTRAL. No ejecutar en las bases de clientes.
-- AlfaCore lo aplica solo la primera vez que se usa Administrar → Demos (CentralVentaDemosSchema, mismo
-- texto); también se puede correr a mano. Idempotente.
-- Venta online (docs/modulos/venta-online.md): una demo por familia de rubros. /demo/{rubro} entra a esa
-- base con el usuario central de la demo, sin registro.
--
-- VentaDemos: una fila por familia (BARES, COMERCIO, DISTRIBUIDORAS, SERVICIOS).
--   Clave: clave del usuario central de la demo. La genera Administrar → Demos. No es secreta en la
--     práctica (la demo entra sola para cualquiera), pero no vive en el repositorio. Si el servidor tiene
--     VentaDemo:Claves:{Familia} en su configuración, esa tiene prioridad.
--   BackupDorado: .bak en el servidor SQL con el estado "limpio" de la demo; cada noche se restaura.
--   UltimoResetUtc: lo marca el proceso nocturno para que dos servidores no restauren a la vez.
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.VentaDemos', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.VentaDemos
    (
        Familia         nvarchar(30)  NOT NULL,
        IdBase          int           NOT NULL,
        CentralLogin    nvarchar(100) NOT NULL,
        RutaInicial     nvarchar(200) NOT NULL CONSTRAINT DF_VentaDemos_RutaInicial DEFAULT (N''),
        NegocioEjemplo  nvarchar(100) NOT NULL CONSTRAINT DF_VentaDemos_Negocio DEFAULT (N''),
        BackupDorado    nvarchar(400) NULL,
        Activo          bit           NOT NULL CONSTRAINT DF_VentaDemos_Activo DEFAULT (1),
        ModificadoUtc   datetime      NOT NULL CONSTRAINT DF_VentaDemos_ModificadoUtc DEFAULT (GETUTCDATE()),
        CONSTRAINT PK_VentaDemos PRIMARY KEY CLUSTERED (Familia ASC)
    );
END;

IF COL_LENGTH(N'dbo.VentaDemos', N'Clave') IS NULL
    ALTER TABLE dbo.VentaDemos ADD Clave nvarchar(100) NULL;

IF COL_LENGTH(N'dbo.VentaDemos', N'UltimoResetUtc') IS NULL
    ALTER TABLE dbo.VentaDemos ADD UltimoResetUtc datetime NULL;

IF COL_LENGTH(N'dbo.VentaDemos', N'BackupDoradoUtc') IS NULL
    ALTER TABLE dbo.VentaDemos ADD BackupDoradoUtc datetime NULL;
""";

    /// <summary>1 si la tabla ya tiene la última columna agregada (no hace falta correr el script).</summary>
    internal const string VerificacionSql = "SELECT CASE WHEN COL_LENGTH(N'dbo.VentaDemos', N'BackupDoradoUtc') IS NULL THEN 0 ELSE 1 END;";
}
