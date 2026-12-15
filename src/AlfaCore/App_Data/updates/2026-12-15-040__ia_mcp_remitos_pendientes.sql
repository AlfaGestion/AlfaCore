-- Consultas con IA (MCP): remitos de venta pendientes de facturar.
--
-- Pedido (15/12/2026): "cuanto tengo en remitos pendientes de facturar?" -> la IA no tenia datos de remitos.
-- Misma logica que el Reporte de Auditoria de AlfaCore (AuditoriaService, RM_SIN_FACTURA / RM_PARCIAL): el remito (V_MV_Cpte, no anulado)
-- se compara con lo aplicado en MV_APLICACION (TCO_ORIGEN = remito) por facturas/proformas/tickets.
--   dir.vw_RemitosPendientes  un renglon por remito de venta: Importe, ImporteFacturado, Pendiente y Estado
--                             (SinFacturar / FacturadoParcial / Facturado / FacturadoDeMas), con DiasAntiguedad.
--
-- Claves nuevas (no pisan):
--   IA_MCP_TC_REMITO          tipos de comprobante remito de venta (por defecto RM).
--   IA_MCP_TC_FACTURA_REMITO  tipos de comprobante que facturan un remito (por defecto FC,FP,TK,TKFC).
--
-- Seguro: DROP + CREATE en transaccion; si no compila, queda la anterior y el error va a IA_MCP_ESQUEMA_ERRORES.
-- Idempotente. Sin APPLY ni funciones de ventana (compatibilidad 80).

INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
SELECT N'IA_MCP', N'IA_MCP_TC_REMITO', N'RM',
       N'Tipos de comprobante remito de venta, separados por coma. Los usa dir.vw_RemitosPendientes.', GETDATE()
WHERE NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'IA_MCP_TC_REMITO');

INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
SELECT N'IA_MCP', N'IA_MCP_TC_FACTURA_REMITO', N'FC,FP,TK,TKFC',
       N'Tipos de comprobante que facturan un remito (lo aplicado por estos tipos cuenta como facturado), separados por coma. Los usa dir.vw_RemitosPendientes.', GETDATE()
WHERE NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE CLAVE = N'IA_MCP_TC_FACTURA_REMITO');
GO

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_RemitosPendientes', N'V') IS NOT NULL DROP VIEW dir.vw_RemitosPendientes;
    EXEC(N'CREATE VIEW dir.vw_RemitosPendientes
AS
SELECT
    x.Tc, x.Comprobante, x.Fecha, x.UnidadNegocio, x.ClienteCodigo, x.ClienteNombre, x.Moneda,
    x.Importe, x.ImporteFacturado, x.Pendiente,
    CASE WHEN x.ImporteFacturado = 0 THEN N''SinFacturar''
         WHEN x.ImporteFacturado < x.Importe THEN N''FacturadoParcial''
         WHEN x.ImporteFacturado = x.Importe THEN N''Facturado''
         ELSE N''FacturadoDeMas'' END                                 AS Estado,
    DATEDIFF(day, x.Fecha, GETDATE())                              AS DiasAntiguedad
FROM (
    SELECT
        LTRIM(RTRIM(c.TC))                                         AS Tc,
        LTRIM(RTRIM(c.IDCOMPROBANTE))                              AS Comprobante,
        c.FECHA                                                    AS Fecha,
        LTRIM(RTRIM(ISNULL(c.UNEGOCIO, N'''')))                      AS UnidadNegocio,
        LTRIM(RTRIM(c.CUENTA))                                     AS ClienteCodigo,
        LTRIM(RTRIM(ISNULL(c.NOMBRE, N'''')))                        AS ClienteNombre,
        LTRIM(RTRIM(ISNULL(c.Moneda, N'''')))                        AS Moneda,
        CAST(ROUND(ISNULL(c.IMPORTE, 0), 2) AS decimal(18,2))      AS Importe,
        CAST(ROUND(ISNULL(a.Aplicado, 0), 2) AS decimal(18,2))     AS ImporteFacturado,
        CAST(ROUND(ISNULL(c.IMPORTE, 0) - ISNULL(a.Aplicado, 0), 2) AS decimal(18,2)) AS Pendiente
    FROM dbo.V_MV_Cpte c
    INNER JOIN (SELECT TOP 1 N'','' + REPLACE(ISNULL(VALOR, N''''), N'' '', N'''') + N'','' AS Lista
                FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_TC_REMITO'') rm
            ON CHARINDEX(N'','' + LTRIM(RTRIM(c.TC)) + N'','', rm.Lista) > 0
    LEFT JOIN (SELECT ap.IDComprobante_Origen AS IdOrigen, SUM(ISNULL(ap.IMPORTE, 0)) AS Aplicado
               FROM dbo.MV_APLICACION ap
               INNER JOIN (SELECT TOP 1 N'','' + REPLACE(ISNULL(VALOR, N''''), N'' '', N'''') + N'','' AS Lista
                           FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_TC_FACTURA_REMITO'') f
                       ON CHARINDEX(N'','' + LTRIM(RTRIM(ap.TC)) + N'','', f.Lista) > 0
               INNER JOIN (SELECT TOP 1 N'','' + REPLACE(ISNULL(VALOR, N''''), N'' '', N'''') + N'','' AS Lista
                           FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_TC_REMITO'') r
                       ON CHARINDEX(N'','' + LTRIM(RTRIM(ap.TCO_ORIGEN)) + N'','', r.Lista) > 0
               GROUP BY ap.IDComprobante_Origen) a
           ON a.IdOrigen = c.IDCOMPROBANTE
    WHERE ISNULL(c.ANULADA, 0) = 0
) x');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_RemitosPendientes (2026-12-15-040): ' + ERROR_MESSAGE();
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
