/*
    2026-12-12 · Producción: vínculo entre órdenes de producción y pedidos (notas de pedido).
    PROD_OP_PEDIDO: qué cantidad de cada artículo de un pedido cubre cada orden. IdOp = 0 significa cubierto con stock.
    Sin FKs. Idempotente. Compatibility level 80/100.
*/
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.PROD_OP_PEDIDO', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PROD_OP_PEDIDO
    (
        IdOpPedido    int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PROD_OP_PEDIDO PRIMARY KEY,
        IdOp          int NOT NULL,
        IdCpte        int NOT NULL,
        IdComprobante nvarchar(20) NOT NULL CONSTRAINT DF_PROD_OP_PEDIDO_Cpte DEFAULT (N''),
        Articulo      nvarchar(30) NOT NULL,
        Cantidad      decimal(18,4) NOT NULL,
        FechaHora     datetime NOT NULL CONSTRAINT DF_PROD_OP_PEDIDO_Fecha DEFAULT (GETDATE())
    );
    CREATE INDEX IX_PROD_OP_PEDIDO_Cpte ON dbo.PROD_OP_PEDIDO (IdCpte);
    CREATE INDEX IX_PROD_OP_PEDIDO_Op ON dbo.PROD_OP_PEDIDO (IdOp);
END
GO
