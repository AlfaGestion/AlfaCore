-- Tickets → Informes:
--   TICKETS-WA-INFORME-PLANTILLA      el informe sale siempre por WhatsApp con una plantilla aprobada por Meta, así llega
--                                     aunque hayan pasado más de 24 horas desde el último mensaje del cliente. Valor: id,
--                                     nombre de Meta o nombre visible. Vacía = informe_de_ticket (la que arma el botón
--                                     «Crear plantilla para informes»).
--   TICKETS-INFORME-WHATSAPP-SOPORTE  número de WhatsApp de soporte (con código de país y área). Si está, en el link del
--                                     informe «Tengo una consulta» ofrece escribir por WhatsApp con un mensaje ya armado
--                                     (quién escribe y de qué ticket). Vacía = no se ofrece.
-- Idempotente: solo inserta las claves que faltan y nunca pisa un valor ya configurado.
IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
BEGIN
    DECLARE @k TABLE (Clave nvarchar(100) NOT NULL, Valor nvarchar(150) NOT NULL);
    INSERT INTO @k (Clave, Valor) VALUES
        (N'TICKETS-WA-INFORME-PLANTILLA', N''),
        (N'TICKETS-INFORME-WHATSAPP-SOPORTE', N'');

    INSERT INTO dbo.TA_CONFIGURACION (CLAVE, VALOR, GRUPO, FechaHora_Grabacion, FechaHora_Modificacion)
    SELECT k.Clave, k.Valor, N'TICKETS', GETDATE(), GETDATE()
    FROM @k k
    WHERE NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION c WHERE UPPER(LTRIM(RTRIM(c.CLAVE))) = UPPER(k.Clave));
END;
GO
