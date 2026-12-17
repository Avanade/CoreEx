namespace Contoso.Products.Application.Interfaces;

public interface IShipmentService
{
    /// <summary>
    /// Requests the shipment (the <c>shipment.request</c> command): it is recorded as pending dispatch by the warehouse, with the deferred <paramref name="replyContext"/>.
    /// </summary>
    /// <param name="request">The <see cref="ShipmentRequest"/>.</param>
    /// <param name="replyContext">The deferred <see cref="EventReplyContext"/>; the reply is sent when the shipment is dispatched or cancelled. <see langword="null"/> where no reply was requested.</param>
    /// <returns>The <see cref="Shipment"/>.</returns>
    /// <remarks>This is idempotent: where the shipment already exists the latest <paramref name="replyContext"/> replaces the persisted one while pending; otherwise (already dispatched or cancelled), the outcome is replied again.</remarks>
    Task<Shipment> RequestAsync(ShipmentRequest request, EventReplyContext? replyContext, CancellationToken ct = default);

    /// <summary>
    /// Dispatches the pending shipment, sending the deferred <see cref="EventReplyOutcome.Succeeded"/> reply.
    /// </summary>
    /// <param name="id">The shipment identifier.</param>
    /// <param name="request">The <see cref="ShipmentDispatchRequest"/>.</param>
    /// <returns>The dispatched <see cref="Shipment"/>.</returns>
    Task<Shipment> DispatchAsync(string id, ShipmentDispatchRequest request, CancellationToken ct = default);

    /// <summary>
    /// Cancels the pending shipment that cannot be fulfilled, returning its stock to inventory and sending the deferred <see cref="EventReplyOutcome.Failed"/> reply.
    /// </summary>
    /// <param name="id">The shipment identifier.</param>
    /// <param name="request">The <see cref="ShipmentCancelRequest"/>.</param>
    /// <returns>The cancelled <see cref="Shipment"/>.</returns>
    Task<Shipment> CancelAsync(string id, ShipmentCancelRequest request, CancellationToken ct = default);
}
