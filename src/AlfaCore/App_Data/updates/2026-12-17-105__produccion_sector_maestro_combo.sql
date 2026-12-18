/*
    2026-12-17 · Producción: maestro de sectores y marca «Es combo» del artículo.
    1. PROD_SECTOR: maestro de sectores de producción (Codigo varchar(4) como el resto de los maestros, Descripcion, Orden,
       Activo). Se carga con los sectores que ya existían (lista PROD_SECTORES de TA_CONFIGURACION y los nombres que ya usan
       artículos, rubros y órdenes). El resto de las tablas de producción sigue guardando el sector por su descripción.
    2. PROD_ARTICULO.EsCombo: marca explícita de combo (pack que se arma al vender con otros artículos). Al crearla se
       marcan los artículos que hoy ya actuaban como combo: con fórmula y sin la marca de producción.
    3. Menú web D80-PRODSECTOR (Stock > Sectores de producción). Permiso inicial: quienes ya tienen D80-PRODPLAN.
    Idempotente. Compatibility level 80/100 (sin ROW_NUMBER, STRING_SPLIT ni THROW).
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_SECTOR', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_SECTOR
    (
        Codigo      varchar(4)    NOT NULL CONSTRAINT PK_PROD_SECTOR PRIMARY KEY,
        Descripcion nvarchar(40)  NOT NULL,
        Orden       int           NOT NULL CONSTRAINT DF_PROD_SECTOR_Orden DEFAULT (0),
        Activo      bit           NOT NULL CONSTRAINT DF_PROD_SECTOR_Activo DEFAULT (1),
        FechaHora   datetime      NOT NULL CONSTRAINT DF_PROD_SECTOR_Fecha DEFAULT (GETDATE())
    );
    CREATE UNIQUE INDEX UX_PROD_SECTOR_Descripcion ON dbo.PROD_SECTOR (Descripcion);
END
GO

-- Carga inicial con los sectores que ya se usaban. Solo si el maestro está vacío.
IF OBJECT_ID(N'dbo.PROD_SECTOR', N'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.PROD_SECTOR)
BEGIN
    DECLARE @src TABLE (Id int IDENTITY(1,1), Nombre nvarchar(40) NOT NULL);
    DECLARE @texto nvarchar(max), @pos int, @item nvarchar(400);

    IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
        SELECT TOP (1) @texto = LTRIM(RTRIM(ISNULL(NULLIF(CONVERT(nvarchar(max), ValorAux), N''), VALOR)))
        FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'PROD_SECTORES';

    SET @texto = ISNULL(@texto, N'');
    WHILE LEN(@texto) > 0
    BEGIN
        SET @pos = CHARINDEX(N';', @texto);
        IF @pos = 0 SET @pos = LEN(@texto) + 1;
        SET @item = LTRIM(RTRIM(LEFT(@texto, @pos - 1)));
        SET @texto = SUBSTRING(@texto, @pos + 1, LEN(@texto));
        IF LEN(@item) > 0 AND NOT EXISTS (SELECT 1 FROM @src WHERE Nombre = LEFT(@item, 40))
            INSERT INTO @src (Nombre) VALUES (LEFT(@item, 40));
    END

    IF OBJECT_ID(N'dbo.PROD_RUBRO_SECTOR', N'U') IS NOT NULL
        INSERT INTO @src (Nombre)
        SELECT DISTINCT LEFT(LTRIM(RTRIM(s.Sector)), 40) FROM dbo.PROD_RUBRO_SECTOR s
        WHERE LEN(LTRIM(RTRIM(s.Sector))) > 0 AND NOT EXISTS (SELECT 1 FROM @src x WHERE x.Nombre = LEFT(LTRIM(RTRIM(s.Sector)), 40));
    IF OBJECT_ID(N'dbo.PROD_ARTICULO', N'U') IS NOT NULL
        INSERT INTO @src (Nombre)
        SELECT DISTINCT LEFT(LTRIM(RTRIM(s.Sector)), 40) FROM dbo.PROD_ARTICULO s
        WHERE LEN(LTRIM(RTRIM(s.Sector))) > 0 AND NOT EXISTS (SELECT 1 FROM @src x WHERE x.Nombre = LEFT(LTRIM(RTRIM(s.Sector)), 40));
    IF OBJECT_ID(N'dbo.PROD_OP', N'U') IS NOT NULL
        INSERT INTO @src (Nombre)
        SELECT DISTINCT LEFT(LTRIM(RTRIM(s.Sector)), 40) FROM dbo.PROD_OP s
        WHERE LEN(LTRIM(RTRIM(s.Sector))) > 0 AND NOT EXISTS (SELECT 1 FROM @src x WHERE x.Nombre = LEFT(LTRIM(RTRIM(s.Sector)), 40));

    -- Códigos numéricos alineados a la derecha (blancos a la izquierda), como los demás maestros.
    INSERT INTO dbo.PROD_SECTOR (Codigo, Descripcion, Orden, Activo, FechaHora)
    SELECT RIGHT('    ' + CONVERT(varchar(4), s.Id), 4), s.Nombre, s.Id * 10, 1, GETDATE()
    FROM @src s WHERE s.Id <= 9999;
END
GO

-- PROD_ARTICULO.EsCombo. La primera vez se marcan los artículos que ya se comportaban como combo.
IF OBJECT_ID(N'dbo.PROD_ARTICULO', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.PROD_ARTICULO', N'EsCombo') IS NULL
BEGIN
    ALTER TABLE dbo.PROD_ARTICULO ADD EsCombo bit NOT NULL CONSTRAINT DF_PROD_ARTICULO_EsCombo DEFAULT (0);

    IF OBJECT_ID(N'dbo.V_MA_ARTICULOS') IS NOT NULL AND OBJECT_ID(N'dbo.V_MA_INSUMOS') IS NOT NULL
       AND COL_LENGTH(N'dbo.V_MA_ARTICULOS', N'Procedencia') IS NOT NULL
        EXEC sys.sp_executesql N'
        INSERT INTO dbo.PROD_ARTICULO (Articulo, Tanda, Sector, FechaHora, EsCombo)
        SELECT LTRIM(RTRIM(a.IDARTICULO)), 0, N'''', GETDATE(), 1
        FROM dbo.V_MA_ARTICULOS a
        WHERE UPPER(LTRIM(RTRIM(ISNULL(a.Procedencia, '''')))) <> ''PRODUCCION''
          AND EXISTS (SELECT 1 FROM dbo.V_MA_INSUMOS i WHERE LTRIM(RTRIM(i.IdArticulo)) = LTRIM(RTRIM(a.IDARTICULO))
                      AND ISNULL(i.Cantidad, 0) <> 0 AND LEFT(LTRIM(i.IdArticuloInsumo), 1) <> ''*'')
          AND NOT EXISTS (SELECT 1 FROM dbo.PROD_ARTICULO p WHERE LTRIM(RTRIM(p.Articulo)) = LTRIM(RTRIM(a.IDARTICULO)));
        UPDATE p SET EsCombo = 1
        FROM dbo.PROD_ARTICULO p JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = LTRIM(RTRIM(p.Articulo))
        WHERE UPPER(LTRIM(RTRIM(ISNULL(a.Procedencia, '''')))) <> ''PRODUCCION''
          AND EXISTS (SELECT 1 FROM dbo.V_MA_INSUMOS i WHERE LTRIM(RTRIM(i.IdArticulo)) = LTRIM(RTRIM(a.IDARTICULO))
                      AND ISNULL(i.Cantidad, 0) <> 0 AND LEFT(LTRIM(i.IdArticuloInsumo), 1) <> ''*'');';
END
GO

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;
GO
IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

EXEC sys.sp_executesql N'
IF NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODSECTOR'')
    INSERT INTO dbo.ALFACORE_MENU_WEB (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    VALUES (N''ALFA'', N''D80-PRODSECTOR'', N''D80'', N''Sectores de producción'', N''/stock/sectores-produccion'', N''StockSectoresProduccion'', N''bi-diagram-3'', 1, 27, 0);
UPDATE dbo.ALFACORE_MENU_WEB
SET PadreClave = N''D80'', NombreWeb = N''Sectores de producción'', RutaWeb = N''/stock/sectores-produccion'', Componente = N''StockSectoresProduccion'',
    Icono = N''bi-diagram-3'', HabilitadoWeb = 1, OrdenWeb = 27
WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODSECTOR'';';

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'DescripcionWeb') IS NOT NULL
    EXEC sys.sp_executesql N'
    UPDATE dbo.ALFACORE_MENU_WEB
    SET DescripcionWeb = N''Maestro de sectores de producción (panadería, confitería...): código, descripción, orden y si está activo. Cada artículo de producción toma uno.''
    WHERE Menu = N''ALFA'' AND Clave = N''D80-PRODSECTOR'';';

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
    EXEC sys.sp_executesql N'
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(w.Usuario)), LTRIM(RTRIM(w.Sistema)), N''D80-PRODSECTOR'', GETDATE(), N''SYSTEM''
    FROM dbo.ALFACORE_TAREAS_WEB w
    WHERE UPPER(LTRIM(RTRIM(w.Clave))) = N''D80-PRODPLAN''
      AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
                      WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(w.Usuario)))
                        AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(w.Sistema)))
                        AND UPPER(LTRIM(RTRIM(x.Clave))) = N''D80-PRODSECTOR'');';
