/*
    2026-12-11 · Producción, fase 5: aviso «pedido listo» por WhatsApp.
    Claves de TA_CONFIGURACION (grupo PRODUCCION), solo si faltan:
      PROD_AVISO_LISTO_WHATSAPP = NO   (SI: al pasar un pedido a Listo se avisa al cliente)
      PROD_WA_LISTO_PLANTILLA   = ''   (id de la plantilla de Conversaciones, aprobada por Meta, solo cuerpo)
      PROD_WA_LISTO_NUMERO      = ''   (id del número de WhatsApp que envía; vacío = el predeterminado)
      PROD_WA_LISTO_PRUEBA      = ''   (celular de prueba: si está cargado, todos los avisos van ahí)
    Variables de la plantilla: {{1}} cliente, {{2}} número de pedido, {{3}} fecha y hora de entrega.
    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NULL RETURN;

DECLARE @cfg TABLE (Clave nvarchar(100), Valor nvarchar(150));
INSERT INTO @cfg VALUES (N'PROD_AVISO_LISTO_WHATSAPP', N'NO'), (N'PROD_WA_LISTO_PLANTILLA', N''),
                        (N'PROD_WA_LISTO_NUMERO', N''), (N'PROD_WA_LISTO_PRUEBA', N'');
INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion)
SELECT N'PRODUCCION', c.Clave, c.Valor, GETDATE() FROM @cfg c
WHERE NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION t WHERE UPPER(LTRIM(RTRIM(t.CLAVE))) = c.Clave);
