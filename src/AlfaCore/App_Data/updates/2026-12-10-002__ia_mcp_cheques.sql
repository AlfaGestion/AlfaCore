-- Consultas con IA (MCP y Consultas con IA de AlfaCore): cheques de terceros y cheques propios.
--
-- Pedido (FERNANDEZF2, 10/12/2026): "listado de cheques para depositar agrupados por semana": la IA no tenia datos de cheques.
-- Misma logica que Alfa Gestion (Agenda > Cheques y Caja y Bancos > Reporte Cheques):
--   dir.vw_ChequesTerceros  cheques recibidos (renglon Debe con IdBanco) en cuentas de cartera (MA_CUENTAS.MedioDePago = CH y
--                           TipoVista <> BC). Sale de cartera cuando hay un renglon Haber de la misma cuenta con el mismo numero,
--                           banco e importe (igual que V_ChequesEnCartera): Estado EnCartera / Depositado (destino = cuenta
--                           bancaria, MedioDePago DB) / Entregado (destino = proveedor u otra cuenta). Sin los de importe 0 (anulados).
--   dir.vw_ChequesPropios   cheques emitidos (renglon Haber con numero) en cuentas de cheques diferidos (TipoVista = BC y
--                           MedioDePago = CH), como V_ChequesFirmados. Debitado = tiene el renglon Debe de conciliacion con el
--                           mismo numero; Pendiente = sin conciliar y sin fecha de presentacion (criterio de la Agenda).
--
-- Seguro: DROP + CREATE en transaccion; si no compila, queda la anterior y el error va a IA_MCP_ESQUEMA_ERRORES.
-- Idempotente. Sin APPLY ni funciones de ventana (compatibilidad 80).

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_ChequesTerceros', N'V') IS NOT NULL DROP VIEW dir.vw_ChequesTerceros;
    EXEC(N'CREATE VIEW dir.vw_ChequesTerceros
AS
SELECT
    LTRIM(RTRIM(r.CUENTA))                                        AS CarteraCodigo,
    LTRIM(RTRIM(ISNULL(cc.DESCRIPCION, N'''')))                     AS CarteraNombre,
    LTRIM(RTRIM(ISNULL(r.NroComprobanteBancario, N'''')))           AS Numero,
    LTRIM(RTRIM(ISNULL(r.IdBanco, N'''')))                          AS BancoCodigo,
    LTRIM(RTRIM(ISNULL(b.Descripcion, N'''')))                      AS BancoNombre,
    CAST(r.IMPORTE AS decimal(18,2))                              AS Importe,
    r.FECHA                                                       AS FechaIngreso,
    r.VENCIMIENTO                                                 AS Vencimiento,
    ISNULL(r.Clearing, 0)                                         AS Clearing,
    LTRIM(RTRIM(ISNULL(r.CUENTAORIGEN, N'''')))                     AS ClienteCodigo,
    LTRIM(RTRIM(ISNULL(cl.DESCRIPCION, N'''')))                     AS ClienteNombre,
    LTRIM(RTRIM(ISNULL(r.DETALLE, N'''')))                          AS Detalle,
    LTRIM(RTRIM(ISNULL(r.TC, N''''))) + N'' '' + ISNULL(r.SUCURSAL, N'''') + N''-'' + ISNULL(r.NUMERO, N'''') + N'' '' + ISNULL(r.LETRA, N'''') AS ComprobanteIngreso,
    LTRIM(RTRIM(ISNULL(r.UNEGOCIO, N'''')))                         AS UnidadNegocio,
    CASE WHEN e.CUENTA IS NULL THEN N''EnCartera''
         WHEN d.MedioDePago = N''DB'' THEN N''Depositado''
         ELSE N''Entregado'' END                                  AS Estado,
    e.FechaSalida                                                 AS FechaSalida,
    LTRIM(RTRIM(ISNULL(e.Destino, N'''')))                          AS DestinoCodigo,
    LTRIM(RTRIM(ISNULL(d.DESCRIPCION, N'''')))                      AS DestinoNombre,
    ISNULL(e.ComprobanteSalida, N'''')                              AS ComprobanteSalida
FROM dbo.MV_ASIENTOS r
INNER JOIN dbo.MA_CUENTAS cc ON cc.CODIGO = r.CUENTA AND cc.MedioDePago = N''CH'' AND ISNULL(cc.TipoVista, N'''') <> N''BC''
LEFT JOIN dbo.V_TA_Bancos b ON b.IdBanco = r.IdBanco
LEFT JOIN dbo.MA_CUENTAS cl ON cl.CODIGO = r.CUENTAORIGEN
-- HASH: sin la sugerencia el motor recalcula las salidas por cada cheque (11 s en FERNANDEZF2; con HASH 2 s).
LEFT HASH JOIN (SELECT h.CUENTA, h.NroComprobanteBancario, h.IdBanco, h.IMPORTE,
                  MIN(h.FECHA) AS FechaSalida, MAX(h.CUENTADESTINO) AS Destino,
                  MAX(LTRIM(RTRIM(ISNULL(h.TC, N''''))) + N'' '' + ISNULL(h.SUCURSAL, N'''') + N''-'' + ISNULL(h.NUMERO, N'''') + N'' '' + ISNULL(h.LETRA, N'''')) AS ComprobanteSalida
           FROM dbo.MV_ASIENTOS h
           INNER JOIN dbo.MA_CUENTAS hc ON hc.CODIGO = h.CUENTA AND hc.MedioDePago = N''CH'' AND ISNULL(hc.TipoVista, N'''') <> N''BC''
           WHERE h.[DEBE-HABER] = N''H'' AND ISNULL(h.IdBanco, N'''') <> N''''
           GROUP BY h.CUENTA, h.NroComprobanteBancario, h.IdBanco, h.IMPORTE) e
       ON e.CUENTA = r.CUENTA AND e.NroComprobanteBancario = r.NroComprobanteBancario AND e.IdBanco = r.IdBanco AND e.IMPORTE = r.IMPORTE
LEFT JOIN dbo.MA_CUENTAS d ON d.CODIGO = e.Destino
WHERE r.[DEBE-HABER] = N''D'' AND ISNULL(r.IdBanco, N'''') <> N'''' AND r.IMPORTE <> 0');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_ChequesTerceros (2026-12-10-002): ' + ERROR_MESSAGE();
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

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_ChequesPropios', N'V') IS NOT NULL DROP VIEW dir.vw_ChequesPropios;
    EXEC(N'CREATE VIEW dir.vw_ChequesPropios
AS
SELECT
    LTRIM(RTRIM(a.CUENTA))                                        AS CuentaCodigo,
    LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                      AS CuentaNombre,
    LTRIM(RTRIM(ISNULL(a.NroComprobanteBancario, N'''')))           AS Numero,
    LTRIM(RTRIM(ISNULL(a.IdBanco, N'''')))                          AS BancoCodigo,
    LTRIM(RTRIM(ISNULL(b.Descripcion, N'''')))                      AS BancoNombre,
    CAST(a.IMPORTE AS decimal(18,2))                              AS Importe,
    a.FECHA                                                       AS FechaEmision,
    a.VENCIMIENTO                                                 AS Vencimiento,
    LTRIM(RTRIM(ISNULL(a.CUENTADESTINO, N'''')))                    AS BeneficiarioCodigo,
    LTRIM(RTRIM(ISNULL(bf.DESCRIPCION, N'''')))                     AS BeneficiarioNombre,
    LTRIM(RTRIM(ISNULL(a.DETALLE, N'''')))                          AS Detalle,
    LTRIM(RTRIM(ISNULL(a.TC, N''''))) + N'' '' + ISNULL(a.SUCURSAL, N'''') + N''-'' + ISNULL(a.NUMERO, N'''') + N'' '' + ISNULL(a.LETRA, N'''') AS Comprobante,
    LTRIM(RTRIM(ISNULL(a.UNEGOCIO, N'''')))                         AS UnidadNegocio,
    a.FechaPresentacion                                           AS FechaPresentacion,
    k.FechaDebito                                                 AS FechaDebito,
    CAST(CASE WHEN ISNULL(a.TJ_Autorizo, N'''') = N''1'' THEN 1 ELSE 0 END AS bit) AS Rechazado,
    CASE WHEN k.FechaDebito IS NOT NULL THEN N''Debitado''
         WHEN a.FechaPresentacion IS NOT NULL THEN N''Presentado''
         ELSE N''Pendiente'' END                                  AS Estado
FROM dbo.MV_ASIENTOS a
INNER JOIN dbo.MA_CUENTAS c ON c.CODIGO = a.CUENTA AND c.TipoVista = N''BC'' AND c.MedioDePago = N''CH''
LEFT JOIN dbo.V_TA_Bancos b ON b.IdBanco = a.IdBanco
LEFT JOIN dbo.MA_CUENTAS bf ON bf.CODIGO = a.CUENTADESTINO
LEFT JOIN (SELECT m.CUENTA, m.NroComprobanteBancario, MIN(m.FECHA) AS FechaDebito
           FROM dbo.MV_ASIENTOS m
           INNER JOIN dbo.MA_CUENTAS mc ON mc.CODIGO = m.CUENTA AND mc.TipoVista = N''BC'' AND mc.MedioDePago = N''CH''
           WHERE m.[DEBE-HABER] = N''D'' AND ISNULL(m.NroComprobanteBancario, N'''') <> N''''
           GROUP BY m.CUENTA, m.NroComprobanteBancario) k
       ON k.CUENTA = a.CUENTA AND k.NroComprobanteBancario = a.NroComprobanteBancario
WHERE a.[DEBE-HABER] = N''H'' AND ISNULL(a.NroComprobanteBancario, N'''') <> N''''
  AND (a.NroLiqUNeg IS NULL OR a.NroLiqUNeg <> 9999)');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_ChequesPropios (2026-12-10-002): ' + ERROR_MESSAGE();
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
