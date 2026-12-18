-- Migrate the order statuses: the (pending/submitted/confirmed) lifecycle is replaced by the fulfilment (placed/authorized/dispatched/cancelled) lifecycle.

BEGIN TRANSACTION

UPDATE [Orders].[Order] SET [StatusCode] = 'P' WHERE [StatusCode] = 'S'
UPDATE [Orders].[Order] SET [StatusCode] = 'D' WHERE [StatusCode] = 'C'
DELETE FROM [Orders].[OrderStatus] WHERE [Code] IN ('S', 'C')

COMMIT TRANSACTION
