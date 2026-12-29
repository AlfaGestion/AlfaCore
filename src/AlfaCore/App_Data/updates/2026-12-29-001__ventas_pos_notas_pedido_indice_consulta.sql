/*
   Índice para la bandeja de notas de pedido del POS.
   La consulta pide primero por tipo y fecha y recién después pagina; sin este
   acceso SQL Server debe ordenar una cantidad grande de comprobantes.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.V_MV_Cpte', N'U') IS NULL
    RETURN;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.V_MV_Cpte')
      AND name = N'IX_V_MV_Cpte_POS_TipoFecha'
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_V_MV_Cpte_POS_TipoFecha
        ON dbo.V_MV_Cpte (TC ASC, FECHA DESC, ID DESC)
        INCLUDE (IDCOMPROBANTE, IDCOMPLEMENTO, CUENTA, NOMBRE, TELEFONO,
                 FECHAENTREGA, IMPORTE, COMENTARIOS, ANULADA, BLOQUEADA,
                 FINALIZADA, CERRADA, SUCURSAL, UNEGOCIO, NUMERO, DOCUMENTONUMERO);
END;

IF OBJECT_ID(N'dbo.V_MV_CPTEINSUMOS', N'U') IS NOT NULL
   AND NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.V_MV_CPTEINSUMOS')
      AND name = N'IX_V_MV_CpteInsumos_POS_Comprobante'
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_V_MV_CpteInsumos_POS_Comprobante
        ON dbo.V_MV_CPTEINSUMOS (TC ASC, IDCOMPROBANTE ASC, IDCOMPLEMENTO ASC, SECUENCIA ASC, ID ASC);
END;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.V_MV_Cpte')
      AND name = N'IX_V_MV_Cpte_POS_PendientesEntrega'
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_V_MV_Cpte_POS_PendientesEntrega
        ON dbo.V_MV_Cpte
        (TC ASC, ANULADA ASC, BLOQUEADA ASC, FINALIZADA ASC, CERRADA ASC, FECHAENTREGA ASC, ID ASC)
        INCLUDE (IDCOMPROBANTE, IDCOMPLEMENTO, CUENTA, NOMBRE, TELEFONO, FECHA, IMPORTE, COMENTARIOS, SUCURSAL, UNEGOCIO, DOCUMENTONUMERO);
END;
