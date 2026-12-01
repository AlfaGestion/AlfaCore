-- Archivos > Maestros > Vendedores (/archivos/vendedores).
-- Clave propia web: no reutiliza una clave legacy no confirmada del VBP.
-- Idempotente; solo modifica ALFACORE_MENU_WEB y ALFACORE_TAREAS_WEB.
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL RETURN;

INSERT INTO dbo.ALFACORE_MENU_WEB
    (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault, Observacion)
SELECT N'ALFA', N'D30VENDEDORES', N'D0101', N'Vendedores', N'/archivos/vendedores', N'ArchivosVendedores', N'bi-person-badge', 1, 10120, 0,
       N'Maestro web de vendedores de la base activa.'
WHERE EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D0101')
  AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D30VENDEDORES');

UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N'D0101', NombreWeb = N'Vendedores', RutaWeb = N'/archivos/vendedores', Componente = N'ArchivosVendedores',
    Icono = N'bi-person-badge', HabilitadoWeb = 1, OrdenWeb = 10120, Observacion = N'Maestro web de vendedores de la base activa.'
WHERE Menu = N'ALFA' AND Clave = N'D30VENDEDORES';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(t.Usuario)), LTRIM(RTRIM(t.Sistema)), N'D30VENDEDORES', GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB t
    WHERE ISNULL(t.Clave, N'') <> N''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(t.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(t.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N'D30VENDEDORES');
