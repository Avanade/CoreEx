namespace Contoso.Products.Subscribe.Subscribers;

/// <summary>
/// Processes the <c>shipment.request</c> command by recording the shipment as pending dispatch; the reply is <b>deferred</b> until the warehouse dispatches or cancels the shipment.
/// </summary>
/// <remarks><see cref="EventReplyExtensions.DeferReply(EventSubscriberArgs)"/> is called unconditionally (it returns <see langword="null"/> where no reply was requested); the returned context is persisted with the shipment and the
/// automatic reply is not sent. Where this attempt fails terminally (e.g. an invalid request), the automatic <see cref="EventReplyOutcome.Failed"/> reply is still sent, as the context was never persisted.</remarks>
[ScopedService, Subscribe("contoso.products.shipment.request.v1")]
public class ShipmentRequestSubscriber(IShipmentService service) : SubscribedBase<ShipmentRequest>
{
    private readonly IShipmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected async override Task<Result> OnReceiveAsync(ShipmentRequest value, EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        var replyContext = args.DeferReply();
        await _service.RequestAsync(value, replyContext, cancellationToken).ConfigureAwait(false);
        return Result.Success;
    }
}
