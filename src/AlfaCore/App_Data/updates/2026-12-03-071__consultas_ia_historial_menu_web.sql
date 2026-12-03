/*
    2026-12-03 · Consultas con IA (fase 1): preguntas en lenguaje natural sobre los datos de la base, con las
    herramientas de negocio del MCP (AlfaCore.Dir) y el login de solo lectura mcp_ro_<idbase>.

    Tablas propias (en la base del cliente; las escribe AlfaCore con la conexion normal de la sesion, nunca el login
    de solo lectura):
      CONSULTAS_IA_USUARIO      permisos por usuario: puede usar, ve los creditos, ve costos y margenes, tope propio.
                                Sin fila: solo el administrador del sistema (TA_USUARIOS.Administrador) puede usar.
      CONSULTAS_IA_PROYECTO     carpetas de cada usuario para agrupar consultas.
      CONSULTAS_IA_CONVERSACION una consulta (hilo de preguntas), fijada o no.
      CONSULTAS_IA_MENSAJE      pregunta + respuesta + herramientas usadas con sus resultados (JSON) y creditos.
      CONSULTAS_IA_FRECUENTE    consultas guardadas: se vuelven a ejecutar las mismas herramientas sin pasar por la IA.

    Menu web: modulo D-WEB-CONSULTAS-IA (/consultas-ia) y permiso explicito D-WEB-CONSULTAS-IA-CONFIG
    (pestana Configuracion; ademas la puede usar el administrador del sistema). No escribe TA_MENU ni TA_TAREAS.
    Idempotente. Compatibility level 80/100 (sin THROW, OPENJSON ni STRING_SPLIT).
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.CONSULTAS_IA_USUARIO', N'U') IS NULL
    CREATE TABLE dbo.CONSULTAS_IA_USUARIO
    (
        Usuario nvarchar(100) NOT NULL,
        PuedeUsar bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_USUARIO_PuedeUsar DEFAULT (0),
        VeCreditos bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_USUARIO_VeCreditos DEFAULT (0),
        VeCostos bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_USUARIO_VeCostos DEFAULT (0),
        TopeCreditosMes int NULL,
        FechaModificacion datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_USUARIO_Fecha DEFAULT (GETDATE()),
        UsuarioModificacion nvarchar(100) NULL,
        CONSTRAINT PK_CONSULTAS_IA_USUARIO PRIMARY KEY CLUSTERED (Usuario)
    );
GO

IF OBJECT_ID(N'dbo.CONSULTAS_IA_PROYECTO', N'U') IS NULL
    CREATE TABLE dbo.CONSULTAS_IA_PROYECTO
    (
        IdProyecto int IDENTITY(1,1) NOT NULL,
        Usuario nvarchar(100) NOT NULL,
        Nombre nvarchar(100) NOT NULL,
        Color nvarchar(9) NULL,
        FechaAlta datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_PROYECTO_Fecha DEFAULT (GETDATE()),
        Baja bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_PROYECTO_Baja DEFAULT (0),
        CONSTRAINT PK_CONSULTAS_IA_PROYECTO PRIMARY KEY CLUSTERED (IdProyecto)
    );
GO

IF OBJECT_ID(N'dbo.CONSULTAS_IA_CONVERSACION', N'U') IS NULL
    CREATE TABLE dbo.CONSULTAS_IA_CONVERSACION
    (
        IdConversacion int IDENTITY(1,1) NOT NULL,
        Usuario nvarchar(100) NOT NULL,
        IdProyecto int NULL,
        Titulo nvarchar(200) NOT NULL,
        Fijada bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_CONVERSACION_Fijada DEFAULT (0),
        FechaAlta datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_CONVERSACION_Alta DEFAULT (GETDATE()),
        FechaUltimo datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_CONVERSACION_Ultimo DEFAULT (GETDATE()),
        Baja bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_CONVERSACION_Baja DEFAULT (0),
        CONSTRAINT PK_CONSULTAS_IA_CONVERSACION PRIMARY KEY CLUSTERED (IdConversacion)
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CONSULTAS_IA_CONVERSACION_Usuario' AND object_id = OBJECT_ID(N'dbo.CONSULTAS_IA_CONVERSACION'))
    CREATE INDEX IX_CONSULTAS_IA_CONVERSACION_Usuario ON dbo.CONSULTAS_IA_CONVERSACION (Usuario, Baja, FechaUltimo);
GO

IF OBJECT_ID(N'dbo.CONSULTAS_IA_MENSAJE', N'U') IS NULL
    CREATE TABLE dbo.CONSULTAS_IA_MENSAJE
    (
        IdMensaje int IDENTITY(1,1) NOT NULL,
        IdConversacion int NOT NULL,
        Usuario nvarchar(100) NOT NULL,
        Pregunta nvarchar(max) NOT NULL,
        Respuesta nvarchar(max) NULL,
        -- Herramientas usadas, con sus parametros y resultados (lo que se muestra en tablas y lo que repite una frecuente).
        HerramientasJson nvarchar(max) NULL,
        Modelo nvarchar(80) NULL,
        TokensEntrada int NULL,
        TokensSalida int NULL,
        Creditos decimal(12, 2) NULL,
        DuracionMs int NULL,
        Error nvarchar(1000) NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_MENSAJE_Fecha DEFAULT (GETDATE()),
        CONSTRAINT PK_CONSULTAS_IA_MENSAJE PRIMARY KEY CLUSTERED (IdMensaje)
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CONSULTAS_IA_MENSAJE_Conversacion' AND object_id = OBJECT_ID(N'dbo.CONSULTAS_IA_MENSAJE'))
    CREATE INDEX IX_CONSULTAS_IA_MENSAJE_Conversacion ON dbo.CONSULTAS_IA_MENSAJE (IdConversacion, IdMensaje);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CONSULTAS_IA_MENSAJE_UsuarioFecha' AND object_id = OBJECT_ID(N'dbo.CONSULTAS_IA_MENSAJE'))
    CREATE INDEX IX_CONSULTAS_IA_MENSAJE_UsuarioFecha ON dbo.CONSULTAS_IA_MENSAJE (Usuario, FechaHora) INCLUDE (Creditos);
GO

IF OBJECT_ID(N'dbo.CONSULTAS_IA_FRECUENTE', N'U') IS NULL
    CREATE TABLE dbo.CONSULTAS_IA_FRECUENTE
    (
        IdFrecuente int IDENTITY(1,1) NOT NULL,
        Usuario nvarchar(100) NOT NULL,
        Nombre nvarchar(150) NOT NULL,
        IdMensajeOrigen int NULL,
        -- Herramientas y parametros a repetir; las fechas relativas ("este mes") se guardan como marcas ({inicio_mes}...).
        LlamadasJson nvarchar(max) NOT NULL,
        UltimaEjecucion datetime NULL,
        UltimoResultadoJson nvarchar(max) NULL,
        FechaAlta datetime NOT NULL CONSTRAINT DF_CONSULTAS_IA_FRECUENTE_Fecha DEFAULT (GETDATE()),
        Baja bit NOT NULL CONSTRAINT DF_CONSULTAS_IA_FRECUENTE_Baja DEFAULT (0),
        CONSTRAINT PK_CONSULTAS_IA_FRECUENTE PRIMARY KEY CLUSTERED (IdFrecuente)
    );
GO

-- ---- Menu web ------------------------------------------------------------------------------------------------------
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NOT NULL
EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D-WEB-CONSULTAS-IA'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, Observacion)
    VALUES (N''ALFA'', N''D-WEB-CONSULTAS-IA'', N''D'', N''Consultas IA'', N''/consultas-ia'', N''ConsultasIa'', N''bi-stars'', 1, 97, 0,
            N''Preguntas en lenguaje natural sobre ventas, compras, stock y deudas de la base, con IA.'');

UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D'', NombreWeb = N''Consultas IA'', RutaWeb = N''/consultas-ia'', Componente = N''ConsultasIa'', Icono = N''bi-stars'',
    HabilitadoWeb = 1, OrdenWeb = 97, Observacion = N''Preguntas en lenguaje natural sobre ventas, compras, stock y deudas de la base, con IA.''
WHERE Menu = N''ALFA'' AND Clave = N''D-WEB-CONSULTAS-IA'';

-- Permiso de accion (sin RutaWeb): aparece en Autorizacion de tareas debajo del modulo, no en el menu.
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D-WEB-CONSULTAS-IA-CONFIG'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, Observacion)
    VALUES (N''ALFA'', N''D-WEB-CONSULTAS-IA-CONFIG'', N''D-WEB-CONSULTAS-IA'', N''Configurar Consultas con IA'', NULL, NULL, N''bi-gear'', 1, 1, 0,
            N''Permisos de cada usuario y tope de creditos. Se da solo si se tilda (o si el usuario es administrador del sistema).'');

UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D-WEB-CONSULTAS-IA'', NombreWeb = N''Configurar Consultas con IA'', RutaWeb = NULL, HabilitadoWeb = 1, OrdenWeb = 1
WHERE Menu = N''ALFA'' AND Clave = N''D-WEB-CONSULTAS-IA-CONFIG'';';
GO

-- Usuarios con permisos web explicitos (restringidos): reciben el modulo si ya ven otro modulo de primer nivel.
-- Igual no pueden preguntar hasta que se los habilite en Consultas IA > Configuracion (CONSULTAS_IA_USUARIO):
-- cada consulta gasta creditos. El permiso de configuracion es explicito y no se da automaticamente.
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(t.Usuario)), LTRIM(RTRIM(t.Sistema)), N'D-WEB-CONSULTAS-IA', GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB t
    WHERE ISNULL(t.Clave, N'') <> N''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(t.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(t.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N'D-WEB-CONSULTAS-IA');
