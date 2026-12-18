namespace Contoso.Products.Subscribe.Subscribers;

/// <summary>
/// Processes the <c>stock.return</c> command (e.g. an order whose payment was declined) by returning the stock issued for the referenced checkout to inventory.
/// </summary>
/// <remarks>The command key is the original issue (reservation) reference identifier; the return is idempotent, so a redelivered command is safe.</remarks>
[ScopedService, Subscribe("contoso.products.stock.return")]
public class StockReturnSubscriber(IMovementService service) : SubscribedBase
{
    private readonly IMovementService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected async override Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        await _service.ReturnStockAsync(@event.Key.Required(), cancellationToken).ConfigureAwait(false);
        return Result.Success;
    }
}
