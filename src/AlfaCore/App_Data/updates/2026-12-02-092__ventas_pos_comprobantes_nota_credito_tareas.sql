/*
    2026-12-02 · Autorización por usuario de las notas de crédito del POS (NC y NCFP).
    Son excepciones: se piden desde el menú del POS (con la clave TPV_ClaveNotaCredito si está configurada) y piden el
    comprobante origen. A diferencia de FC/FP/NP/RM, NO se otorgan solas a los usuarios existentes: cada una se agrega
    desde Autorización de tareas, en «Comprobantes habilitados».
    No escribe TA_MENU ni TA_TAREAS. Idempotente.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.ALFACORE_MENU_WEB', N'U') IS NULL RETURN;

IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'NombreWeb') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD NombreWeb nvarchar(150) NULL;
IF COL_LENGTH(N'dbo.ALFACORE_MENU_WEB', N'PadreClave') IS NULL
    ALTER TABLE dbo.ALFACORE_MENU_WEB ADD PadreClave nvarchar(50) NULL;

-- Solo si ya existe el nodo «Comprobantes habilitados» del punto de venta.
IF EXISTS (SELECT 1 FROM dbo.ALFACORE_MENU_WEB WHERE Menu = N'ALFA' AND Clave = N'D6054-COMPROBANTES')
BEGIN
    INSERT INTO dbo.ALFACORE_MENU_WEB
        (Menu, Clave, PadreClave, NombreWeb, RutaWeb, Componente, Icono, HabilitadoWeb, OrdenWeb, EsFavoritoDefault)
    SELECT v.Menu, v.Clave, N'D6054-COMPROBANTES', v.NombreWeb, NULL, NULL, N'bi-receipt-cutoff', 1, v.OrdenWeb, 0
    FROM (VALUES
        (N'ALFA', N'D6054-COMPROBANTE-NC', N'NC · Nota de crédito', 6),
        (N'ALFA', N'D6054-COMPROBANTE-NCFP', N'NCFP · Nota de crédito proforma', 7)
    ) v(Menu, Clave, NombreWeb, OrdenWeb)
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.ALFACORE_MENU_WEB w
        WHERE w.Menu = v.Menu AND UPPER(LTRIM(RTRIM(w.Clave))) = v.Clave
    );

    UPDATE dbo.ALFACORE_MENU_WEB
    SET PadreClave = N'D6054-COMPROBANTES', RutaWeb = NULL, Componente = NULL, HabilitadoWeb = 1
    WHERE Menu = N'ALFA' AND Clave IN (N'D6054-COMPROBANTE-NC', N'D6054-COMPROBANTE-NCFP');
END;
