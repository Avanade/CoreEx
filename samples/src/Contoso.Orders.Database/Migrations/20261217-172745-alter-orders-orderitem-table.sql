-- Alter table: [Orders].[OrderItem]
-- The order items capture the checked-out basket item details.

BEGIN TRANSACTION

ALTER TABLE [Orders].[OrderItem]
  ADD [Sku] NVARCHAR(50) NULL,
      [Text] NVARCHAR(250) NULL,
      [UnitOfMeasureCode] NVARCHAR(50) NULL,
      [Total] DECIMAL(18, 4) NOT NULL DEFAULT 0

COMMIT TRANSACTION
