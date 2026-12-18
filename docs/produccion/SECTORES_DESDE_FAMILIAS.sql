/*
    DATOS DE PRUEBA · La Nueva (solo LANUEVA_PRUEBAS). NO es un update automático.
      1. PROD_SECTOR pasa a ser una copia de las familias (V_TA_FAMILIAS): una fila por descripción.
      2. Cada artículo con familia toma como sector la descripción de su familia (PROD_ARTICULO.Sector).
      3. Los sectores anteriores que no son familia quedan inactivos (no se borran) y se quita el sector por rubro
         que apuntaba a ellos.
    Idempotente. Ensayo (muestra todo y revierte):
      sqlcmd -S 10.8.0.105 -U LANUEVA_PRUEBAS -d LANUEVA_PRUEBAS -f i:65001 -v Modo=ROLLBACK -i SECTORES_DESDE_FAMILIAS.sql
    Para grabar: el mismo comando con -v Modo=COMMIT
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

IF UPPER(DB_NAME()) <> N'LANUEVA_PRUEBAS'
BEGIN
    RAISERROR(N'Este script es solo para LANUEVA_PRUEBAS.', 16, 1);
    SET NOEXEC ON;
END
IF OBJECT_ID(N'dbo.PROD_SECTOR', N'U') IS NULL
BEGIN
    RAISERROR(N'Falta el maestro PROD_SECTOR (update 2026-12-17-105).', 16, 1);
    SET NOEXEC ON;
END

BEGIN TRAN;

-- Familias con descripción. Si dos familias se llaman igual, son un solo sector.
CREATE TABLE #fam (Id int IDENTITY(1,1), Familia nvarchar(15) COLLATE DATABASE_DEFAULT, Nombre nvarchar(40) COLLATE DATABASE_DEFAULT);
INSERT INTO #fam (Familia, Nombre)
SELECT MIN(LTRIM(RTRIM(f.IdFamilia))), LEFT(LTRIM(RTRIM(f.Descripcion)), 40)
FROM dbo.V_TA_FAMILIAS f
WHERE LTRIM(RTRIM(ISNULL(f.Descripcion, N''))) <> N''
GROUP BY LEFT(LTRIM(RTRIM(f.Descripcion)), 40)
ORDER BY 1;

-- 1. Sectores ---------------------------------------------------------------------------------------------------
UPDATE s SET Activo = 0, FechaHora = GETDATE()
FROM dbo.PROD_SECTOR s
WHERE s.Activo = 1 AND NOT EXISTS (SELECT 1 FROM #fam f WHERE f.Nombre = LTRIM(RTRIM(s.Descripcion)) COLLATE DATABASE_DEFAULT);

UPDATE s SET Descripcion = f.Nombre, Orden = f.Id * 10, Activo = 1, FechaHora = GETDATE()
FROM dbo.PROD_SECTOR s JOIN #fam f ON f.Nombre = LTRIM(RTRIM(s.Descripcion)) COLLATE DATABASE_DEFAULT;

-- Alta de las que faltan: el código es el de la familia si entra en 4 y está libre; si no, el siguiente número libre.
DECLARE @id int, @max int, @n int, @familia nvarchar(15), @nombre nvarchar(40), @codigo varchar(4);
SELECT @id = 1, @max = ISNULL(MAX(Id), 0), @n = 1 FROM #fam;
WHILE @id <= @max
BEGIN
    SELECT @familia = Familia, @nombre = Nombre FROM #fam WHERE Id = @id;
    IF NOT EXISTS (SELECT 1 FROM dbo.PROD_SECTOR WHERE LTRIM(RTRIM(Descripcion)) COLLATE DATABASE_DEFAULT = @nombre)
    BEGIN
        SET @codigo = NULL;
        IF LEN(@familia) BETWEEN 1 AND 4
           AND NOT EXISTS (SELECT 1 FROM dbo.PROD_SECTOR WHERE LTRIM(RTRIM(Codigo)) COLLATE DATABASE_DEFAULT = @familia)
            -- Numérico alineado a la derecha, alfanumérico a la izquierda.
            SET @codigo = CASE WHEN @familia NOT LIKE N'%[^0-9]%' THEN RIGHT('    ' + CONVERT(varchar(4), @familia), 4)
                               ELSE CONVERT(varchar(4), @familia) END;
        IF @codigo IS NULL
        BEGIN
            WHILE EXISTS (SELECT 1 FROM dbo.PROD_SECTOR WHERE LTRIM(RTRIM(Codigo)) = CONVERT(varchar(4), @n)) SET @n = @n + 1;
            SET @codigo = RIGHT('    ' + CONVERT(varchar(4), @n), 4);
        END
        INSERT INTO dbo.PROD_SECTOR (Codigo, Descripcion, Orden, Activo, FechaHora) VALUES (@codigo, @nombre, @id * 10, 1, GETDATE());
    END
    SET @id = @id + 1;
END

-- 2. Sector de cada artículo = su familia -------------------------------------------------------------------------
CREATE TABLE #art (Articulo nvarchar(30) COLLATE DATABASE_DEFAULT, Sector nvarchar(40) COLLATE DATABASE_DEFAULT);
INSERT INTO #art (Articulo, Sector)
SELECT LTRIM(RTRIM(a.IDARTICULO)), MIN(LEFT(LTRIM(RTRIM(f.Descripcion)), 40))
FROM dbo.V_MA_ARTICULOS a
JOIN dbo.V_TA_FAMILIAS f ON LTRIM(RTRIM(f.IdFamilia)) = LTRIM(RTRIM(a.IdFamilia))
WHERE LTRIM(RTRIM(ISNULL(f.Descripcion, N''))) <> N''
GROUP BY LTRIM(RTRIM(a.IDARTICULO));

UPDATE p SET Sector = x.Sector, FechaHora = GETDATE()
FROM dbo.PROD_ARTICULO p JOIN #art x ON x.Articulo = LTRIM(RTRIM(p.Articulo)) COLLATE DATABASE_DEFAULT;

INSERT INTO dbo.PROD_ARTICULO (Articulo, Sector, FechaHora)
SELECT x.Articulo, x.Sector, GETDATE() FROM #art x
WHERE NOT EXISTS (SELECT 1 FROM dbo.PROD_ARTICULO p WHERE LTRIM(RTRIM(p.Articulo)) COLLATE DATABASE_DEFAULT = x.Articulo);

-- 3. Sector por rubro que quedó apuntando a un sector inactivo ----------------------------------------------------
DECLARE @rubros int;
DELETE r FROM dbo.PROD_RUBRO_SECTOR r
JOIN dbo.PROD_SECTOR s ON LTRIM(RTRIM(s.Descripcion)) = LTRIM(RTRIM(r.Sector))
WHERE s.Activo = 0;
SET @rubros = @@ROWCOUNT;

-- Resumen --------------------------------------------------------------------------------------------------------
SELECT CONVERT(varchar(4), s.Codigo) AS Codigo, CONVERT(varchar(40), s.Descripcion) AS Sector, s.Activo,
       (SELECT COUNT(*) FROM dbo.PROD_ARTICULO p WHERE LTRIM(RTRIM(p.Sector)) = LTRIM(RTRIM(s.Descripcion))) AS Articulos
FROM dbo.PROD_SECTOR s ORDER BY s.Activo DESC, s.Orden;

SELECT (SELECT COUNT(*) FROM #art) AS ArticulosConSector,
       (SELECT COUNT(*) FROM dbo.V_MA_ARTICULOS a WHERE NOT EXISTS (SELECT 1 FROM #art x WHERE x.Articulo = LTRIM(RTRIM(a.IDARTICULO)) COLLATE DATABASE_DEFAULT)) AS ArticulosSinFamilia,
       @rubros AS SectoresPorRubroQuitados;

DROP TABLE #fam;
DROP TABLE #art;

IF N'$(Modo)' = N'COMMIT'
BEGIN
    COMMIT;
    PRINT N'GRABADO.';
END
ELSE
BEGIN
    ROLLBACK;
    PRINT N'ENSAYO: no se grabó nada.';
END
