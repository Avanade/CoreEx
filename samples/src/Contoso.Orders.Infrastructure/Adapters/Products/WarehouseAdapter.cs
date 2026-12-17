namespace Contoso.Orders.Infrastructure.Adapters.Products;

/// <summary>
/// Provides the <see cref="IWarehouseAdapter"/> using commands addressed to the <c>Products</c> domain, published via the transactional outbox.
/// </summary>
/// <param name="eventPublisher">The (outbox) <see cref="IEventPublisher"/>.</param>
[ScopedService<IWarehouseAdapter>]
public class WarehouseAdapter(IEventPublisher eventPublisher) : IWarehouseAdapter
{
    /// <summary>
    /// Gets the reply-to destination (this domain); the reply is routed to the 'orders' command queue.
    /// </summary>
    public const string ReplyTo = "orders";

    private readonly IEventPublisher _eventPublisher = eventPublisher.ThrowIfNull();

    /// <inheritdoc/>
    /// <remarks>The command identifier is the orchestration request identifier (the reply causation identifier), and the key is the order identifier (the orchestration instance identifier); see the
    /// <c>ShipmentReplySubscriber</c>. The partition key keeps all messages for the order within a single session.</remarks>
    public void RequestShipment(Order order, string requestId)
    {
        var orderId = order.ThrowIfNull().Id.ThrowIfNullOrEmpty();
        var request = new ShipmentRequest
        {
            Id = orderId,
            ShippingAddress = order.ShippingAddress,
            Items = [.. (order.Items ?? []).Select(i => new ShipmentRequestItem { ProductId = i.ProductId, Quantity = i.Quantity, UnitOfMeasureCode = i.UnitOfMeasureCode })]
        };

        var command = EventData.CreateCommand("products", "shipment", "request").WithKey(orderId).WithValue(request);
        command.Id = requestId.ThrowIfNullOrEmpty();
        command.PartitionKey = orderId;
        command.ReplyTo = ReplyTo;
        _eventPublisher.Add(command);
    }

    /// <inheritdoc/>
    public void ReturnStock(string orderId) => _eventPublisher.Add(EventData.CreateCommand("products", "stock", "return").WithKey(orderId.ThrowIfNullOrEmpty()));
}
