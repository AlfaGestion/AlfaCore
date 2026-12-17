/*
    DATOS DE PRUEBA · La Nueva (solo bases de prueba: LANUEVA_PRUEBAS). NO es un update automático.
    Prepara lo que la simulación de producción (24/12) necesita y la base no tenía:
      1. Sectores nuevos (Cocina, Cafeteria, Armado de boxes) y sector por rubro.
      2. Fórmulas faltantes: Triples Surtidos (antes 1 triple J&Q), Tostado (2 triples c/u) y Box frío (receta de la simulación).
      3. Marca de producción (PROCEDENCIA = PRODUCCION) en los artículos que se elaboran en un sector.
      4. Tandas por artículo (PROD_ARTICULO).
      5. Stock inicial inventado (comprobante SI 'SEEDLN...'), que NO es un comprobante real: lleva el saldo de cada
         artículo al valor de prueba. Para deshacerlo: DELETE dbo.V_MV_STOCK WHERE TC = 'SI' AND IDCOMPROBANTE LIKE 'SEEDLN%'.
    Fetas por pan: la búsqueda en internet no dio una cifra confiable para el bloque de pan inglés (solo 20-24 fetas por pan de molde
    chico), así que se respetan las equivalencias que el cliente ya tenía en S_TA_EQUIV (50 fetas por bloque, y otras dos
    que no coinciden entre sí: 5 kgmi × 15 y 11,5 kg): hay que confirmarlas con el cliente. La simulación usa 100.
    Idempotente. Ejecutar con:  sqlcmd -S <server> -U <user> -d LANUEVA_PRUEBAS -f i:65001 -i DATOS_PRUEBA_LA_NUEVA.sql
    Con -v Modo=ROLLBACK ensaya todo y revierte.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
BEGIN TRAN;

-- 1. Sectores ---------------------------------------------------------------------------------------------------
DECLARE @sectores nvarchar(300) = N'Panaderia;Confiteria;Sandwicheria;Cocina;Cafeteria;Armado de boxes;Varios';
UPDATE dbo.TA_CONFIGURACION SET VALOR = @sectores, FechaHora_Modificacion = GETDATE() WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'PROD_SECTORES';
IF @@ROWCOUNT = 0 INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'PRODUCCION', N'PROD_SECTORES', @sectores, GETDATE());

DECLARE @rs TABLE (Rubro nvarchar(10), Sector nvarchar(60));
INSERT INTO @rs VALUES (N'004', N'Panaderia'), (N'046', N'Panaderia'), (N'047', N'Panaderia'), (N'048', N'Panaderia'),
    (N'013', N'Confiteria'), (N'035', N'Confiteria'), (N'060', N'Confiteria'),
    (N'031', N'Sandwicheria'), (N'034', N'Sandwicheria'),
    (N'059', N'Cocina'), (N'061', N'Cocina'),
    (N'014', N'Cafeteria'), (N'058', N'Armado de boxes');
DELETE r FROM dbo.PROD_RUBRO_SECTOR r JOIN @rs x ON LTRIM(RTRIM(r.Rubro)) = x.Rubro;
INSERT INTO dbo.PROD_RUBRO_SECTOR (Rubro, Sector, FechaHora) SELECT Rubro, Sector, GETDATE() FROM @rs;

-- 2. Fórmulas ----------------------------------------------------------------------------------------------------
-- Triples Surtidos (225): pan + rellenos como el J&Q, en vez de "1 triple J&Q".
IF EXISTS (SELECT 1 FROM dbo.V_MA_INSUMOS WHERE LTRIM(IdArticulo) = N'225' AND LTRIM(IdArticuloInsumo) = N'224')
BEGIN
    DELETE FROM dbo.V_MA_INSUMOS WHERE LTRIM(IdArticulo) = N'225' AND LTRIM(IdArticuloInsumo) = N'224';
    INSERT INTO dbo.V_MA_INSUMOS (IdArticulo, IdUnidadInsumo, IdArticuloInsumo, Cantidad)
    SELECT RIGHT(REPLICATE(N' ', 25) + N'225', 25), f.IdUnidadInsumo, f.IdArticuloInsumo, f.Cantidad
    FROM dbo.V_MA_INSUMOS f WHERE LTRIM(f.IdArticulo) = N'224';
END

-- Tostado J&Q x2 (1280950) = 4 triples J&Q (2 por tostado). Box frío (1281349) = receta de la simulación.
DECLARE @f TABLE (Articulo nvarchar(20), Insumo nvarchar(20), Unidad nvarchar(10), Cantidad float);
INSERT INTO @f VALUES
    (N'1280950', N'224', N'1', 4),
    (N'1281349', N'1281063', N'1', 0.4), (N'1281349', N'1281390', N'1', 4), (N'1281349', N'254', N'1', 4),
    (N'1281349', N'224', N'1', 4), (N'1281349', N'260', N'1', 4), (N'1281349', N'272', N'1', 6);
DELETE x FROM @f x WHERE EXISTS (SELECT 1 FROM dbo.V_MA_INSUMOS i WHERE LTRIM(i.IdArticulo) = x.Articulo AND LTRIM(i.IdArticuloInsumo) = x.Insumo);
INSERT INTO dbo.V_MA_INSUMOS (IdArticulo, IdUnidadInsumo, IdArticuloInsumo, Cantidad)
SELECT RIGHT(REPLICATE(N' ', 25) + x.Articulo, 25), (SELECT TOP 1 u.IdUnidad FROM dbo.V_TA_Unidad u WHERE LTRIM(RTRIM(u.IdUnidad)) = x.Unidad), RIGHT(REPLICATE(N' ', 25) + x.Insumo, 25), x.Cantidad
FROM @f x;

-- 3. Marca de producción ------------------------------------------------------------------------------------------
UPDATE dbo.V_MA_ARTICULOS SET PROCEDENCIA = N'PRODUCCION'
WHERE LTRIM(RTRIM(IDARTICULO)) IN (N'225', N'240', N'254', N'260', N'272', N'1281390', N'1281063', N'1280950', N'1281349')
  AND UPPER(LTRIM(RTRIM(ISNULL(PROCEDENCIA, N'')))) <> N'PRODUCCION';

-- 4. Tandas -------------------------------------------------------------------------------------------------------
DECLARE @t TABLE (Articulo nvarchar(20), Tanda decimal(18,4));
INSERT INTO @t VALUES (N'224', 24), (N'225', 24), (N'240', 12), (N'254', 12), (N'260', 12), (N'272', 12), (N'1281390', 12),
    (N'1281063', 1), (N'1280950', 2), (N'1281349', 1), (N'1', 5), (N'32', 24), (N'68', 5), (N'278', 6);
UPDATE p SET Tanda = t.Tanda, FechaHora = GETDATE() FROM dbo.PROD_ARTICULO p JOIN @t t ON LTRIM(RTRIM(p.Articulo)) = t.Articulo;
INSERT INTO dbo.PROD_ARTICULO (Articulo, Tanda, Sector, FechaHora)
SELECT t.Articulo, t.Tanda, N'', GETDATE() FROM @t t WHERE NOT EXISTS (SELECT 1 FROM dbo.PROD_ARTICULO p WHERE LTRIM(RTRIM(p.Articulo)) = t.Articulo);

-- 5. Stock inicial inventado ---------------------------------------------------------------------------------------
-- Terminados y materias primas de las fórmulas usadas. Lleva el saldo actual (hoy muy negativo) al objetivo.
DECLARE @obj TABLE (Articulo nvarchar(20), Objetivo float);
INSERT INTO @obj VALUES
    (N'224', 60), (N'225', 40), (N'240', 30), (N'254', 80), (N'260', 60), (N'272', 100), (N'1281390', 40), (N'1281063', 6),
    (N'1280950', 10), (N'1281349', 3), (N'278', 10), (N'1', 40), (N'32', 100), (N'68', 15), (N'30', 15),
    (N'1280957', 6);
-- Materias primas de esas fórmulas: lo que alcance para varios días, según la unidad del artículo.
INSERT INTO @obj
SELECT DISTINCT LTRIM(f.IdArticuloInsumo),
       CASE LOWER(LTRIM(RTRIM(ISNULL(a.IDUNIDAD, N'')))) WHEN N'gr' THEN 30000 WHEN N'kg' THEN 300 WHEN N'ft' THEN 2000 ELSE 500 END
FROM dbo.V_MA_INSUMOS f JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = LTRIM(RTRIM(f.IdArticuloInsumo))
WHERE LTRIM(f.IdArticulo) IN (N'1', N'32', N'68', N'224', N'225', N'240', N'254', N'278', N'1280950', N'1281349')
  AND LEFT(LTRIM(f.IdArticuloInsumo), 1) <> N'*'
  AND NOT EXISTS (SELECT 1 FROM @obj o WHERE o.Articulo = LTRIM(f.IdArticuloInsumo));

DECLARE @dep nvarchar(20) = (SELECT TOP 1 IdDeposito FROM dbo.V_MV_STOCK WHERE TC = N'FP' AND IdDeposito IS NOT NULL ORDER BY ID DESC);
DECLARE @mot nvarchar(20) = (SELECT TOP 1 IdMotivoStock FROM dbo.V_MV_STOCK WHERE TC = N'FP' AND IdMotivoStock IS NOT NULL ORDER BY ID DESC);
DECLARE @une nvarchar(20) = (SELECT TOP 1 UNEGOCIO FROM dbo.V_MV_STOCK WHERE TC = N'FP' ORDER BY ID DESC);
DECLARE @comp nvarchar(30) = N'SEEDLN' + CONVERT(nvarchar(6), GETDATE(), 12);

-- Idempotente: se rehace el stock inicial del día.
DELETE FROM dbo.V_MV_STOCK WHERE TC = N'SI' AND IDCOMPROBANTE = @comp;
INSERT INTO dbo.V_MV_STOCK (TC, IDCOMPROBANTE, IDCOMPLEMENTO, SECUENCIA, FECHA, IDArticulo, Descripcion, IDUnidad, CantidadUD, Cantidad,
                            Costo, PrecioVenta, CuentaProveedor, IdDeposito, IdMotivoStock, Revisado, Anulado, UNEGOCIO, EQUIV_UDBASE)
SELECT N'SI', @comp, 0, ROW_NUMBER() OVER (ORDER BY o.Articulo), GETDATE(), a.IDARTICULO, ISNULL(a.DESCRIPCION, N''), a.IDUNIDAD,
       o.Objetivo - ISNULL(s.Saldo, 0), o.Objetivo - ISNULL(s.Saldo, 0), 0, 0, N'', @dep, @mot, 0, 0, @une, 1
FROM @obj o
JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = o.Articulo
OUTER APPLY (SELECT SUM(ISNULL(m.CantidadUD, 0)) AS Saldo FROM dbo.V_MV_STOCK m
             WHERE ISNULL(m.Anulado, 0) = 0 AND LTRIM(RTRIM(m.IDArticulo)) = LTRIM(RTRIM(a.IDARTICULO))) s;

-- Verificación --------------------------------------------------------------------------------------------------------
SELECT 'stock' AS Dato, LTRIM(a.IDARTICULO) AS Articulo, LEFT(a.DESCRIPCION, 34) AS Descripcion, LTRIM(a.IDUNIDAD) AS Unidad,
       SUM(m.CantidadUD) AS Saldo
FROM dbo.V_MV_STOCK m JOIN dbo.V_MA_ARTICULOS a ON LTRIM(RTRIM(a.IDARTICULO)) = LTRIM(RTRIM(m.IDArticulo))
WHERE ISNULL(m.Anulado, 0) = 0 AND LTRIM(RTRIM(m.IDArticulo)) IN (SELECT LTRIM(RTRIM(IDArticulo)) FROM dbo.V_MV_STOCK WHERE TC = N'SI' AND IDCOMPROBANTE = @comp)
GROUP BY a.IDARTICULO, a.DESCRIPCION, a.IDUNIDAD ORDER BY 2;

IF N'$(Modo)' = N'ROLLBACK' BEGIN ROLLBACK; PRINT 'ENSAYO: revertido'; END ELSE BEGIN COMMIT; PRINT 'CONFIRMADO'; END
