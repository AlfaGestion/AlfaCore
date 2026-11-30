-- Consultas con IA (MCP): maestro de unidades de negocio en el esquema dir.
--
-- dir.vw_Ventas y dir.vw_Compras traen solo el CODIGO de unidad de negocio (UnidadNegocio = '1', '2'...), y el MCP
-- no podia leer V_TA_UnidadNegocio: la IA respondia "no tengo los nombres de las unidades".
-- dir.vw_UnidadesNegocio expone SOLO codigo y nombre (no CUIT, certificados, rutas ni punto de venta).
-- Se une con: UnidadNegocio (vw_Ventas / vw_Compras) = UnidadCodigo.
-- Seguro: si no compila en esta base, el error se agrega a IA_MCP_ESQUEMA_ERRORES. Idempotente.

DECLARE @error nvarchar(max);
IF SCHEMA_ID(N'dir') IS NOT NULL   -- sin esquema dir no hay nada que hacer (lo crea 2026-11-27-040)
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dir.vw_UnidadesNegocio', N'V') IS NOT NULL DROP VIEW dir.vw_UnidadesNegocio;
    EXEC(N'CREATE VIEW dir.vw_UnidadesNegocio
AS
SELECT LTRIM(RTRIM(u.Codigo))                                   AS UnidadCodigo,
       ISNULL(NULLIF(LTRIM(RTRIM(MAX(u.Descripcion))), N''''), LTRIM(RTRIM(u.Codigo))) AS UnidadNombre
FROM dbo.V_TA_UnidadNegocio u
WHERE NULLIF(LTRIM(RTRIM(u.Codigo)), N'''') IS NOT NULL
GROUP BY LTRIM(RTRIM(u.Codigo))');
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    SET @error = N'dir.vw_UnidadesNegocio (2026-11-30-040): ' + ERROR_MESSAGE();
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
