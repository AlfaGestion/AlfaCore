/*
    PEDIDOS DE PRUEBA · La Nueva, 24/12 (solo bases de prueba, NO es un update automático).
    Carga las 10 notas de pedido de la simulación (101 a 110) clonando la estructura de una NP real de la base, para probar
    Preparación de pedidos, Plan de producción y Comandas por sector con datos parecidos a Nochebuena.
    Los pedidos llevan el punto de venta 9998 (999800000101X…999800000110X) y cliente de ejemplo. Para quitarlos:
      DELETE dbo.V_MV_CPTEINSUMOS WHERE TC = 'NP' AND IDCOMPROBANTE LIKE '9998%';  DELETE dbo.V_MV_CPTE WHERE TC = 'NP' AND IDCOMPROBANTE LIKE '9998%';
    Idempotente. Con -v Modo=ROLLBACK ensaya y revierte.  sqlcmd ... -f i:65001 -i PEDIDOS_PRUEBA_24_12.sql
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
BEGIN TRAN;

DECLARE @plantilla int = (SELECT TOP 1 ID FROM dbo.V_MV_CPTE WHERE TC = N'NP' AND IDCOMPROBANTE NOT LIKE N'9998%' AND ISNULL(ANULADA, 0) = 0 ORDER BY ID DESC);
DECLARE @lineaPlantilla int = (SELECT TOP 1 i.ID FROM dbo.V_MV_CPTEINSUMOS i JOIN dbo.V_MV_CPTE c ON c.TC = i.TC AND c.IDCOMPROBANTE = i.IDCOMPROBANTE WHERE c.ID = @plantilla ORDER BY i.ID);
DECLARE @entrega date = '20261224';

DELETE FROM dbo.V_MV_CPTEINSUMOS WHERE TC = N'NP' AND IDCOMPROBANTE LIKE N'9998%';
DELETE FROM dbo.V_MV_CPTE WHERE TC = N'NP' AND IDCOMPROBANTE LIKE N'9998%';

DECLARE @ped TABLE (N int, Cliente nvarchar(60), Hora char(5), Telefono nvarchar(20));
INSERT INTO @ped VALUES (101, N'Ana Pérez', '10:00', N'2210000101'), (102, N'Bruno Sosa', '10:30', N'2210000102'), (103, N'Carla Ruiz', '11:00', N'2210000103'),
    (104, N'Diego Ríos', '11:30', N'2210000104'), (105, N'Elena Díaz', '12:00', N'2210000105'), (106, N'Facundo Vera', '12:30', N'2210000106'),
    (107, N'Gabriela Paz', '16:00', N'2210000107'), (108, N'Hugo Gil', '16:30', N'2210000108'), (109, N'Inés Luna', '17:00', N'2210000109'),
    (110, N'Javier Soto', '18:00', N'2210000110');
-- artículo 'box' = BOX FRIO xa6, 'chip' = Chips J y Queso, 'salad' = Saladitos, 'triple' = Triples J y Queso, 'caliente' = Calentitos,
-- 'matambre' = Matambre, 'pincho' = Pinchos de pollo, 'tostado' = Tostado J y Q x2.
DECLARE @map TABLE (Clave varchar(10), Articulo nvarchar(20));
INSERT INTO @map VALUES ('box', N'1281349'), ('chip', N'254'), ('salad', N'272'), ('triple', N'224'), ('caliente', N'260'), ('matambre', N'1281063'), ('pincho', N'1281390'), ('tostado', N'1280950');
DECLARE @it TABLE (N int, Clave varchar(10), Cant float);
INSERT INTO @it VALUES
 (101,'box',2),(101,'chip',18),(101,'salad',24),
 (102,'triple',24),(102,'caliente',12),
 (103,'box',1),(103,'matambre',4),(103,'pincho',8),
 (104,'chip',36),(104,'salad',40),(104,'triple',18),
 (105,'box',3),(105,'pincho',12),
 (106,'caliente',24),(106,'chip',12),(106,'tostado',5),
 (107,'box',2),(107,'salad',30),(107,'matambre',6),
 (108,'triple',30),(108,'tostado',8),
 (109,'chip',18),(109,'caliente',18),(109,'pincho',10),
 (110,'box',2),(110,'triple',20),(110,'salad',20),(110,'chip',10);

-- Cabeceras: se clona la NP de plantilla columna por columna (menos el ID) y se pisan los datos del pedido.
DECLARE @cols nvarchar(max) = STUFF((SELECT N',' + QUOTENAME(name) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.V_MV_CPTE') AND is_identity = 0 AND is_computed = 0 ORDER BY column_id FOR XML PATH(N''), TYPE).value('.', 'nvarchar(max)'), 1, 1, N'');
DECLARE @sql nvarchar(max) = N'INSERT INTO dbo.V_MV_CPTE (' + @cols + N') SELECT ' + REPLACE(@cols, N'[IDCOMPROBANTE]', N'@c') + N' FROM dbo.V_MV_CPTE WHERE ID = @p';
DECLARE @n int, @c nvarchar(13);
DECLARE cur CURSOR LOCAL FAST_FORWARD FOR SELECT N FROM @ped ORDER BY N;
OPEN cur; FETCH NEXT FROM cur INTO @n;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @c = N'9998' + RIGHT(N'00000000' + CONVERT(nvarchar(8), @n), 8) + N'X';
    EXEC sp_executesql @sql, N'@p int, @c nvarchar(13)', @p = @plantilla, @c = @c;
    UPDATE dbo.V_MV_CPTE SET IDCOMPROBANTE = @c, FECHA = '20261217', FechaEntrega = DATEADD(MINUTE, DATEDIFF(MINUTE, 0, CONVERT(time, p.Hora)), CONVERT(datetime, @entrega)),
           NOMBRE = p.Cliente, TELEFONO = p.Telefono, FINALIZADA = 0, ANULADA = 0, OBSERVACIONES = N'Pedido de prueba (simulación 24/12)'
    FROM dbo.V_MV_CPTE, @ped p
    WHERE dbo.V_MV_CPTE.ID = (SELECT MAX(ID) FROM dbo.V_MV_CPTE WHERE TC = N'NP') AND p.N = @n;
    FETCH NEXT FROM cur INTO @n;
END
CLOSE cur; DEALLOCATE cur;

-- Líneas: se clona la línea de plantilla por cada artículo.
DECLARE @lcols nvarchar(max) = STUFF((SELECT N',' + QUOTENAME(name) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.V_MV_CPTEINSUMOS') AND is_identity = 0 AND is_computed = 0 ORDER BY column_id FOR XML PATH(N''), TYPE).value('.', 'nvarchar(max)'), 1, 1, N'');
DECLARE @lsql nvarchar(max) = N'INSERT INTO dbo.V_MV_CPTEINSUMOS (' + @lcols + N') SELECT ' + REPLACE(REPLACE(@lcols, N'[IDCOMPROBANTE]', N'@c'), N'[SECUENCIA]', N'@s') + N' FROM dbo.V_MV_CPTEINSUMOS WHERE ID = @p';
DECLARE @clave varchar(10), @cant float, @sec int, @art nvarchar(25);
DECLARE cur2 CURSOR LOCAL FAST_FORWARD FOR SELECT N, Clave, Cant FROM @it ORDER BY N;
OPEN cur2; FETCH NEXT FROM cur2 INTO @n, @clave, @cant;
DECLARE @prev int = 0; SET @sec = 0;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF @n <> @prev BEGIN SET @sec = 0; SET @prev = @n; END
    SET @sec += 1;
    SET @c = N'9998' + RIGHT(N'00000000' + CONVERT(nvarchar(8), @n), 8) + N'X';
    EXEC sp_executesql @lsql, N'@p int, @c nvarchar(13), @s int', @p = @lineaPlantilla, @c = @c, @s = @sec;
    UPDATE i SET TC = N'NP', IDCOMPROBANTE = @c, SECUENCIA = @sec, IDARTICULO = a.IDARTICULO, DESCRIPCION = LEFT(a.DESCRIPCION, 100), IDUNIDAD = a.IDUNIDAD,
           CANTIDAD = @cant, CANTIDADUD = @cant, CANTIDADPREPARADA = 0, CANTIDADAFACTURAR = @cant, CANTIDADPREPARADAUD = 0, CANTIDADAFACTURARUD = @cant,
           IMPORTE = a.PRECIO1 * @cant, IMPORTE_S_IVA = a.PRECIO1 * @cant, TOTAL = a.PRECIO1 * @cant, TotalFinal = a.PRECIO1 * @cant, IMPORTE_UD = a.PRECIO1 * @cant, ImporteDto = 0, PorcDto = 0
    FROM dbo.V_MV_CPTEINSUMOS i, dbo.V_MA_ARTICULOS a
    WHERE i.ID = (SELECT MAX(ID) FROM dbo.V_MV_CPTEINSUMOS) AND LTRIM(RTRIM(a.IDARTICULO)) = (SELECT Articulo FROM @map WHERE Clave = @clave);
    FETCH NEXT FROM cur2 INTO @n, @clave, @cant;
END
CLOSE cur2; DEALLOCATE cur2;

UPDATE c SET IMPORTE = t.Total
FROM dbo.V_MV_CPTE c JOIN (SELECT IDCOMPROBANTE, SUM(TOTAL) AS Total FROM dbo.V_MV_CPTEINSUMOS WHERE TC = N'NP' AND IDCOMPROBANTE LIKE N'9998%' GROUP BY IDCOMPROBANTE) t ON t.IDCOMPROBANTE = c.IDCOMPROBANTE
WHERE c.TC = N'NP';

SELECT 'pedido' AS Dato, c.IDCOMPROBANTE, c.NOMBRE, CONVERT(varchar(16), c.FechaEntrega, 120) AS Entrega, c.IMPORTE,
       (SELECT COUNT(*) FROM dbo.V_MV_CPTEINSUMOS i WHERE i.TC = c.TC AND i.IDCOMPROBANTE = c.IDCOMPROBANTE) AS Lineas
FROM dbo.V_MV_CPTE c WHERE c.TC = N'NP' AND c.IDCOMPROBANTE LIKE N'9998%' ORDER BY c.IDCOMPROBANTE;

IF N'$(Modo)' = N'ROLLBACK' BEGIN ROLLBACK; PRINT 'ENSAYO: revertido'; END ELSE BEGIN COMMIT; PRINT 'CONFIRMADO'; END
