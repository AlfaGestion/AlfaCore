namespace AlfaCore.Services;

/// <summary>
/// Esquema del Monitor de Clientes (Administrar → Monitor de Clientes, 2026-10-28). Vive solo en la
/// base central de ALFA NET (ALFANET2007, conexión <c>AlfaGestion</c>), no en las bases de clientes:
/// por eso no va en App_Data/updates (esos scripts corren en todas las bases). Texto idéntico a
/// docs/base-datos/sql-referencia/2026-10-28-001__alfanet2007_monitor_clientes.sql.
/// <see cref="MonitorClientesService"/> lo aplica la primera vez que se usa si faltan las tablas.
/// Idempotente: no borra estados ni límites cargados. Compatibility level 100: sin THROW ni STRING_SPLIT.
/// </summary>
public static class MonitorClientesSchema
{
    internal const string Script = """
-- Ejecutar contra ALFANET2007 (base central de ALFA NET). No ejecutar en las bases de clientes.
-- AlfaCore lo aplica solo (MonitorClientesSchema, mismo texto) si las tablas no existen.
--
-- MON_CONTROL_TIPO: qué se controla y con qué límites por defecto (en minutos desde el último OK).
--   Medida EDAD = el estado sale de cuánto hace del último OK; RESULTADO = sale del último resultado.
-- MON_CONTROL_CLIENTE: límites propios de un cliente (NULL = usa el del tipo) o control desactivado.
-- MON_ORIGEN: cada sistema que reporta (cliente + servidor SQL + base), con la hora del último reporte.
-- MON_ESTADO: último dato de cada control de cada origen (una fila por tipo + destino, ej. un PDV).
-- MON_SEGUIMIENTO: quién tomó una alerta, hasta cuándo está silenciada, una nota y si requiere revisión manual.
-- MON_CONFIG: configuración de los avisos al chat de soporte (clave / valor).
-- MON_ACTUALIZACION: versiones de AlfaActualizacion_Monitor y a quién se liberan.
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.MON_CONTROL_TIPO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_CONTROL_TIPO
    (
        Codigo nvarchar(30) NOT NULL,
        Nombre nvarchar(80) NOT NULL,
        Descripcion nvarchar(300) NULL,
        Medida nvarchar(10) NOT NULL CONSTRAINT DF_MON_CONTROL_TIPO_Medida DEFAULT (N'EDAD'),
        AvisoMinutos int NULL,
        CriticoMinutos int NULL,
        Orden int NOT NULL CONSTRAINT DF_MON_CONTROL_TIPO_Orden DEFAULT (100),
        Activo bit NOT NULL CONSTRAINT DF_MON_CONTROL_TIPO_Activo DEFAULT (1),
        CONSTRAINT PK_MON_CONTROL_TIPO PRIMARY KEY CLUSTERED (Codigo),
        CONSTRAINT CK_MON_CONTROL_TIPO_Medida CHECK (Medida IN (N'EDAD', N'RESULTADO', N'VENCE', N'ESPACIO'))
    );
END;

-- VENCE (certificado ARCA, 2026-10-28): UltimoOk trae la fecha de vencimiento y los límites son
-- minutos ANTES de vencer. Las bases creadas con la primera versión tienen el CHECK sin VENCE.
-- ESPACIO (espacio en disco, 2026-11-13): AvisoMinutos/CriticoMinutos son GB libres; tambien 10% / 5% del disco.
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE name = N'CK_MON_CONTROL_TIPO_Medida' AND parent_object_id = OBJECT_ID(N'dbo.MON_CONTROL_TIPO')
             AND definition NOT LIKE N'%ESPACIO%')
BEGIN
    ALTER TABLE dbo.MON_CONTROL_TIPO DROP CONSTRAINT CK_MON_CONTROL_TIPO_Medida;
    ALTER TABLE dbo.MON_CONTROL_TIPO ADD CONSTRAINT CK_MON_CONTROL_TIPO_Medida CHECK (Medida IN (N'EDAD', N'RESULTADO', N'VENCE', N'ESPACIO'));
END;

INSERT INTO dbo.MON_CONTROL_TIPO (Codigo, Nombre, Descripcion, Medida, AvisoMinutos, CriticoMinutos, Orden)
SELECT v.Codigo, v.Nombre, v.Descripcion, v.Medida, v.AvisoMinutos, v.CriticoMinutos, v.Orden
FROM (VALUES
    (N'REPORTE', N'Reporte del sistema', N'Hace cuánto que el sistema del cliente no manda datos al monitor (servidor apagado, Timer cerrado, sin internet).', N'EDAD', 60, 180, 10),
    (N'ENVIO_PDV', N'Envío a punto de venta', N'Último envío correcto de artículos y precios a cada punto de venta (NETCPV).', N'EDAD', 120, 180, 20),
    (N'RECEPCION_PDV', N'Recepción de punto de venta', N'Última recepción correcta de movimientos de cada punto de venta (NETCPV).', N'EDAD', 60, 120, 30),
    (N'BACKUP', N'Backup diario', N'Último backup correcto de la base.', N'EDAD', 1560, 2160, 40),
    (N'BACKUP_NUBE', N'Backup en la nube', N'Última subida correcta del backup a AlfaArchivos, según lo que informa EM_Backup a AlfaCore (ALFA_CENTRAL.ALFACORE_BACKUPS_CONTROL).', N'EDAD', 1560, 2160, 45),
    (N'DISCO', N'Espacio en disco', N'Espacio libre en C: y en el disco del backup, según el último informe de EM_Backup (aviso con menos de 10 GB o 10% libre, crítico con menos de 5 GB o 5%).', N'ESPACIO', 10, 5, 48),
    (N'TAREA', N'Tarea automática', N'Resultado de la última ejecución de cada tarea automática del Timer (ERROR = crítico, ADVERTENCIA = aviso).', N'RESULTADO', NULL, NULL, 50),
    (N'CERT_ARCA', N'Certificado ARCA', N'Vencimiento del certificado de factura electrónica de cada CUIT (aviso 30 días antes, crítico 7 días antes o vencido).', N'VENCE', 43200, 10080, 60),
    (N'ACTUALIZACION', N'Actualización del sistema', N'Versión de AlfaActualizacion_Monitor instalada y resultado de la última actualización automática (ERROR = crítico).', N'RESULTADO', NULL, NULL, 70)
) AS v (Codigo, Nombre, Descripcion, Medida, AvisoMinutos, CriticoMinutos, Orden)
WHERE NOT EXISTS (SELECT 1 FROM dbo.MON_CONTROL_TIPO t WHERE t.Codigo = v.Codigo);

IF OBJECT_ID(N'dbo.MON_CONTROL_CLIENTE', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_CONTROL_CLIENTE
    (
        ClienteCodigo nvarchar(15) NOT NULL,
        TipoCodigo nvarchar(30) NOT NULL,
        AvisoMinutos int NULL,
        CriticoMinutos int NULL,
        Desactivado bit NOT NULL CONSTRAINT DF_MON_CONTROL_CLIENTE_Desactivado DEFAULT (0),
        Observacion nvarchar(250) NULL,
        FechaModificacion datetime NOT NULL CONSTRAINT DF_MON_CONTROL_CLIENTE_Fecha DEFAULT (GETDATE()),
        UsuarioModificacion nvarchar(80) NULL,
        CONSTRAINT PK_MON_CONTROL_CLIENTE PRIMARY KEY CLUSTERED (ClienteCodigo, TipoCodigo)
    );
END;

IF OBJECT_ID(N'dbo.MON_ORIGEN', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_ORIGEN
    (
        IdOrigen int IDENTITY(1,1) NOT NULL,
        ClienteCodigo nvarchar(15) NOT NULL,
        LicenciaPrincipal nvarchar(40) NULL,
        DbServidor nvarchar(128) NOT NULL,
        DbNombre nvarchar(128) NOT NULL,
        HostCliente nvarchar(128) NULL,
        VersionSistema nvarchar(50) NULL,
        DesfaseSegundos int NOT NULL CONSTRAINT DF_MON_ORIGEN_Desfase DEFAULT (0),
        PrimerReporte datetime NOT NULL CONSTRAINT DF_MON_ORIGEN_Primer DEFAULT (GETDATE()),
        UltimoReporte datetime NOT NULL CONSTRAINT DF_MON_ORIGEN_Ultimo DEFAULT (GETDATE()),
        Desactivado bit NOT NULL CONSTRAINT DF_MON_ORIGEN_Desactivado DEFAULT (0),
        CONSTRAINT PK_MON_ORIGEN PRIMARY KEY CLUSTERED (IdOrigen),
        CONSTRAINT UQ_MON_ORIGEN UNIQUE (ClienteCodigo, DbServidor, DbNombre)
    );
END;

-- MON_CONTROL_ORIGEN (2026-12-11): controles que Alberto apaga para UNA base de un cliente (ej. la base de un
-- punto de venta o de prueba). Una fila = ese tipo de control no se evalúa ni avisa para ese origen.
-- Apagar la base entera es MON_ORIGEN.Desactivado.
IF OBJECT_ID(N'dbo.MON_CONTROL_ORIGEN', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_CONTROL_ORIGEN
    (
        IdOrigen int NOT NULL,
        TipoCodigo nvarchar(30) NOT NULL,
        FechaModificacion datetime NOT NULL CONSTRAINT DF_MON_CONTROL_ORIGEN_Fecha DEFAULT (GETDATE()),
        UsuarioModificacion nvarchar(80) NULL,
        CONSTRAINT PK_MON_CONTROL_ORIGEN PRIMARY KEY CLUSTERED (IdOrigen, TipoCodigo),
        CONSTRAINT FK_MON_CONTROL_ORIGEN_ORIGEN FOREIGN KEY (IdOrigen) REFERENCES dbo.MON_ORIGEN (IdOrigen) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'dbo.MON_ESTADO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_ESTADO
    (
        IdOrigen int NOT NULL,
        TipoCodigo nvarchar(30) NOT NULL,
        Destino nvarchar(120) NOT NULL CONSTRAINT DF_MON_ESTADO_Destino DEFAULT (N''),
        UltimoOk datetime NULL,
        UltimoIntento datetime NULL,
        Resultado nvarchar(15) NULL,
        Mensaje nvarchar(500) NULL,
        FechaReporte datetime NOT NULL CONSTRAINT DF_MON_ESTADO_Fecha DEFAULT (GETDATE()),
        CONSTRAINT PK_MON_ESTADO PRIMARY KEY CLUSTERED (IdOrigen, TipoCodigo, Destino),
        CONSTRAINT FK_MON_ESTADO_ORIGEN FOREIGN KEY (IdOrigen) REFERENCES dbo.MON_ORIGEN (IdOrigen) ON DELETE CASCADE
    );
END;

IF OBJECT_ID(N'dbo.MON_SEGUIMIENTO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_SEGUIMIENTO
    (
        IdOrigen int NOT NULL,
        TipoCodigo nvarchar(30) NOT NULL,
        Destino nvarchar(120) NOT NULL CONSTRAINT DF_MON_SEGUIMIENTO_Destino DEFAULT (N''),
        TomadoPor nvarchar(80) NULL,
        TomadoFecha datetime NULL,
        SilenciadoHasta datetime NULL,
        SilenciadoPor nvarchar(80) NULL,
        Nota nvarchar(500) NULL,
        FechaModificacion datetime NOT NULL CONSTRAINT DF_MON_SEGUIMIENTO_Fecha DEFAULT (GETDATE()),
        UsuarioModificacion nvarchar(80) NULL,
        CONSTRAINT PK_MON_SEGUIMIENTO PRIMARY KEY CLUSTERED (IdOrigen, TipoCodigo, Destino),
        CONSTRAINT FK_MON_SEGUIMIENTO_ORIGEN FOREIGN KEY (IdOrigen) REFERENCES dbo.MON_ORIGEN (IdOrigen) ON DELETE CASCADE
    );
END;

-- Revisión manual (2026-12-17): marca que la alerta no se arregla sola ni reintentando (ej. permisos de
-- Windows sobre la carpeta del backup) y que alguien tiene que conectarse al servidor del cliente.
-- Se borra sola cuando el control vuelve a OK, igual que el tomado y la nota.
IF COL_LENGTH(N'dbo.MON_SEGUIMIENTO', N'RevisionManualPor') IS NULL
    ALTER TABLE dbo.MON_SEGUIMIENTO ADD RevisionManualPor nvarchar(80) NULL, RevisionManualFecha datetime NULL;

IF OBJECT_ID(N'dbo.MON_CONFIG', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_CONFIG
    (
        Clave nvarchar(50) NOT NULL,
        Valor nvarchar(1000) NULL,
        FechaModificacion datetime NOT NULL CONSTRAINT DF_MON_CONFIG_Fecha DEFAULT (GETDATE()),
        UsuarioModificacion nvarchar(80) NULL,
        CONSTRAINT PK_MON_CONFIG PRIMARY KEY CLUSTERED (Clave)
    );
END;

INSERT INTO dbo.MON_CONFIG (Clave, Valor)
SELECT v.Clave, v.Valor
FROM (VALUES
    (N'AVISO_ACTIVO', N'SI'),
    (N'AVISO_PRIORIDADES', N'1,2'),
    (N'AVISO_REPETIR_MINUTOS', N'120'),
    (N'AVISO_USUARIOS_PUSH', N''),
    (N'AVISO_ID_HILO', N''),
    (N'AVISO_ULTIMO_ENVIO', N''),
    (N'AVISO_ULTIMA_FIRMA', N''),
    (N'AVISO_FORZAR', N'0'),
    -- Revisión manual automática (2026-12-18): textos del mensaje del cliente (separados por |) y controles
    -- (separados por coma) que, en crítico o aviso, no se arreglan solos. Vacío = regla apagada.
    (N'REVISION_MANUAL_TEXTOS', N'no hay permiso|acceso denegado|access is denied|permission denied|espacio en disco|no hay espacio|not enough space|disk full|disco lleno'),
    (N'REVISION_MANUAL_CONTROLES', N'DISCO,CERT_ARCA')
) AS v (Clave, Valor)
WHERE NOT EXISTS (SELECT 1 FROM dbo.MON_CONFIG c WHERE c.Clave = v.Clave);

-- MON_ACTUALIZACION: versiones de AlfaActualizacion_Monitor (setup que actualiza Timer, EM_Backup,
-- NETCPV y ControlBase). El archivo está en AlfaArchivos; Liberacion dice a quién le llega:
-- NADIE (pausada), PRUEBA (solo ClientesPrueba), P1P2 (prioridad 1 y 2) o TODOS. Los clientes de
-- prueba la reciben en cualquier liberación salvo NADIE.
IF OBJECT_ID(N'dbo.MON_ACTUALIZACION', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MON_ACTUALIZACION
    (
        IdVersion int IDENTITY(1,1) NOT NULL,
        Version nvarchar(30) NOT NULL,
        ArchivoRemoto nvarchar(300) NOT NULL,
        Sha256 nvarchar(64) NOT NULL,
        TamanioBytes bigint NOT NULL,
        Notas nvarchar(500) NULL,
        Liberacion nvarchar(10) NOT NULL CONSTRAINT DF_MON_ACTUALIZACION_Liberacion DEFAULT (N'NADIE'),
        ClientesPrueba nvarchar(500) NULL,
        FechaAlta datetime NOT NULL CONSTRAINT DF_MON_ACTUALIZACION_Alta DEFAULT (GETDATE()),
        UsuarioAlta nvarchar(80) NULL,
        FechaLiberacion datetime NULL,
        UsuarioLiberacion nvarchar(80) NULL,
        CONSTRAINT PK_MON_ACTUALIZACION PRIMARY KEY CLUSTERED (IdVersion),
        CONSTRAINT UQ_MON_ACTUALIZACION_Version UNIQUE (Version),
        CONSTRAINT CK_MON_ACTUALIZACION_Liberacion CHECK (Liberacion IN (N'NADIE', N'PRUEBA', N'P1P2', N'TODOS'))
    );
END;

COMMIT TRANSACTION;
""";

