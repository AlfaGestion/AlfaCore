-- Consultas con IA (MCP): dir.vw_Ventas con el neto de cada linea ajustado al neto del comprobante.
--
-- Problema (LAVERTIENTE, 04/12/2026): la IA dio $ 17.450.098,79 netos para noviembre y el Reporte de Ventas
-- (y el listado del VB6) $ 21.011.500. En facturas C y proformas el VB6 graba en la linea IMPORTE_S_IVA = precio
-- sin la alicuota del articulo (4.500 -> 3.719,01) aunque el comprobante no discrimina IVA; la cabecera y el libro
-- de IVA toman neto = 4.500. Tambien las proformas sin nombre grabado salian con el codigo de cuenta.
--
-- Ahora, en las filas con lineas de articulos:
--   NetoSinIva = neto de la linea * FactorNeto, con FactorNeto = |V_MV_Cpte.IMPORTE_S_IVA| / |suma de netos de las lineas|
--   (1 si la cabecera no tiene IMPORTE_S_IVA o las lineas suman 0). Es el mismo IMPORTE_S_IVA que Libro_VentasConFP usa
--   como neto de las proformas. En facturas A/B el factor da ~1 (FERNANDEZF2 oct-nov: cabecera = lineas salvo centavos),
--   asi que no cambia nada; en C y proformas lleva el total al del Reporte de Ventas. Margen usa el mismo neto.
--   ClienteNombre: si el comprobante no tiene nombre grabado, la razon social de VT_CLIENTES (antes: el codigo).
-- Las filas sin lineas (parte B, del 2026-11-28-001) quedan igual salvo el nombre del cliente.
--
-- Seguro: DROP + CREATE dentro de una transaccion; si la vista nueva no compila en esta base, queda la anterior
-- y el error se agrega a IA_MCP_ESQUEMA_ERRORES. Idempotente. Sin funciones de ventana ni APPLY (compatibilidad 80).

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL   -- sin esquema dir no hay nada que corregir (lo crea 2026-11-27-040)
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_Ventas', N'V') IS NOT NULL DROP VIEW dir.vw_Ventas;
    EXEC(N'CREATE VIEW dir.vw_Ventas
AS
SELECT
    x.Tc, x.TipoComprobante, x.Comprobante, x.Fecha, x.Anio, x.Mes, x.AnioMes,
    x.UnidadNegocio, x.ClienteCodigo, x.ClienteNombre, x.VendedorCodigo, x.VendedorNombre,
    x.ArticuloCodigo, x.ArticuloDescripcion, x.RubroCodigo, x.RubroNombre,
    x.EsNotaCredito, x.EsProforma, x.Signo, x.Moneda, x.Unidad,
    CAST(x.Signo * x.CantidadRaw AS decimal(18,4)) AS Cantidad,
    CAST(x.Signo * x.CantidadRaw * x.PrecioNetoUnit * (1 - x.PorcDto / 100.0) * x.FactorNeto AS decimal(18,2)) AS NetoSinIva,
    CAST(x.Signo * x.CantidadRaw * x.CostoUnit AS decimal(18,2)) AS CostoTotal,
    CAST(x.Signo * x.CantidadRaw * (x.PrecioNetoUnit * (1 - x.PorcDto / 100.0) * x.FactorNeto - x.CostoUnit) AS decimal(18,2)) AS Margen,
    x.SinCosto,
    0 AS SinDetalle,
    CAST(NULL AS nvarchar(100)) AS Motivo
FROM (
    SELECT
        LTRIM(RTRIM(c.TC))                              AS Tc,
        LTRIM(RTRIM(t.Descripcion))                     AS TipoComprobante,
        LTRIM(RTRIM(c.IDCOMPROBANTE))                   AS Comprobante,
        c.FECHA                                         AS Fecha,
        YEAR(c.FECHA)                                   AS Anio,
        MONTH(c.FECHA)                                  AS Mes,
        CONVERT(char(7), c.FECHA, 120)                  AS AnioMes,
        LTRIM(RTRIM(ISNULL(c.UNEGOCIO, N'''')))           AS UnidadNegocio,
        LTRIM(RTRIM(c.CUENTA))                          AS ClienteCodigo,
        COALESCE(NULLIF(LTRIM(RTRIM(c.NOMBRE)), N''''),
                 (SELECT TOP 1 NULLIF(LTRIM(RTRIM(cl.RAZON_SOCIAL)), N'''') FROM dbo.VT_CLIENTES cl WHERE cl.CTACODIGO = c.CUENTA),
                 LTRIM(RTRIM(c.CUENTA)))                AS ClienteNombre,
        LTRIM(RTRIM(ISNULL(c.IdVendedor, N'''')))         AS VendedorCodigo,
        ISNULL(LTRIM(RTRIM(v.Nombre)), N''Sin vendedor'') AS VendedorNombre,
        LTRIM(RTRIM(i.IDARTICULO))                      AS ArticuloCodigo,
        LTRIM(RTRIM(i.DESCRIPCION))                     AS ArticuloDescripcion,
        LTRIM(RTRIM(ISNULL(a.IDRUBRO, N'''')))            AS RubroCodigo,
        ISNULL(LTRIM(RTRIM(r.Descripcion)), N''Sin rubro'') AS RubroNombre,
        CASE WHEN t.DebeHaber = N''H'' THEN 1 ELSE 0 END  AS EsNotaCredito,
        CASE WHEN CHARINDEX(N'','' + LTRIM(RTRIM(c.TC)) + N'','', cfg.Lista) > 0 THEN 1 ELSE 0 END AS EsProforma,
        CASE WHEN t.DebeHaber = N''H'' THEN -1 ELSE 1 END AS Signo,
        LTRIM(RTRIM(ISNULL(c.Moneda, N'''')))             AS Moneda,
        LTRIM(RTRIM(ISNULL(i.IDUNIDAD, N'''')))           AS Unidad,
        ISNULL(i.CANTIDAD, 0)                           AS CantidadRaw,
        ISNULL(i.IMPORTE_S_IVA, 0)                      AS PrecioNetoUnit,
        ISNULL(i.PorcDto, 0)                            AS PorcDto,
        ISNULL(i.COSTO, 0)                              AS CostoUnit,
        CASE WHEN ISNULL(i.COSTO, 0) > 0 THEN 0 ELSE 1 END AS SinCosto,
        CASE WHEN c.IMPORTE_S_IVA IS NULL OR ABS(ISNULL(s.SumaLineas, 0)) < 0.01 THEN 1.0
             ELSE ABS(c.IMPORTE_S_IVA) / ABS(s.SumaLineas) END AS FactorNeto
    FROM dbo.V_MV_Cpte c
    INNER JOIN dbo.V_MV_CpteInsumos i
            ON i.TC = c.TC AND i.IDCOMPROBANTE = c.IDCOMPROBANTE AND i.IDCOMPLEMENTO = c.IDCOMPLEMENTO
    INNER JOIN (SELECT CODIGO, MAX(DEBEHABER) AS DebeHaber, MAX(DESCRIPCION) AS Descripcion
                FROM dbo.V_TA_Cpte
                WHERE UPPER(SISTEMA) = N''VENTAS'' AND DEBEHABER IN (N''D'', N''H'')
                GROUP BY CODIGO) t
            ON t.CODIGO = c.TC
    LEFT JOIN (SELECT TOP 1 N'','' + REPLACE(ISNULL(VALOR, N''''), N'' '', N'''') + N'','' AS Lista
               FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_TC_PROFORMA'') cfg
            ON 1 = 1
    LEFT JOIN (SELECT TC, IDCOMPROBANTE, IDCOMPLEMENTO,
                      SUM(ISNULL(CANTIDAD, 0) * ISNULL(IMPORTE_S_IVA, 0) * (1 - ISNULL(PorcDto, 0) / 100.0)) AS SumaLineas
               FROM dbo.V_MV_CpteInsumos
               GROUP BY TC, IDCOMPROBANTE, IDCOMPLEMENTO) s
            ON s.TC = c.TC AND s.IDCOMPROBANTE = c.IDCOMPROBANTE AND s.IDCOMPLEMENTO = c.IDCOMPLEMENTO
    LEFT JOIN dbo.V_MA_ARTICULOS a ON a.IDARTICULO = i.IDARTICULO
    LEFT JOIN dbo.V_TA_Rubros r    ON r.IdRubro = a.IDRUBRO
    LEFT JOIN dbo.V_TA_VENDEDORES v ON v.IdVendedor = c.IdVendedor
    WHERE c.ANULADA = 0
      AND ( CHARINDEX(N'','' + LTRIM(RTRIM(c.TC)) + N'','', cfg.Lista) > 0
            OR EXISTS (SELECT 1 FROM dbo.MV_ASIENTOS m
                       WHERE m.TC = c.TC AND m.CUENTA = c.CUENTA
                         AND m.SUCURSAL = c.SUCURSAL AND m.NUMERO = c.NUMERO AND m.LETRA = c.LETRA
                         AND m.LIVA_TIPO = N''VENTAS'') )
) x
UNION ALL
SELECT
    y.Tc, y.TipoComprobante, y.Comprobante, y.Fecha, YEAR(y.Fecha), MONTH(y.Fecha), CONVERT(char(7), y.Fecha, 120),
    y.UnidadNegocio, y.ClienteCodigo, y.ClienteNombre, y.VendedorCodigo, y.VendedorNombre,
    N'''', N''Sin detalle de artículos'', N'''', N''Sin detalle de artículos'',
    y.EsNotaCredito, y.EsProforma, y.Signo, y.Moneda, N'''',
    CAST(0 AS decimal(18,4)),
    CAST(y.Signo * ABS(y.Neto) AS decimal(18,2)),
    CAST(0 AS decimal(18,2)),
    CAST(y.Signo * ABS(y.Neto) AS decimal(18,2)),
    1, 1, y.Motivo
FROM (
    SELECT
        LTRIM(RTRIM(l.TC))                              AS Tc,
        LTRIM(RTRIM(t.Descripcion))                     AS TipoComprobante,
        LTRIM(RTRIM(l.IdComprobante))                   AS Comprobante,
        l.FECHA                                         AS Fecha,
        LTRIM(RTRIM(ISNULL(l.UNEGOCIO, N'''')))           AS UnidadNegocio,
        LTRIM(RTRIM(l.CUENTA))                          AS ClienteCodigo,
        COALESCE(NULLIF(LTRIM(RTRIM(l.CABNOMBRE)), N''''),
                 (SELECT TOP 1 NULLIF(LTRIM(RTRIM(cl.RAZON_SOCIAL)), N'''') FROM dbo.VT_CLIENTES cl WHERE cl.CTACODIGO = l.CUENTA),
                 LTRIM(RTRIM(l.CUENTA))) AS ClienteNombre,
        LTRIM(RTRIM(ISNULL(l.IdVendedor, N'''')))         AS VendedorCodigo,
        ISNULL(LTRIM(RTRIM(v.Nombre)), N''Sin vendedor'') AS VendedorNombre,
        CASE WHEN t.DebeHaber = N''H'' THEN 1 ELSE 0 END  AS EsNotaCredito,
        CASE WHEN CHARINDEX(N'','' + LTRIM(RTRIM(l.TC)) + N'','', cfg.Lista) > 0 THEN 1 ELSE 0 END AS EsProforma,
        CASE WHEN t.DebeHaber = N''H'' THEN -1 ELSE 1 END AS Signo,
        LTRIM(RTRIM(ISNULL(l.MONEDA, N'''')))             AS Moneda,
        CASE WHEN CHARINDEX(N'','' + LTRIM(RTRIM(l.TC)) + N'','', cfg.Lista) > 0
             THEN COALESCE(l.IMPORTE_SINIVA, ISNULL(l.LIVA_ImpNetoGrav, 0) + ISNULL(l.LIVA_ImpNetoNGrav, 0) + ISNULL(l.LIVA_EXENTO, 0))
             ELSE ISNULL(l.LIVA_ImpNetoGrav, 0) + ISNULL(l.LIVA_ImpNetoNGrav, 0) + ISNULL(l.LIVA_EXENTO, 0) END AS Neto,
        (SELECT TOP 1 LTRIM(RTRIM(mv.Descripcion)) FROM dbo.V_TA_MotivoVta mv
          WHERE LTRIM(RTRIM(mv.IdMotivoVta)) = LTRIM(RTRIM(l.IDMOTIVO))) AS Motivo
    FROM dbo.Libro_VentasConFP l
    INNER JOIN (SELECT CODIGO, MAX(DEBEHABER) AS DebeHaber, MAX(DESCRIPCION) AS Descripcion
                FROM dbo.V_TA_Cpte
                WHERE UPPER(SISTEMA) = N''VENTAS'' AND DEBEHABER IN (N''D'', N''H'')
                GROUP BY CODIGO) t
            ON t.CODIGO = l.TC
    LEFT JOIN (SELECT TOP 1 N'','' + REPLACE(ISNULL(VALOR, N''''), N'' '', N'''') + N'','' AS Lista
               FROM dbo.TA_CONFIGURACION WHERE CLAVE = N''IA_MCP_TC_PROFORMA'') cfg
            ON 1 = 1
    LEFT JOIN dbo.V_TA_VENDEDORES v ON v.IdVendedor = l.IdVendedor
    WHERE ( CHARINDEX(N'','' + LTRIM(RTRIM(l.TC)) + N'','', cfg.Lista) > 0
            OR UPPER(ISNULL(l.LIVA_TIPO, N'''')) = N''VENTAS'' )
      AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_CpteInsumos i
                      WHERE i.TC = l.TC AND i.IDCOMPROBANTE = l.IdComprobante)
      AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_Cpte c
                      WHERE c.TC = l.TC AND c.IDCOMPROBANTE = l.IdComprobante AND c.ANULADA <> 0)
) y');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_Ventas (2026-12-04-099, quedo la version anterior): ' + ERROR_MESSAGE();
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
