/*
    2026-12-30 · Tickets > Asistencia remota (/tickets/asistencia-remota), fase 1.
    Muestra los equipos de cada cliente que hoy se cargan en la Mesa de Ayuda VB6 (TimerTareas,
    pantalla "CONEXION"): esos datos siguen en TA_CONFIGURACION (CONN_<cuenta>, CONNTEXT_<cuenta>,
    CONNTEXTRTF_<cuenta>, <cuenta>_NOMBRESERVER) y los dos programas los comparten.

      ASIS_CREDENCIALES     claves cifradas (Data Protection de AlfaCore): las de AnyDesk/TeamViewer/RustDesk
                            de cada equipo y las credenciales adicionales (usuario de Windows, SQL, router...).
      ASIS_CONEXIONES_LOG   quien se conecto, vio o copio una clave, grabo o cifro, cuando y a que equipo.

    Menu web D010185-WEB-TICKETS-ASISREM, hijo de Tickets. Permisos de accion:
      D010185-WEB-ASISREM-CLAVES  ver y copiar claves (comun: quien ve todo el menu lo tiene).
      D010185-WEB-ASISREM-ADMIN   cifrar las claves ya cargadas (explicito; lo tiene el administrador del sistema).
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ASIS_CREDENCIALES', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ASIS_CREDENCIALES (
        IdCredencial      int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ASIS_CREDENCIALES PRIMARY KEY,
        Cuenta            nvarchar(20)  NOT NULL,
        Equipo            nvarchar(100) NOT NULL,
        Tipo              nvarchar(20)  NOT NULL,   -- ANYDESK / TEAMVIEWER / RUSTDESK / OTRA
        Descripcion       nvarchar(100) NOT NULL CONSTRAINT DF_ASIS_CREDENCIALES_Descripcion DEFAULT (N''),
        Usuario           nvarchar(150) NOT NULL CONSTRAINT DF_ASIS_CREDENCIALES_Usuario DEFAULT (N''),
        ClaveCifrada      nvarchar(max) NULL,
        Activo            bit NOT NULL CONSTRAINT DF_ASIS_CREDENCIALES_Activo DEFAULT (1),
        FechaAlta         datetime NOT NULL CONSTRAINT DF_ASIS_CREDENCIALES_FechaAlta DEFAULT (GETDATE()),
        UsuarioAlta       nvarchar(100) NOT NULL CONSTRAINT DF_ASIS_CREDENCIALES_UsuarioAlta DEFAULT (N''),
        FechaModificacion datetime NULL,
        UsuarioModificacion nvarchar(100) NULL
    );
    CREATE INDEX IX_ASIS_CREDENCIALES_Cuenta ON dbo.ASIS_CREDENCIALES (Cuenta, Equipo, Tipo);
END;
GO

IF OBJECT_ID(N'dbo.ASIS_CONEXIONES_LOG', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ASIS_CONEXIONES_LOG (
        IdLog      bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ASIS_CONEXIONES_LOG PRIMARY KEY,
        FechaHora  datetime NOT NULL CONSTRAINT DF_ASIS_CONEXIONES_LOG_FechaHora DEFAULT (GETDATE()),
        Usuario    nvarchar(100) NOT NULL,
        Cuenta     nvarchar(20)  NOT NULL,
        Equipo     nvarchar(100) NOT NULL CONSTRAINT DF_ASIS_CONEXIONES_LOG_Equipo DEFAULT (N''),
        Accion     nvarchar(20)  NOT NULL,          -- CONECTAR / VER_CLAVE / COPIAR_CLAVE / GRABAR / CIFRAR
        Programa   nvarchar(20)  NOT NULL CONSTRAINT DF_ASIS_CONEXIONES_LOG_Programa DEFAULT (N''),
        IdTicket   int NULL,
        Detalle    nvarchar(300) NOT NULL CONSTRAINT DF_ASIS_CONEXIONES_LOG_Detalle DEFAULT (N'')
    );
    CREATE INDEX IX_ASIS_CONEXIONES_LOG_Cuenta ON dbo.ASIS_CONEXIONES_LOG (Cuenta, Equipo, FechaHora);
END;
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'Observacion') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD Observacion nvarchar(500) NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NOT NULL
EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010185-WEB-TICKETS-ASISREM'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, NombreWeb)
    VALUES (N''ALFA'', N''D010185-WEB-TICKETS-ASISREM'', N''/tickets/asistencia-remota'', N''TicketsAsistenciaRemota'', N''bi-display'', 1, 3, 0,
            N''Asistencia remota'');

UPDATE dbo.ALFACORE_MENU_WEB
SET RutaWeb = N''/tickets/asistencia-remota'', Componente = N''TicketsAsistenciaRemota'', Icono = N''bi-display'',
    NombreWeb = N''Asistencia remota'', HabilitadoWeb = 1
WHERE Clave = N''D010185-WEB-TICKETS-ASISREM'';
UPDATE dbo.ALFACORE_MENU_WEB SET PadreClave = N''D010185-WEB-TICKETS''
WHERE Clave = N''D010185-WEB-TICKETS-ASISREM'' AND EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB p WHERE p.Clave = N''D010185-WEB-TICKETS'');

-- Permisos de accion (sin RutaWeb): aparecen en Autorizacion de tareas debajo del modulo, no en el menu.
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010185-WEB-ASISREM-CLAVES'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, Observacion)
    VALUES (N''ALFA'', N''D010185-WEB-ASISREM-CLAVES'', N''D010185-WEB-TICKETS-ASISREM'', N''Ver claves de asistencia remota'', NULL, NULL, N''bi-key'', 1, 1, 0,
            N''Ver y copiar las claves de los equipos de los clientes. Cada vez que se ve o copia una clave queda registrado.'');
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010185-WEB-TICKETS-ASISREM'', NombreWeb = N''Ver claves de asistencia remota'', RutaWeb = NULL, HabilitadoWeb = 1
WHERE Menu = N''ALFA'' AND Clave = N''D010185-WEB-ASISREM-CLAVES'';

IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010185-WEB-ASISREM-ADMIN'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, Observacion)
    VALUES (N''ALFA'', N''D010185-WEB-ASISREM-ADMIN'', N''D010185-WEB-TICKETS-ASISREM'', N''Cifrar claves de asistencia remota'', NULL, NULL, N''bi-shield-lock'', 1, 2, 0,
            N''Pasar al almacen cifrado las claves ya cargadas desde la Mesa de Ayuda. Se da solo si se tilda (o si el usuario es administrador del sistema).'');
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010185-WEB-TICKETS-ASISREM'', NombreWeb = N''Cifrar claves de asistencia remota'', RutaWeb = NULL, HabilitadoWeb = 1
WHERE Menu = N''ALFA'' AND Clave = N''D010185-WEB-ASISREM-ADMIN'';';
GO

-- Usuarios con permisos web explicitos (restringidos): reciben la pantalla y el permiso de ver claves si ya ven Tickets.
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
BEGIN
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N'D010185-WEB-TICKETS-ASISREM', GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N'D010185-WEB-TICKETS'
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N'D010185-WEB-TICKETS-ASISREM');

    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N'D010185-WEB-ASISREM-CLAVES', GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N'D010185-WEB-TICKETS'
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N'D010185-WEB-ASISREM-CLAVES');
END;
GO
