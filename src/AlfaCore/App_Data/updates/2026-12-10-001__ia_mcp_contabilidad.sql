-- Consultas con IA (MCP): contabilidad de solo lectura para conciliar extractos contra el mayor.
--
-- Problema (FERNANDEZF2, 10/12/2026): la IA no podia conciliar el extracto de Banco Nacion porque el conector no tenia
-- acceso al mayor contable: el esquema dir no tenia asientos, plan de cuentas ni extractos importados.
--
-- Vistas nuevas (las usan las herramientas buscar_cuentas, mayor_cuenta y extracto_bancario de AlfaCore.Dir):
--   dir.vw_PlanCuentas       una fila por cuenta de MA_CUENTAS (imputable, bancaria, baja, bloqueo).
--   dir.vw_MayorContable     una fila por renglon de asiento de MV_ASIENTOS (sin renglones resumen), con Debe / Haber e
--                            Importe con signo (Debe +, Haber -). CuentaCodigo es la columna CUENTA sin recortar para que
--                            el filtro por cuenta y fecha use el indice. Marca de conciliado de Alfa Gestion y de AlfaCore.
--   dir.vw_ExtractoBancario  movimientos de los extractos importados en Conciliacion bancaria (tablas BK_*), con su
--                            clasificacion y si ya estan conciliados. Si la base no tiene esas tablas no se crea (no es error).
--
-- Seguro: cada vista DROP + CREATE en su propia transaccion; si no compila en esta base, queda la anterior (o ninguna) y el
-- error se agrega a IA_MCP_ESQUEMA_ERRORES. Idempotente. Sin funciones de ventana, APPLY ni STRING_AGG (compatibilidad 80).
-- El login del MCP tiene SELECT sobre el esquema dir completo: no hace falta ningun GRANT.

