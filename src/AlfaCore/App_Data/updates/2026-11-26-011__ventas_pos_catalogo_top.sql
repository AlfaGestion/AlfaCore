/*
    2026-11-26 · Lista Top del POS (GOUR_TOPVTAS en TA_CONFIGURACION): amplia VALOR para que entre la lista.
    [20/12/2026] Amplia hasta nvarchar(500) y no a nvarchar(max): los reportes Crystal 8.5 de Alfa Gestion
    (VB6) no aceptan en una SQL Expression un texto de mas de 510 caracteres (ver
    2026-12-20-001__ta_configuracion_valor_500.sql, que achica las bases que ya quedaron en max).
    Solo amplia si la columna es mas corta que 500; nunca achica. Conserva nulabilidad e intercalacion.
    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NULL
    RETURN;

IF EXISTS
(
    SELECT 1
    FROM sys.columns c
    WHERE c.object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
      AND c.name = N'VALOR'
      AND c.max_length <> -1
      AND c.max_length < 1000   -- nvarchar: 2 bytes por caracter (500 caracteres)
)
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
          AND name = N'IX_TA_CONFIGURACION_CLAVE'
    )
        DROP INDEX IX_TA_CONFIGURACION_CLAVE ON dbo.TA_CONFIGURACION;

    DECLARE @Nulabilidad nvarchar(8);
    DECLARE @Intercalacion sysname;

    SELECT @Nulabilidad = CASE WHEN is_nullable = 1 THEN N'NULL' ELSE N'NOT NULL' END,
           @Intercalacion = collation_name
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
      AND name = N'VALOR';

    DECLARE @Sql nvarchar(400);
    SET @Sql = N'ALTER TABLE dbo.TA_CONFIGURACION ALTER COLUMN VALOR nvarchar(500)'
             + CASE WHEN @Intercalacion IS NULL THEN N'' ELSE N' COLLATE ' + @Intercalacion END
             + N' ' + @Nulabilidad + N';';
    EXEC(@Sql);

    IF NOT EXISTS
    (
        SELECT 1
        FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
          AND name = N'IX_TA_CONFIGURACION_CLAVE'
    )
        CREATE NONCLUSTERED INDEX IX_TA_CONFIGURACION_CLAVE
            ON dbo.TA_CONFIGURACION (CLAVE)
            INCLUDE (VALOR);
END;
