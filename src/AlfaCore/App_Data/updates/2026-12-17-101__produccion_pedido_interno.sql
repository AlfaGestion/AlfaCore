/*
    2026-12-17 · Producción: pedidos internos entre sectores.
    1. PROD_PEDIDO_INTERNO: estado de cada transferencia entre sectores de una nota de pedido (NP): qué sector prepara qué para
       cuál otro. La necesidad sale de las fórmulas; acá solo se guarda cuándo se envió y cuándo se recibió. Estado: 1 enviado,
       2 recibido (pendiente = sin fila). Sin FKs. No toca el comprobante.
    2. Clave PROD_INTERNOS_BLOQUEAN_CIERRE (grupo PRODUCCION): SI = un sector no cierra su parte del pedido hasta recibir lo que
       otro sector le prepara (los triples para el tostado).
    Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_PEDIDO_INTERNO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_PEDIDO_INTERNO
    (
        IdCpte          int NOT NULL,                    -- V_MV_CPTE.ID de la NP
        Origen          nvarchar(60) NOT NULL,           -- sector que lo prepara
        Destino         nvarchar(60) NOT NULL,           -- sector que lo necesita
        Articulo        nvarchar(25) NOT NULL,
        IdComprobante   nvarchar(30) NOT NULL,
        Cantidad        decimal(18,4) NOT NULL,
        Estado          tinyint NOT NULL CONSTRAINT DF_PROD_PEDIDO_INTERNO_Estado DEFAULT (1),
        FechaEnvio      datetime NULL,
        UsuarioEnvio    nvarchar(60) NOT NULL CONSTRAINT DF_PROD_PEDIDO_INTERNO_UEnvio DEFAULT (N''),
        FechaRecepcion  datetime NULL,
        UsuarioRecepcion nvarchar(60) NOT NULL CONSTRAINT DF_PROD_PEDIDO_INTERNO_URecep DEFAULT (N''),
        CONSTRAINT PK_PROD_PEDIDO_INTERNO PRIMARY KEY (IdCpte, Origen, Destino, Articulo)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'PROD_INTERNOS_BLOQUEAN_CIERRE')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, FechaHora_Grabacion) VALUES (N'PRODUCCION', N'PROD_INTERNOS_BLOQUEAN_CIERRE', N'SI', GETDATE());
GO
