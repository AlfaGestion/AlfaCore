-- Consultas con IA (MCP y Consultas con IA de AlfaCore): movimientos de stock.
--
-- Pedido (10/12/2026): la IA solo tenia stock actual por deposito (dir.vw_Stock) y stock critico. Para el stock a una fecha,
-- la ficha de stock de un articulo (Stock > Reportes de Stock > Ficha de Stock en Alfa Gestion) y el ultimo movimiento hace
-- falta cada renglon de V_MV_Stock:
--   dir.vw_StockMovimientos  un renglon por movimiento no anulado. Cantidad con signo, en unidad base (como dir.vw_Stock).
--                            ArticuloClave = IDArticulo tal cual esta grabado (en muchas bases con espacios a la izquierda):
--                            filtrar por ArticuloClave para usar el indice (IDArticulo, FECHA, IdDeposito); ArticuloCodigo
--                            es el codigo sin espacios, para mostrar y para unir con dir.vw_Articulos / dir.vw_Stock.
--
-- Seguro: DROP + CREATE en transaccion; si no compila, queda la anterior y el error va a IA_MCP_ESQUEMA_ERRORES.
-- Idempotente. Sin APPLY ni funciones de ventana (compatibilidad 80).

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_StockMovimientos', N'V') IS NOT NULL DROP VIEW dir.vw_StockMovimientos;
    EXEC(N'CREATE VIEW dir.vw_StockMovimientos
AS
SELECT
    s.ID                                                          AS Id,
    s.FECHA                                                       AS Fecha,
    LTRIM(RTRIM(ISNULL(s.TC, N'''')))                               AS Tc,
    CASE WHEN LEN(s.IDCOMPROBANTE) = 13
         THEN LEFT(s.IDCOMPROBANTE, 4) + N''-'' + SUBSTRING(s.IDCOMPROBANTE, 5, 8) + N'' '' + RIGHT(s.IDCOMPROBANTE, 1)
         ELSE LTRIM(RTRIM(ISNULL(s.IDCOMPROBANTE, N''''))) END       AS Comprobante,
    s.IDArticulo                                                  AS ArticuloClave,
    LTRIM(RTRIM(s.IDArticulo))                                    AS ArticuloCodigo,
    LTRIM(RTRIM(ISNULL(s.IdDeposito, N'''')))                       AS DepositoCodigo,
    ISNULL(LTRIM(RTRIM(d.Descripcion)), N'''')                      AS DepositoNombre,
    CAST(ISNULL(s.Cantidad, 0) AS decimal(18,4))                  AS Cantidad,
    LTRIM(RTRIM(ISNULL(s.IdMotivoStock, N'''')))                    AS MotivoCodigo,
    LTRIM(RTRIM(ISNULL(s.IDDEPOSITO_DESTINO, N'''')))               AS DepositoDestinoCodigo,
    LTRIM(RTRIM(ISNULL(s.CuentaProveedor, N'''')))                  AS CuentaCodigo,
    LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                      AS CuentaNombre,
    LTRIM(RTRIM(ISNULL(s.TC_Origen, N'''')))                        AS TcOrigen,
    LTRIM(RTRIM(ISNULL(s.IdComprobante_Origen, N'''')))             AS ComprobanteOrigen,
    LTRIM(RTRIM(ISNULL(s.UNEGOCIO, N'''')))                         AS UnidadNegocio
FROM dbo.V_MV_Stock s
LEFT JOIN dbo.V_TA_Deposito d ON d.IdDeposito = s.IdDeposito
LEFT JOIN dbo.MA_CUENTAS c    ON c.CODIGO = s.CuentaProveedor
WHERE s.Anulado = 0');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_StockMovimientos (2026-12-10-003): ' + ERROR_MESSAGE();
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
END CATCH

IF @error IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'IA_MCP_ESQUEMA_ERRORES')
        UPDATE dbo.TA_CONFIGURACION
           SET ValorAux = CASE WHEN ISNULL(CAST(ValorAux AS nvarchar(max)), N'') = N'' THEN @error
                               ELSE CAST(ValorAux AS nvarchar(max)) + NCHAR(10) + @error END
         WHERE CLAVE = N'IA_MCP_ESQUEMA_ERRORES';
    ELSE
        INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, ValorAux, FechaHora_Grabacion)
        VALUES (N'IA_MCP', N'IA_MCP_ESQUEMA_ERRORES', N'', N'Vistas del esquema dir que no se pudieron crear en esta base (vacio = todo bien). Lo escribe la actualizacion del MCP.', @error, GETDATE());
END
GO
