/*
  WhatsApp Embedded Signup: CK_WAEO_ActionReason acepta CALLBACK_ROUTING_CONFIGURATION_INVALID.
  Destino exclusivo: ALFA_CENTRAL. Idempotente. NO es ejecutado automáticamente por AlfaCore.

  El código usa ese motivo desde septiembre de 2026 (dirección pública del servidor mal configurada), pero la
  restricción nunca se amplió: el UPDATE fallaba y la conexión no quedaba en "requiere acción".
  Solo amplía los valores permitidos; no modifica datos. Compatible con SQL Server 2016 / compatibility level 100.
*/
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.WhatsAppEmbeddedOnboarding', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.WhatsAppEmbeddedOnboarding') AND name = N'CK_WAEO_ActionReason'
                     AND definition LIKE N'%CALLBACK_ROUTING_CONFIGURATION_INVALID%')
BEGIN
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.WhatsAppEmbeddedOnboarding') AND name = N'CK_WAEO_ActionReason')
        ALTER TABLE dbo.WhatsAppEmbeddedOnboarding DROP CONSTRAINT CK_WAEO_ActionReason;
    ALTER TABLE dbo.WhatsAppEmbeddedOnboarding WITH CHECK ADD CONSTRAINT CK_WAEO_ActionReason CHECK (ActionRequiredReason IS NULL OR ActionRequiredReason IN
    ('CUSTOMER_PAYMENT_SETUP_REQUIRED','REAUTHORIZATION_REQUIRED','CUSTOMER_ACTION_REQUIRED','WABA_CROSS_TENANT_CONFLICT','PHONE_CROSS_TENANT_CONFLICT',
     'CALLBACK_ROUTING_CONFIGURATION_INVALID'));
    COMMIT TRANSACTION;
END;
GO
