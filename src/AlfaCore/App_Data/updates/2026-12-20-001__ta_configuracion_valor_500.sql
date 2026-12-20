/*
    2026-12-20 · TA_CONFIGURACION.VALOR vuelve de nvarchar(max) a nvarchar(500).
    2026-11-26-011__ventas_pos_catalogo_top la habia pasado a nvarchar(max) para GOUR_TOPVTAS (lista Top del POS).
    Los reportes Crystal 8.5 de Alfa Gestion (VB6) no aceptan en una SQL Expression un texto de mas de 510
    caracteres: todo reporte que devuelve TA_CONFIGURACION.VALOR (unos 40: listas de precios, NP pendientes,
    disponibilidad de mercaderia, cartas/sobres, STKFast...) daba "Error in compiling SQL Expression"
    (caso LA NUEVA 20/12/2026, Preparacion de pedidos).
    Solo achica si la columna es nvarchar(max) y ningun valor pasa de 500 caracteres; si hay uno mas largo no
    toca nada. Conserva nulabilidad e intercalacion. Recrea IX_TA_CONFIGURACION_CLAVE (CLAVE) INCLUDE (VALOR).
    PuntoVentaConfigService ya controla el largo de la columna antes de grabar GOUR_TOPVTAS.
    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NULL
    RETURN;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
      AND name = N'VALOR'
      AND max_length = -1
)
    RETURN;

IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE LEN(VALOR) > 500)
    RETURN;

DECLARE @Nulabilidad nvarchar(8);
DECLARE @Intercalacion sysname;

SELECT @Nulabilidad = CASE WHEN is_nullable = 1 THEN N'NULL' ELSE N'NOT NULL' END,
       @Intercalacion = collation_name
FROM sys.columns
WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
  AND name = N'VALOR';

IF EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.TA_CONFIGURACION')
      AND name = N'IX_TA_CONFIGURACION_CLAVE'
)
    DROP INDEX IX_TA_CONFIGURACION_CLAVE ON dbo.TA_CONFIGURACION;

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
