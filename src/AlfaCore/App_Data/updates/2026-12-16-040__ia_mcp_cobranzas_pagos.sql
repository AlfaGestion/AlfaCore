-- Consultas con IA (MCP): cobranzas y pagos.
--
-- Pedido (16/12/2026): "que cobre hoy?" / "que pague?". No depende de tipos de comprobante: es Cobranza el dinero o valor que entra
-- (Debe de una cuenta con medio de pago) en un asiento que acredita a un cliente, y Pago el que sale (Haber) en un asiento que
-- debita a un proveedor. Asi no cuentan las transferencias entre cuentas propias ni los gastos sin proveedor.
--   dir.vw_CobranzasPagos  un renglon por medio de cada cobro o pago: Tipo, Fecha, Comprobante, Contraparte, Medio, Cuenta, Importe.
--
-- Seguro: DROP + CREATE en transaccion; si no compila, queda la anterior y el error va a IA_MCP_ESQUEMA_ERRORES.
-- Idempotente. Sin APPLY, CTE ni funciones de ventana (compatibilidad 80). Filtrar siempre por Fecha.

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_CobranzasPagos', N'V') IS NOT NULL DROP VIEW dir.vw_CobranzasPagos;
    EXEC(N'CREATE VIEW dir.vw_CobranzasPagos
AS
SELECT N''Cobranza'' AS Tipo, x.Fecha, x.Tc, x.Comprobante, x.UnidadNegocio,
    LTRIM(RTRIM(x.ContraparteRaw))                                  AS ContraparteCodigo,
    LTRIM(RTRIM(ISNULL(t.DESCRIPCION, N'''')))                       AS ContraparteNombre,
    x.Medio, x.CuentaCodigo, x.CuentaNombre, x.Importe, x.Moneda, x.Detalle
FROM (
    SELECT m.FECHA AS Fecha, LTRIM(RTRIM(m.TC)) AS Tc,
        LTRIM(RTRIM(ISNULL(m.SUCURSAL, N''''))) + N''-'' + LTRIM(RTRIM(ISNULL(m.NUMERO, N''''))) + LTRIM(RTRIM(ISNULL(m.LETRA, N''''))) AS Comprobante,
        LTRIM(RTRIM(ISNULL(m.UNEGOCIO, N'''')))                      AS UnidadNegocio,
        LTRIM(RTRIM(c.MEDIODEPAGO))                                AS Medio,
        LTRIM(RTRIM(m.CUENTA))                                     AS CuentaCodigo,
        LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                   AS CuentaNombre,
        CAST(m.IMPORTE AS decimal(18,2))                           AS Importe,
        LTRIM(RTRIM(ISNULL(m.MONEDA, N'''')))                        AS Moneda,
        LTRIM(RTRIM(ISNULL(m.DETALLE, N'''')))                       AS Detalle,
        m.TC AS TcRaw, m.SUCURSAL AS SucursalRaw, m.NUMERO AS NumeroRaw, m.LETRA AS LetraRaw,
        (SELECT MIN(k.CUENTA) FROM dbo.MV_ASIENTOS k
            INNER JOIN dbo.MA_CUENTAS kc ON kc.CODIGO = k.CUENTA
          WHERE k.TC = m.TC AND k.SUCURSAL = m.SUCURSAL AND k.NUMERO = m.NUMERO AND k.LETRA = m.LETRA
            AND k.PERIODO = m.PERIODO AND k.MES_OPERATIVO = m.MES_OPERATIVO AND k.TIPO_REG = m.TIPO_REG
            AND k.[NUMERO ASIENTO] = m.[NUMERO ASIENTO]
            AND k.[DEBE-HABER] = N''H'' AND kc.TipoVista = N''CL'')  AS ContraparteRaw
    FROM dbo.MV_ASIENTOS m
    INNER JOIN dbo.MA_CUENTAS c ON c.CODIGO = m.CUENTA
    WHERE m.[DEBE-HABER] = N''D'' AND ISNULL(m.EsResumen, 0) = 0 AND ISNULL(m.ES_SALDO_APERTURA, 0) = 0
      AND ISNULL(m.EsCierre, 0) = 0 AND LTRIM(RTRIM(ISNULL(c.MEDIODEPAGO, N''''))) NOT IN (N'''', N''CC'')
) x
LEFT JOIN dbo.MA_CUENTAS t ON t.CODIGO = x.ContraparteRaw
WHERE x.ContraparteRaw IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_CPTE a
                   WHERE a.TC = x.TcRaw AND a.SUCURSAL = x.SucursalRaw AND a.NUMERO = x.NumeroRaw AND a.LETRA = x.LetraRaw
                     AND a.CUENTA = x.ContraparteRaw AND ISNULL(a.ANULADA, 0) = 1)
UNION ALL
SELECT N''Pago'' AS Tipo, x.Fecha, x.Tc, x.Comprobante, x.UnidadNegocio,
    LTRIM(RTRIM(x.ContraparteRaw))                                  AS ContraparteCodigo,
    LTRIM(RTRIM(ISNULL(t.DESCRIPCION, N'''')))                       AS ContraparteNombre,
    x.Medio, x.CuentaCodigo, x.CuentaNombre, x.Importe, x.Moneda, x.Detalle
FROM (
    SELECT m.FECHA AS Fecha, LTRIM(RTRIM(m.TC)) AS Tc,
        LTRIM(RTRIM(ISNULL(m.SUCURSAL, N''''))) + N''-'' + LTRIM(RTRIM(ISNULL(m.NUMERO, N''''))) + LTRIM(RTRIM(ISNULL(m.LETRA, N''''))) AS Comprobante,
        LTRIM(RTRIM(ISNULL(m.UNEGOCIO, N'''')))                      AS UnidadNegocio,
        LTRIM(RTRIM(c.MEDIODEPAGO))                                AS Medio,
        LTRIM(RTRIM(m.CUENTA))                                     AS CuentaCodigo,
        LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                   AS CuentaNombre,
        CAST(m.IMPORTE AS decimal(18,2))                           AS Importe,
        LTRIM(RTRIM(ISNULL(m.MONEDA, N'''')))                        AS Moneda,
        LTRIM(RTRIM(ISNULL(m.DETALLE, N'''')))                       AS Detalle,
        m.TC AS TcRaw, m.SUCURSAL AS SucursalRaw, m.NUMERO AS NumeroRaw, m.LETRA AS LetraRaw,
        (SELECT MIN(k.CUENTA) FROM dbo.MV_ASIENTOS k
            INNER JOIN dbo.MA_CUENTAS kc ON kc.CODIGO = k.CUENTA
          WHERE k.TC = m.TC AND k.SUCURSAL = m.SUCURSAL AND k.NUMERO = m.NUMERO AND k.LETRA = m.LETRA
            AND k.PERIODO = m.PERIODO AND k.MES_OPERATIVO = m.MES_OPERATIVO AND k.TIPO_REG = m.TIPO_REG
            AND k.[NUMERO ASIENTO] = m.[NUMERO ASIENTO]
            AND k.[DEBE-HABER] = N''D'' AND kc.TipoVista = N''PR'')  AS ContraparteRaw
    FROM dbo.MV_ASIENTOS m
    INNER JOIN dbo.MA_CUENTAS c ON c.CODIGO = m.CUENTA
    WHERE m.[DEBE-HABER] = N''H'' AND ISNULL(m.EsResumen, 0) = 0 AND ISNULL(m.ES_SALDO_APERTURA, 0) = 0
      AND ISNULL(m.EsCierre, 0) = 0 AND LTRIM(RTRIM(ISNULL(c.MEDIODEPAGO, N''''))) NOT IN (N'''', N''CC'')
) x
LEFT JOIN dbo.MA_CUENTAS t ON t.CODIGO = x.ContraparteRaw
WHERE x.ContraparteRaw IS NOT NULL');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_CobranzasPagos (2026-12-16-040): ' + ERROR_MESSAGE();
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
