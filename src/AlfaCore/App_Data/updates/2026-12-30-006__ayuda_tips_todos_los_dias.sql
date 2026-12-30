/*
    Alfi (2026-12-30, pedido de Evelyn): los "¿Sabías que…?" salen una vez por día en lugar de cada 2 días.
    AYUDA_TIPS_CADA_DIAS (grupo AYUDA) pasa de 2 a 1 solo si sigue con el valor de fábrica; otro valor no se toca.
    No escribe TA_MENU ni TA_TAREAS. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
    UPDATE dbo.TA_CONFIGURACION
       SET VALOR = N'1', FechaHora_Modificacion = GETDATE()
     WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'AYUDA_TIPS_CADA_DIAS'
       AND LTRIM(RTRIM(ISNULL(VALOR, N''))) = N'2';
GO