-- ---------------------------------------------------------------------------------------------------------------------
-- dir.vw_PlanCuentas
DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_PlanCuentas', N'V') IS NOT NULL DROP VIEW dir.vw_PlanCuentas;
    EXEC(N'CREATE VIEW dir.vw_PlanCuentas
AS
SELECT
    LTRIM(RTRIM(c.CODIGO))                                         AS CuentaCodigo,
    LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                       AS CuentaNombre,
    CAST(CASE WHEN ISNULL(c.TITULO, 0) = 1 THEN 0 ELSE 1 END AS bit) AS Imputable,
    CAST(CASE WHEN LTRIM(RTRIM(ISNULL(c.MedioDePago, N''''))) = N''DB'' THEN 1 ELSE 0 END AS bit) AS EsCuentaBancaria,
    CAST(ISNULL(c.CajaYBanco, 0) AS bit)                           AS CajaYBanco,
    LTRIM(RTRIM(ISNULL(c.MedioDePago, N'''')))                       AS MedioDePago,
    LTRIM(RTRIM(ISNULL(c.Moneda, N'''')))                            AS Moneda,
    LTRIM(RTRIM(ISNULL(c.CuentaPrincipal, N'''')))                   AS CuentaPrincipal,
    CAST(ISNULL(c.Dada_De_Baja, 0) AS bit)                         AS DadaDeBaja,
    CAST(ISNULL(c.BLOQUEO, 0) AS bit)                              AS Bloqueada
FROM dbo.MA_CUENTAS c');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_PlanCuentas (2026-12-10-001): ' + ERROR_MESSAGE();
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

-- ---------------------------------------------------------------------------------------------------------------------
-- dir.vw_MayorContable
DECLARE @error nvarchar(max), @alfaCore nvarchar(max), @legacy nvarchar(max), @sql nvarchar(max);
-- Conciliado en AlfaCore (Conciliacion bancaria): solo si la base ya tiene la tabla de vinculos.
SET @alfaCore = CASE WHEN OBJECT_ID(N'dbo.BK_ConciliacionAlfa', N'U') IS NOT NULL THEN
    N'CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.BK_ConciliacionAlfa r
                         WHERE r.Cuenta = a.CUENTA AND r.Periodo = a.PERIODO AND r.Mes = a.MES_OPERATIVO
                           AND r.Asiento = a.[NUMERO ASIENTO] AND r.TipoRegistro = a.TIPO_REG
                           AND r.Secuencia = a.SECUENCIA AND r.Activa = 1) THEN 1 ELSE 0 END AS bit)'
    ELSE N'CAST(0 AS bit)' END;
-- Conciliado en Alfa Gestion: la marca del renglon o la conciliacion bancaria del VB6 (MV_CONCILIACION).
SET @legacy = CASE WHEN OBJECT_ID(N'dbo.MV_CONCILIACION', N'U') IS NOT NULL THEN
    N'CAST(CASE WHEN ISNULL(a.Conciliado, 0) = 1 OR EXISTS (SELECT 1 FROM dbo.MV_CONCILIACION l
                         WHERE l.Cuenta = a.CUENTA AND l.Periodo = a.PERIODO AND l.Mes_Operativo = a.MES_OPERATIVO
                           AND l.[Numero Asiento] = a.[NUMERO ASIENTO] AND l.Tipo_Reg = a.TIPO_REG
                           AND l.Secuencia = a.SECUENCIA AND l.Conciliado = 1) THEN 1 ELSE 0 END AS bit)'
    ELSE N'CAST(ISNULL(a.Conciliado, 0) AS bit)' END;
SET @sql = N'CREATE VIEW dir.vw_MayorContable
AS
SELECT
    a.CUENTA                                                      AS CuentaCodigo,
    LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                      AS CuentaNombre,
    a.FECHA                                                       AS Fecha,
    YEAR(a.FECHA)                                                 AS Anio,
    MONTH(a.FECHA)                                                AS Mes,
    CONVERT(char(7), a.FECHA, 120)                                AS AnioMes,
    a.PERIODO                                                     AS Ejercicio,
    a.MES_OPERATIVO                                               AS MesOperativo,
    a.[NUMERO ASIENTO]                                            AS Asiento,
    LTRIM(RTRIM(ISNULL(a.TIPO_REG, N'''')))                         AS TipoRegistro,
    a.SECUENCIA                                                   AS Secuencia,
    LTRIM(RTRIM(ISNULL(a.TC, N'''')))                               AS Tc,
    LTRIM(RTRIM(ISNULL(a.TC, N''''))) + N'' '' + ISNULL(a.SUCURSAL, N'''') + N''-'' + ISNULL(a.NUMERO, N'''') + N'' '' + ISNULL(a.LETRA, N'''') AS Comprobante,
    LTRIM(RTRIM(ISNULL(a.DETALLE, N'''')))                          AS Detalle,
    LTRIM(RTRIM(ISNULL(a.NroComprobanteBancario, N'''')))           AS ReferenciaBancaria,
    LTRIM(RTRIM(ISNULL(a.CABCUENTA, N'''')))                        AS ContraparteCodigo,
    LTRIM(RTRIM(ISNULL(a.CABNOMBRE, N'''')))                        AS ContraparteNombre,
    a.[DEBE-HABER]                                                AS DebeHaber,
    CAST(CASE WHEN a.[DEBE-HABER] = N''D'' THEN a.IMPORTE ELSE 0 END AS decimal(18,2)) AS Debe,
    CAST(CASE WHEN a.[DEBE-HABER] = N''H'' THEN a.IMPORTE ELSE 0 END AS decimal(18,2)) AS Haber,
    CAST(CASE WHEN a.[DEBE-HABER] = N''D'' THEN a.IMPORTE ELSE -a.IMPORTE END AS decimal(18,2)) AS Importe,
    LTRIM(RTRIM(ISNULL(a.MONEDA, N'''')))                           AS Moneda,
    LTRIM(RTRIM(ISNULL(a.UNEGOCIO, N'''')))                         AS UnidadNegocio,
    CAST(ISNULL(a.ES_SALDO_APERTURA, 0) AS bit)                   AS EsApertura,
    CAST(ISNULL(a.EsCierre, 0) AS bit)                            AS EsCierre,
    ' + @legacy + N'                                              AS ConciliadoAlfaGestion,
    ' + @alfaCore + N'                                            AS ConciliadoAlfaCore
FROM dbo.MV_ASIENTOS a
LEFT JOIN dbo.MA_CUENTAS c ON c.CODIGO = a.CUENTA
WHERE ISNULL(a.EsResumen, 0) = 0 AND a.[DEBE-HABER] IN (N''D'', N''H'')';

IF SCHEMA_ID(N'dir') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_MayorContable', N'V') IS NOT NULL DROP VIEW dir.vw_MayorContable;
    EXEC(@sql);
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_MayorContable (2026-12-10-001): ' + ERROR_MESSAGE();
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

-- ---------------------------------------------------------------------------------------------------------------------
-- dir.vw_ExtractoBancario (solo bases con Conciliacion bancaria de AlfaCore)
DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL
   AND OBJECT_ID(N'dbo.BK_ExtractoMovimiento', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.BK_ImportacionExtracto', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.BK_MovimientoClasificado', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.BK_ConciliacionBanco', N'U') IS NOT NULL
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_ExtractoBancario', N'V') IS NOT NULL DROP VIEW dir.vw_ExtractoBancario;
    EXEC(N'CREATE VIEW dir.vw_ExtractoBancario
AS
SELECT
    m.MovimientoId,
    m.ImportacionId,
    LTRIM(RTRIM(ISNULL(i.OrigenCodigo, N'''')))                     AS Banco,
    LTRIM(RTRIM(ISNULL(i.ArchivoNombre, N'''')))                    AS Archivo,
    LTRIM(RTRIM(ISNULL(i.CuentaBanco, N'''')))                      AS CuentaCodigo,
    LTRIM(RTRIM(ISNULL(c.DESCRIPCION, N'''')))                      AS CuentaNombre,
    m.FechaMovimiento                                             AS Fecha,
    YEAR(m.FechaMovimiento)                                       AS Anio,
    MONTH(m.FechaMovimiento)                                      AS Mes,
    CONVERT(char(7), m.FechaMovimiento, 120)                      AS AnioMes,
    LTRIM(RTRIM(ISNULL(m.DescripcionOriginal, N'''')))              AS Descripcion,
    LTRIM(RTRIM(ISNULL(m.ReferenciaExterna, N'''')))                AS Referencia,
    CAST(m.Importe AS decimal(18,2))                              AS Importe,
    CAST(m.Saldo AS decimal(18,2))                                AS Saldo,
    LTRIM(RTRIM(ISNULL(m.MonedaCodigo, N'''')))                     AS Moneda,
    LTRIM(RTRIM(ISNULL(m.ContraparteNombre, N'''')))                AS ContraparteNombre,
    LTRIM(RTRIM(ISNULL(m.ContraparteCuit, N'''')))                  AS ContraparteCuit,
    LTRIM(RTRIM(ISNULL(m.EstadoRevision, N'''')))                   AS EstadoRevision,
    ISNULL((SELECT TOP 1 k.TipoMovimiento FROM dbo.BK_MovimientoClasificado k
            WHERE k.MovimientoId = m.MovimientoId ORDER BY k.ClasificacionId DESC), N'''') AS Clasificacion,
    (SELECT TOP 1 r.ConciliacionId FROM dbo.BK_ConciliacionBanco r
      WHERE r.MovimientoId = m.MovimientoId AND r.Activa = 1)     AS ConciliacionId,
    CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.BK_ConciliacionBanco r
                           WHERE r.MovimientoId = m.MovimientoId AND r.Activa = 1) THEN 1 ELSE 0 END AS bit) AS Conciliado
FROM dbo.BK_ExtractoMovimiento m
INNER JOIN dbo.BK_ImportacionExtracto i ON i.ImportacionId = m.ImportacionId
LEFT JOIN dbo.MA_CUENTAS c ON c.CODIGO = i.CuentaBanco');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_ExtractoBancario (2026-12-10-001): ' + ERROR_MESSAGE();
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
