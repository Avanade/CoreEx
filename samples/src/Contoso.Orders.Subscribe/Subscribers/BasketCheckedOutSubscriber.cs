namespace Contoso.Orders.Subscribe.Subscribers;

/// <summary>
/// Places the order from the <c>Shopping</c> checked-out basket event (event business process; the checkout is where the stock was reserved and confirmed, the order then fulfils it).
/// </summary>
/// <remarks>Placement is idempotent (the order identifier is the basket identifier), so a redelivered event is safe. An invalid payload is a producer contract violation and is dead-lettered for investigation.</remarks>
[ScopedService, Subscribe("contoso.shopping.basket.checkedout.v1")]
public class BasketCheckedOutSubscriber : SubscribedBase<Basket>
{
    private readonly IOrderService _service;

    /// <summary>
    /// Initializes a new instance of the <see cref="BasketCheckedOutSubscriber"/> class.
    /// </summary>
    /// <param name="service">The <see cref="IOrderService"/>.</param>
    public BasketCheckedOutSubscriber(IOrderService service)
    {
        _service = service.ThrowIfNull();
        InvalidDataHandling = ErrorHandling.DeadLetter;
    }

    /// <inheritdoc/>
    public override IValidator<Basket>? ValueValidator => BasketValidator.Default;

    /// <inheritdoc/>
    protected override async Task<Result> OnReceiveAsync(Basket value, EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        await _service.PlaceAsync(value, cancellationToken).ConfigureAwait(false);
        return Result.Success;
    }
}
