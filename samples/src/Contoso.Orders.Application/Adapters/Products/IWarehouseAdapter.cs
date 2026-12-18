namespace Contoso.Orders.Application.Adapters.Products;

/// <summary>
/// Provides the anti-corruption boundary to the <c>Products</c> domain warehouse (the stock owner, which ships the order).
/// </summary>
/// <remarks>The commands are added to the unit of work's transactional outbox; invoke within the <see cref="IUnitOfWork.TransactionAsync(Func{CancellationToken, Task}, CancellationToken)"/> so they are published if, and only if, the
/// accompanying state change commits.</remarks>
public interface IWarehouseAdapter
{
    /// <summary>
    /// Adds the <c>products.shipment.request</c> command for the order, requesting a reply (deferred by the warehouse until the shipment is dispatched or cancelled).
    /// </summary>
    /// <param name="order">The <see cref="Order"/>.</param>
    /// <param name="requestId">The request (command) identifier; the reply causation identifier.</param>
    void RequestShipment(Order order, string requestId);

    /// <summary>
    /// Adds the <c>products.stock.return</c> command to return the (checkout-reserved) stock for the order to inventory.
    /// </summary>
    /// <param name="orderId">The order identifier (the reservation reference).</param>
    void ReturnStock(string orderId);
}
