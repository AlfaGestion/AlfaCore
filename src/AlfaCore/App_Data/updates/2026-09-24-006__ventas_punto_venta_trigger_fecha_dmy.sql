/*
  Corrige el trigger histórico de asientos que hacía CAST(VALOR AS datetime)
  sobre fechas argentinas almacenadas como texto (dd/MM/yyyy). En conexiones
  con DATEFORMAT mdy, valores como 31/12/2024 provocaban "nvarchar en
  datetime fuera de intervalo" al crear el asiento de una factura.
*/
IF OBJECT_ID(N'dbo.MV_Asientos_ValidaFechas', N'TR') IS NULL
    RETURN;

-- Se usa siempre CONVERT estilo 103 y no TRY_CONVERT: hay bases que informan compatibilidad 130 y aun así
-- no reconocen TRY_CONVERT (ESQUEL, 2026-12-18), además de las de SQL 2008.
DECLARE @Definicion nvarchar(max) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.MV_Asientos_ValidaFechas', N'TR'));
IF @Definicion IS NULL
    RETURN;

SET @Definicion = REPLACE(
    @Definicion,
    N'CAST(VALOR AS DATETIME)',
    N'CONVERT(datetime, NULLIF(LTRIM(RTRIM(VALOR)), ''''), 103)');
SET @Definicion = REPLACE(
    @Definicion,
    N'CAST(VALOR AS datetime)',
    N'CONVERT(datetime, NULLIF(LTRIM(RTRIM(VALOR)), ''''), 103)');
SET @Definicion = REPLACE(@Definicion, N'CREATE TRIGGER', N'ALTER TRIGGER');
SET @Definicion = REPLACE(@Definicion, N'CREATE  TRIGGER', N'ALTER TRIGGER');

EXEC sys.sp_executesql @Definicion;
