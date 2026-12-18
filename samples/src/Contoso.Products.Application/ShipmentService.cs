namespace Contoso.Products.Application;

/// <summary>
/// Provides the warehouse shipment (fulfilment) capabilities; demonstrates the <b>deferred command reply</b>: the <c>shipment.request</c> command is accepted immediately, but the reply is only sent (through the transactional outbox) when the
/// warehouse later dispatches or cancels the shipment.
/// </summary>
[ScopedService<IShipmentService>]
public class ShipmentService(IUnitOfWork unitOfWork, IShipmentRepository repository, IMovementService movementService) : IShipmentService
{
    private readonly IUnitOfWork _unitOfWork = unitOfWork.ThrowIfNull();
    private readonly IShipmentRepository _repository = repository.ThrowIfNull();
    private readonly IMovementService _movementService = movementService.ThrowIfNull();

    /// <inheritdoc/>
    public async Task<Shipment> RequestAsync(ShipmentRequest request, EventReplyContext? replyContext, CancellationToken ct = default)
    {
        await ShipmentRequestValidator.Default.ValidateAndThrowAsync(request, ct).ConfigureAwait(false);

        var (current, currentReplyContext) = await _repository.GetWithReplyContextAsync(request.Id!, ct).ConfigureAwait(false);

        return await _unitOfWork.TransactionAsync(async tct =>
        {
            if (current is null)
            {
                // Record the pending shipment with the reply context; the deferred reply is sent when the warehouse dispatches or cancels.
                var shipment = await _repository.CreateAsync(new Shipment
                {
                    Id = request.Id,
                    StatusCode = ShipmentStatus.Pending,
                    ShippingAddress = request.ShippingAddress,
                    Items = request.Items
                }, replyContext, tct).ConfigureAwait(false);

                _unitOfWork.Events.Add(EventData.CreateEventWith(shipment, "Requested"));
                return shipment;
            }

            // A repeated request (e.g. a redelivered command): while pending, the latest requester context replaces the persisted one; otherwise, the outcome is replied again as an earlier reply may have been lost.
            if (current.StatusCode == ShipmentStatus.Pending)
                return replyContext is null || replyContext == currentReplyContext ? current : await _repository.UpdateAsync(current, replyContext, tct).ConfigureAwait(false);

            if (replyContext is not null)
                _unitOfWork.Events.Add(CreateReply(current, replyContext));

            return current;
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<Shipment> DispatchAsync(string id, ShipmentDispatchRequest request, CancellationToken ct = default)
    {
        request.ThrowIfNull();
        await Validator.Create<ShipmentDispatchRequest>().HasProperty(x => x.TrackingNumber, p => p.Mandatory().MaximumLength(100)).ValidateAndThrowAsync(request, ct).ConfigureAwait(false);

        var (shipment, replyContext) = await _repository.GetWithReplyContextAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        NotFoundException.ThrowIfDefault(shipment);

        // Idempotent: a repeated dispatch with the same tracking number is a no-op.
        if (shipment.StatusCode == ShipmentStatus.Dispatched && shipment.TrackingNumber == request.TrackingNumber)
            return shipment;

        if (shipment.StatusCode != ShipmentStatus.Pending)
            throw new BusinessException("Shipment cannot be dispatched as it is not pending.");

        shipment.StatusCode = ShipmentStatus.Dispatched;
        shipment.TrackingNumber = request.TrackingNumber;

        // The status change, the 'dispatched' event and the deferred reply commit atomically via the outbox.
        return await _unitOfWork.TransactionAsync(async tct =>
        {
            shipment = await _repository.UpdateAsync(shipment, replyContext, tct).ConfigureAwait(false);
            _unitOfWork.Events.Add(EventData.CreateEventWith(shipment, "Dispatched"));
            if (replyContext is not null)
                _unitOfWork.Events.Add(CreateReply(shipment, replyContext));

            return shipment;
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<Shipment> CancelAsync(string id, ShipmentCancelRequest request, CancellationToken ct = default)
    {
        request.ThrowIfNull();
        await Validator.Create<ShipmentCancelRequest>().HasProperty(x => x.Reason, p => p.Mandatory().MaximumLength(500)).ValidateAndThrowAsync(request, ct).ConfigureAwait(false);

        var (shipment, replyContext) = await _repository.GetWithReplyContextAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        NotFoundException.ThrowIfDefault(shipment);

        // Idempotent: a repeated cancellation is a no-op.
        if (shipment.StatusCode == ShipmentStatus.Cancelled)
            return shipment;

        if (shipment.StatusCode != ShipmentStatus.Pending)
            throw new BusinessException("Shipment cannot be cancelled as it is not pending.");

        shipment.StatusCode = ShipmentStatus.Cancelled;
        shipment.CancelReason = request.Reason;

        // The status change, the stock return (the goods never left the warehouse; any shrinkage is corrected by a stock adjustment), the 'cancelled' event and the deferred failure reply commit atomically.
        return await _unitOfWork.TransactionAsync(async tct =>
        {
            shipment = await _repository.UpdateAsync(shipment, replyContext, tct).ConfigureAwait(false);
            await _movementService.ReturnStockAsync(shipment.Id!, tct).ConfigureAwait(false);
            _unitOfWork.Events.Add(EventData.CreateEventWith(shipment, "Cancelled"));
            if (replyContext is not null)
                _unitOfWork.Events.Add(CreateReply(shipment, replyContext));

            return shipment;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the deferred reply for the completed <paramref name="shipment"/>: succeeded (with the shipment as the result) when dispatched; otherwise, failed with the cancellation reason.
    /// </summary>
    private static EventData CreateReply(Shipment shipment, EventReplyContext replyContext) => shipment.StatusCode == ShipmentStatus.Dispatched
        ? EventData.CreateReply(replyContext).WithValue(shipment)
        : EventData.CreateFailedReply(replyContext, new BusinessException(shipment.CancelReason ?? "Shipment was cancelled.").WithErrorCode("shipment-cancelled"));
}