    /// <summary>Objetos (y el tipo agregado último) que tienen que existir para considerar aplicado el esquema.</summary>
    internal const string VerificacionSql = """
        IF OBJECT_ID(N'dbo.MON_CONTROL_TIPO', N'U') IS NULL
            SELECT 0;
        ELSE
            SELECT CASE WHEN OBJECT_ID(N'dbo.MON_CONTROL_CLIENTE', N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.MON_ORIGEN', N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.MON_ESTADO', N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.MON_CONTROL_ORIGEN', N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.MON_SEGUIMIENTO', N'U') IS NOT NULL
                         AND COL_LENGTH(N'dbo.MON_SEGUIMIENTO', N'RevisionManualPor') IS NOT NULL
                         AND EXISTS (SELECT 1 FROM dbo.MON_CONFIG WHERE Clave = N'REVISION_MANUAL_TEXTOS')
                         AND OBJECT_ID(N'dbo.MON_CONFIG', N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.MON_ACTUALIZACION', N'U') IS NOT NULL
                         AND EXISTS (SELECT 1 FROM dbo.MON_CONTROL_TIPO WHERE Codigo = N'ACTUALIZACION')
                         AND EXISTS (SELECT 1 FROM dbo.MON_CONTROL_TIPO WHERE Codigo = N'BACKUP_NUBE')
                         AND EXISTS (SELECT 1 FROM dbo.MON_CONTROL_TIPO WHERE Codigo = N'DISCO')
                        THEN 1 ELSE 0 END;
        """;
}
