namespace Contoso.Orders.Subscribe.Subscribers;

/// <summary>
/// Processes the self-addressed <c>order.process</c> command (published via the outbox when an order is submitted) by starting the order processing orchestration.
/// </summary>
/// <remarks>The command is the durable hand-off between the submit transaction and the orchestration; the start is idempotent (the instance identifier is the order identifier), so a redelivered command is safe.</remarks>
[ScopedService, Subscribe("contoso.orders.order.process")]
public class OrderProcessSubscriber(IOrderService service) : SubscribedBase
{
    private readonly IOrderService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected async override Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        await _service.ProcessAsync(@event.Key.Required(), cancellationToken).ConfigureAwait(false);
        return Result.Success;
    }
}
