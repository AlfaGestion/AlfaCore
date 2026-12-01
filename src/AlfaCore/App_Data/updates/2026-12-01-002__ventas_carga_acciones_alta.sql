-- Ventas > Carga de comprobantes: historial de acciones (V_MV_CpteAcciones) de los comprobantes ya grabados.
-- Hasta el 01/12/2026 la carga de AlfaCore no registraba el alta, y el detalle del comprobante mostraba
-- "No hay historial de acciones". Se reconstruye el alta de cada operación GRABADA que no la tiene, con el
-- usuario y la fecha de la operación. Idempotente: solo inserta si el comprobante no tiene ya un alta.
IF OBJECT_ID(N'dbo.ALFACORE_VENTAS_CARGA_OPERACION', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.V_MV_CpteAcciones') IS NOT NULL
BEGIN
    INSERT INTO dbo.V_MV_CpteAcciones (TC, IDCOMPROBANTE, IDCOMPLEMENTO, TIPO_ACCION, FECHAHORA, USUARIO, PC, SYSTEMUSER,
        Fecha, Mes_Operativo, NUMEROASIENTO, Proceso, Cuenta)
    SELECT c.TC, c.IDCOMPROBANTE, 0, N'A', ISNULL(o.FechaActualizacion, o.FechaCreacion), LEFT(LTRIM(RTRIM(ISNULL(o.Usuario, N''))), 255),
        N'AlfaCore', N'Alta desde AlfaCore (registro reconstruido)', c.FECHA, MONTH(c.FECHA), o.NumeroAsiento,
        N'AlfaCore · Carga de comprobantes', LTRIM(RTRIM(c.CUENTA))
    FROM dbo.ALFACORE_VENTAS_CARGA_OPERACION o
    JOIN dbo.V_MV_CPTE c ON c.ID = o.FacturaId
    WHERE o.Estado = N'GRABADA' AND o.FacturaId IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.V_MV_CpteAcciones a
                      WHERE a.TC = c.TC AND a.IDCOMPROBANTE = c.IDCOMPROBANTE AND a.TIPO_ACCION IN (N'A', N'IN'));
END
GO
