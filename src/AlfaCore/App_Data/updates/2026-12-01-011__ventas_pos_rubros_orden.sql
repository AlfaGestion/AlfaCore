SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.POS_PUNTOVENTA_RUBRO', N'U') IS NULL
    RETURN;

-- Orden de la botonera de rubros por punto de venta (NULL = sin orden elegido: va por descripción).
IF COL_LENGTH(N'dbo.POS_PUNTOVENTA_RUBRO', N'ORDEN') IS NULL
    ALTER TABLE dbo.POS_PUNTOVENTA_RUBRO ADD ORDEN int NULL;
GO

-- Lote aparte: en el mismo lote que el ALTER, SQL Server compila el UPDATE antes de que exista la columna.
-- Los rubros ya cargados conservan el orden que hoy se ve (por descripción).
IF COL_LENGTH(N'dbo.POS_PUNTOVENTA_RUBRO', N'ORDEN') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'dbo.V_TA_Rubros') IS NOT NULL
        UPDATE r
           SET ORDEN = n.Orden
          FROM dbo.POS_PUNTOVENTA_RUBRO r
          JOIN (SELECT p.IDPUNTOVENTA, p.IDRUBRO,
                       ROW_NUMBER() OVER (PARTITION BY p.IDPUNTOVENTA
                                          ORDER BY ISNULL(NULLIF(LTRIM(RTRIM(d.Descripcion)), ''), LTRIM(RTRIM(p.IDRUBRO))), LTRIM(RTRIM(p.IDRUBRO))) AS Orden
                  FROM dbo.POS_PUNTOVENTA_RUBRO p
                  LEFT JOIN dbo.V_TA_Rubros d ON LTRIM(RTRIM(d.IdRubro)) = LTRIM(RTRIM(p.IDRUBRO))
                 WHERE p.ORDEN IS NULL) n
            ON n.IDPUNTOVENTA = r.IDPUNTOVENTA AND n.IDRUBRO = r.IDRUBRO
         WHERE r.ORDEN IS NULL;
    ELSE
        UPDATE r
           SET ORDEN = n.Orden
          FROM dbo.POS_PUNTOVENTA_RUBRO r
          JOIN (SELECT p.IDPUNTOVENTA, p.IDRUBRO,
                       ROW_NUMBER() OVER (PARTITION BY p.IDPUNTOVENTA ORDER BY LTRIM(RTRIM(p.IDRUBRO))) AS Orden
                  FROM dbo.POS_PUNTOVENTA_RUBRO p
                 WHERE p.ORDEN IS NULL) n
            ON n.IDPUNTOVENTA = r.IDPUNTOVENTA AND n.IDRUBRO = r.IDRUBRO
         WHERE r.ORDEN IS NULL;
END;
