-- Alter table: [Orders].[Order]
-- The order is now placed from a checked-out basket (the order identifier is the basket identifier) and fulfilled by the order process saga.

BEGIN TRANSACTION

ALTER TABLE [Orders].[Order]
  ADD [ShippingAddressJson] NVARCHAR(2000) NULL,
      [Total] DECIMAL(18, 4) NOT NULL DEFAULT 0,
      [PaymentAuthorizationId] NVARCHAR(100) NULL,
      [TrackingNumber] NVARCHAR(100) NULL,
      [CancelReason] NVARCHAR(500) NULL

COMMIT TRANSACTION
