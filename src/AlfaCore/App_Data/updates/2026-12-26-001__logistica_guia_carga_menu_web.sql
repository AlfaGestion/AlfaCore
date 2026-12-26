/*
    2026-12-26 · Logística web: guías de carga (/logistica/guias-carga), choferes (/logistica/choferes) y vehículos
    (/logistica/vehiculos). Es el port de la opción legacy Logística > Guía de Carga (V_MV_Reparto) y de sus maestros
    (MA_CHOF.frm y MA_VEHIC.frm). Usa las mismas tablas: MV_VIAJES, MV_APLICACION, MA_CHOFERES y MA_VEHICULOS.
    1. Tabla ALFACORE_LOGISTICA_OPERACION: una fila por guía grabada desde la web, para no grabarla dos veces (doble clic
       o reconexión).
    2. Menú web: tres opciones bajo el módulo raíz Logística (D010180), que se crea si la base no lo tiene.
    3. Permisos: a los usuarios con permisos web explícitos se les da cada opción si en el legacy tenían la suya
       (D8519, D850110, D850120). Los usuarios sin filas en ALFACORE_TAREAS_WEB ya ven todo el menú web.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

-- 1. Operaciones web de guías de carga
IF OBJECT_ID(N'dbo.ALFACORE_LOGISTICA_OPERACION', N'U') IS NULL
    CREATE TABLE dbo.ALFACORE_LOGISTICA_OPERACION (
        Operacion uniqueidentifier NOT NULL CONSTRAINT PK_ALFACORE_LOGISTICA_OPERACION PRIMARY KEY,
        IdComprobante nvarchar(13) NOT NULL,
        Usuario nvarchar(50) NOT NULL,
        FechaHora datetime NOT NULL CONSTRAINT DF_ALFACORE_LOGISTICA_OPERACION_FechaHora DEFAULT (GETDATE())
    );

-- 2. Menú web
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010180'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D010180'', N''D'', N''Logística'', N''/shell/D010180'', N''ShellWorkspacePage'', N''bi-truck'', 1, 92, 0);
UPDATE dbo.ALFACORE_MENU_WEB SET NombreWeb = N''Logística'', HabilitadoWeb = 1
WHERE Menu = N''ALFA'' AND Clave = N''D010180'';

IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010180-GUIAS'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D010180-GUIAS'', N''D010180'', N''Guía de carga'', N''/logistica/guias-carga'', N''LogisticaGuiasCarga'', N''bi-clipboard-check'', 1, 1, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010180'', NombreWeb = N''Guía de carga'', RutaWeb = N''/logistica/guias-carga'', Componente = N''LogisticaGuiasCarga'',
    Icono = N''bi-clipboard-check'', HabilitadoWeb = 1, OrdenWeb = 1
WHERE Menu = N''ALFA'' AND Clave = N''D010180-GUIAS'';

IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010180-CHOFERES'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D010180-CHOFERES'', N''D010180'', N''Choferes'', N''/logistica/choferes'', N''LogisticaChoferes'', N''bi-person-vcard'', 1, 2, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010180'', NombreWeb = N''Choferes'', RutaWeb = N''/logistica/choferes'', Componente = N''LogisticaChoferes'',
    Icono = N''bi-person-vcard'', HabilitadoWeb = 1, OrdenWeb = 2
WHERE Menu = N''ALFA'' AND Clave = N''D010180-CHOFERES'';

IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D010180-VEHICULOS'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D010180-VEHICULOS'', N''D010180'', N''Vehículos'', N''/logistica/vehiculos'', N''LogisticaVehiculos'', N''bi-truck-front'', 1, 3, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D010180'', NombreWeb = N''Vehículos'', RutaWeb = N''/logistica/vehiculos'', Componente = N''LogisticaVehiculos'',
    Icono = N''bi-truck-front'', HabilitadoWeb = 1, OrdenWeb = 3
WHERE Menu = N''ALFA'' AND Clave = N''D010180-VEHICULOS'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = CASE Clave
        WHEN N''D010180-GUIAS'' THEN N''Reparto: arma la guía con los comprobantes pendientes de entrega, el chofer y el vehículo.''
        WHEN N''D010180-CHOFERES'' THEN N''Alta y consulta de choferes: registro, seguro, vencimientos y vehículo.''
        ELSE N''Alta y consulta de vehículos: capacidad de carga, seguro, VTV y vencimientos.'' END
    WHERE Menu = N''ALFA'' AND Clave IN (N''D010180-GUIAS'', N''D010180-CHOFERES'', N''D010180-VEHICULOS'');';

-- 3. Permisos: solo usuarios con restricciones web que tenían la opción equivalente en el legacy
-- (primero los usuarios y sus tareas de Logística: cruzar las dos tablas enteras tarda en bases con muchos permisos).
IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.TA_TAREAS', N'U') IS NOT NULL
BEGIN
    DECLARE @opciones TABLE (Clave nvarchar(50) NOT NULL, Legacy nvarchar(50) NOT NULL);
    INSERT INTO @opciones (Clave, Legacy)
    SELECT N'D010180-GUIAS', N'D8519' UNION ALL SELECT N'D010180-CHOFERES', N'D850110' UNION ALL SELECT N'D010180-VEHICULOS', N'D850120'
    UNION ALL SELECT N'D010180', N'D8519' UNION ALL SELECT N'D010180', N'D850110' UNION ALL SELECT N'D010180', N'D850120';

    DECLARE @usuarios TABLE (Usuario nvarchar(255) NOT NULL, Sistema nvarchar(255) NOT NULL);
    INSERT INTO @usuarios (Usuario, Sistema)
    SELECT LTRIM(RTRIM(Usuario)), LTRIM(RTRIM(Sistema)) FROM dbo.ALFACORE_TAREAS_WEB
    WHERE ISNULL(Clave, N'') <> N'' AND Usuario IS NOT NULL AND Sistema IS NOT NULL GROUP BY LTRIM(RTRIM(Usuario)), LTRIM(RTRIM(Sistema));

    DECLARE @legacy TABLE (Usuario nvarchar(255) NOT NULL, Sistema nvarchar(255) NOT NULL, Tarea nvarchar(255) NOT NULL);
    INSERT INTO @legacy (Usuario, Sistema, Tarea)
    SELECT DISTINCT UPPER(LTRIM(RTRIM(USUARIO))), UPPER(LTRIM(RTRIM(SISTEMA))), UPPER(LTRIM(RTRIM(TAREA))) FROM dbo.TA_TAREAS
    WHERE LTRIM(RTRIM(TAREA)) IN (N'D8519', N'D850110', N'D850120') AND USUARIO IS NOT NULL AND SISTEMA IS NOT NULL;

    DECLARE @tienen TABLE (Usuario nvarchar(255) NOT NULL, Sistema nvarchar(255) NOT NULL, Clave nvarchar(255) NOT NULL);
    INSERT INTO @tienen (Usuario, Sistema, Clave)
    SELECT DISTINCT UPPER(LTRIM(RTRIM(Usuario))), UPPER(LTRIM(RTRIM(Sistema))), UPPER(LTRIM(RTRIM(Clave))) FROM dbo.ALFACORE_TAREAS_WEB
    WHERE LTRIM(RTRIM(Clave)) LIKE N'D010180%' AND Usuario IS NOT NULL AND Sistema IS NOT NULL;

    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT u.Usuario, u.Sistema, o.Clave, GETDATE(), N'SYSTEM'
    FROM @usuarios u
    JOIN @legacy l ON l.Usuario = UPPER(u.Usuario) AND l.Sistema = UPPER(u.Sistema)
    JOIN @opciones o ON o.Legacy = l.Tarea
    WHERE NOT EXISTS (SELECT 1 FROM @tienen x WHERE x.Usuario = UPPER(u.Usuario) AND x.Sistema = UPPER(u.Sistema) AND x.Clave = o.Clave);
END
