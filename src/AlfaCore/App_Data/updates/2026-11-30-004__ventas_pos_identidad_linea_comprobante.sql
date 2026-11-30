SET NOCOUNT ON;

DECLARE @id int = OBJECT_ID(N'dbo.sp_web_CpteInsumos', N'P');
DECLARE @definicion nvarchar(max), @ansi bit, @quoted bit;

SELECT @definicion = definition, @ansi = uses_ansi_nulls, @quoted = uses_quoted_identifier
FROM sys.sql_modules
WHERE object_id = @id;

IF @definicion IS NULL
BEGIN
    RAISERROR(N'No se encontró una definición visible de dbo.sp_web_CpteInsumos.', 16, 1);
    RETURN;
END;

-- Se conserva la definición instalada, incluidos los cálculos y permisos.
-- Solo se admite la forma conocida del INSERT y del parámetro de salida.
DECLARE @lf nchar(1) = NCHAR(10);
DECLARE @insert nvarchar(80) = N'INSERT INTO V_MV_CPTEINSUMOS' + @lf;
-- La línea VALUES puede venir sangrada con espacios o tabulaciones (FERNANDEZF2 usa tabulaciones).
DECLARE @values nvarchar(16) = N'VALUES' + @lf;
DECLARE @anterior nvarchar(80) = N'SET @pIdVMVCpteInsumosRES = @@IDENTITY';
DECLARE @captura nvarchar(80) = N'    OUTPUT INSERTED.ID INTO @DetalleInsertado (ID)' + @lf;
DECLARE @salida nvarchar(100) = N'SET @pIdVMVCpteInsumosRES = (SELECT ID FROM @DetalleInsertado)';

SET @definicion = LTRIM(REPLACE(REPLACE(@definicion, NCHAR(13) + @lf, @lf), NCHAR(13), @lf));
-- LTRIM solo quita espacios: hay bases con líneas en blanco o tabulaciones antes del CREATE (ej. FERNANDEZF2).
WHILE DATALENGTH(@definicion) > 0 AND LEFT(@definicion, 1) IN (N' ', NCHAR(9), @lf)
    SET @definicion = STUFF(@definicion, 1, 1, N'');

IF CHARINDEX(@captura, @definicion COLLATE Latin1_General_BIN2) > 0
   AND CHARINDEX(@salida, @definicion COLLATE Latin1_General_BIN2) > 0
    RETURN;

DECLARE @posInsert int = CHARINDEX(@insert, @definicion COLLATE Latin1_General_BIN2);
DECLARE @posValues int = CHARINDEX(@values, @definicion COLLATE Latin1_General_BIN2, @posInsert);
DECLARE @posAnterior int = CHARINDEX(@anterior, @definicion COLLATE Latin1_General_BIN2);

-- Inicio de la línea de VALUES: se retrocede sobre la sangría; antes tiene que haber un salto de línea.
DECLARE @inicioValues int = @posValues;
WHILE @inicioValues > 1 AND SUBSTRING(@definicion, @inicioValues - 1, 1) IN (N' ', NCHAR(9))
    SET @inicioValues = @inicioValues - 1;

IF @posInsert = 0 OR @posValues <= @posInsert OR @posAnterior <= @posValues
   OR @inicioValues <= 1 OR SUBSTRING(@definicion, @inicioValues - 1, 1) <> @lf
   OR CHARINDEX(@insert, @definicion COLLATE Latin1_General_BIN2, @posInsert + 1) > 0
   OR CHARINDEX(@anterior, @definicion COLLATE Latin1_General_BIN2, @posAnterior + 1) > 0
   OR CHARINDEX(N'@DetalleInsertado', @definicion COLLATE Latin1_General_BIN2) > 0
BEGIN
    RAISERROR(N'La definición de dbo.sp_web_CpteInsumos difiere de la versión esperada. Revisá el alta de detalle antes de aplicar esta actualización.', 16, 1);
    RETURN;
END;

SET @definicion = STUFF(@definicion, @posAnterior, LEN(@anterior), @salida);
SET @definicion = STUFF(@definicion, @inicioValues, 0, @captura);
SET @definicion = STUFF(@definicion, @posInsert, 0, N'DECLARE @DetalleInsertado TABLE (ID int NOT NULL);' + @lf + N'    ');

IF @definicion LIKE N'CREATE PROCEDURE %'
    SET @definicion = STUFF(@definicion, 1, LEN(N'CREATE'), N'ALTER');
ELSE IF @definicion NOT LIKE N'ALTER PROCEDURE %'
BEGIN
    RAISERROR(N'No se reconoce el encabezado de dbo.sp_web_CpteInsumos.', 16, 1);
    RETURN;
END;

DECLARE @aplicar nvarchar(250) =
    N'SET ANSI_NULLS ' + CASE WHEN @ansi = 1 THEN N'ON' ELSE N'OFF' END
    + N'; SET QUOTED_IDENTIFIER ' + CASE WHEN @quoted = 1 THEN N'ON' ELSE N'OFF' END
    + N'; EXEC sys.sp_executesql @Definicion;';

EXEC sys.sp_executesql @aplicar, N'@Definicion nvarchar(max)', @Definicion = @definicion;
