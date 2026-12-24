/*
    2026-12-24 · Autorización por usuario de ND (nota de débito) y PR (presupuesto) para la Carga de comprobantes.
    Se suman a los comprobantes habilitados del Punto de Venta (FC, FP, NP, RM, NC, NCFP) en Autorización de tareas.
    ND y PR se otorgan a quienes ya tenían habilitada la factura (FC), para no cortarles lo que hoy usan.
    NC y NCFP NO se otorgan solas (son excepción, ver 2026-12-02-092): se tildan por usuario.
    No escribe TA_MENU ni TA_TAREAS. Idempotente.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

IF EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D6054-COMPROBANTES')
BEGIN
    INSERT INTO dbo.ALFACORE_MENU_WEB
        (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    SELECT v.Menu, v.Clave, N'D6054-COMPROBANTES', v.NombreWeb, NULL, NULL, N'bi-receipt-cutoff', 1, v.OrdenWeb, 0
    FROM (VALUES
        (N'ALFA', N'D6054-COMPROBANTE-ND', N'ND · Nota de débito', 8),
        (N'ALFA', N'D6054-COMPROBANTE-PR', N'PR · Presupuesto', 9)
    ) v(Menu, Clave, NombreWeb, OrdenWeb)
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.ALFACORE_MENU_WEB w
        WHERE w.Menu = v.Menu AND UPPER(LTRIM(RTRIM(w.Clave))) = v.Clave
    );

    UPDATE dbo.ALFACORE_MENU_WEB
    SET PadreClave = N'D6054-COMPROBANTES', RutaWeb = NULL, Componente = NULL, HabilitadoWeb = 1
    WHERE Menu = N'ALFA' AND Clave IN (N'D6054-COMPROBANTE-ND', N'D6054-COMPROBANTE-PR');
END;

IF OBJECT_ID(N'dbo.ALFACORE_TAREAS_WEB', N'U') IS NOT NULL
BEGIN
    INSERT INTO dbo.ALFACORE_TAREAS_WEB (Usuario, Sistema, Clave, FechaHoraGrabacion, UsuarioGrabacion)
    SELECT DISTINCT LTRIM(RTRIM(t.Usuario)), LTRIM(RTRIM(t.Sistema)), v.Clave, GETDATE(), N'SYSTEM'
    FROM dbo.ALFACORE_TAREAS_WEB t
    CROSS JOIN (VALUES (N'D6054-COMPROBANTE-ND'), (N'D6054-COMPROBANTE-PR')) v(Clave)
    WHERE UPPER(LTRIM(RTRIM(t.Clave))) = N'D6054-COMPROBANTE-FC'
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.ALFACORE_TAREAS_WEB x
          WHERE UPPER(LTRIM(RTRIM(x.Usuario))) = UPPER(LTRIM(RTRIM(t.Usuario)))
            AND UPPER(LTRIM(RTRIM(x.Sistema))) = UPPER(LTRIM(RTRIM(t.Sistema)))
            AND UPPER(LTRIM(RTRIM(x.Clave))) = v.Clave
      );
END;
