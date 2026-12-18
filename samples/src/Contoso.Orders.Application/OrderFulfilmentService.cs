namespace Contoso.Orders.Application;

/// <summary>
/// Provides the (idempotent) order fulfilment operations; i.e. the steps of the order process saga.
/// </summary>
[ScopedService<IOrderFulfilmentService>]
public class OrderFulfilmentService(IUnitOfWork unitOfWork, IOrderRepository repository, IPaymentAdapter paymentAdapter, IWarehouseAdapter warehouseAdapter, ILogger<OrderFulfilmentService> logger) : IOrderFulfilmentService
{
    private const int MaxCancelReasonLength = 500;

    private readonly IUnitOfWork _unitOfWork = unitOfWork.ThrowIfNull();
    private readonly IOrderRepository _repository = repository.ThrowIfNull();
    private readonly IPaymentAdapter _paymentAdapter = paymentAdapter.ThrowIfNull();
    private readonly IWarehouseAdapter _warehouseAdapter = warehouseAdapter.ThrowIfNull();
    private readonly ILogger _logger = logger.ThrowIfNull();

    /// <inheritdoc/>
    public async Task<string?> AuthorizePaymentAsync(string id, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode != OrderStatus.Placed)
            return order.StatusCode;

        // The gateway authorization is idempotent per order; a re-executed step receives the same outcome.
        var authorization = await _paymentAdapter.AuthorizeAsync(order, ct).ConfigureAwait(false);
        if (!authorization.IsApproved)
        {
            await CancelOrderAsync(order, $"Payment declined: {authorization.DeclineReason ?? "no reason provided"}.", ct).ConfigureAwait(false);
            return order.StatusCode;
        }

        order.StatusCode = OrderStatus.Authorized;
        order.PaymentAuthorizationId = authorization.AuthorizationId;
        await UpdateAsync(order, "Authorized", ct).ConfigureAwait(false);
        return order.StatusCode;
    }

    /// <inheritdoc/>
    public async Task RequestDispatchAsync(string id, string requestId, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode != OrderStatus.Authorized)
            return;

        // There is no state change; the command is published via the outbox (durable). A re-executed step sends a duplicate request (same identifier), which the warehouse tolerates.
        await _unitOfWork.TransactionAsync(_ =>
        {
            _warehouseAdapter.RequestShipment(order, requestId.ThrowIfNullOrEmpty());
            return Task.CompletedTask;
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task DispatchOverdueAsync(string id, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode != OrderStatus.Authorized)
            return;

        await PublishEventAsync(id, "DispatchOverdue", ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task CompleteDispatchAsync(string id, string? trackingNumber, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode == OrderStatus.Dispatched)
            return;

        if (order.StatusCode != OrderStatus.Authorized)
            throw new BusinessException("Order cannot be dispatched as it is not authorized.");

        order.StatusCode = OrderStatus.Dispatched;
        order.TrackingNumber = trackingNumber;
        await UpdateAsync(order, "Dispatched", ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task CapturePaymentAsync(string id, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode != OrderStatus.Dispatched)
            throw new BusinessException("Order payment cannot be captured as it is not dispatched.");

        // The gateway capture is idempotent per order; a re-executed step is safe.
        await _paymentAdapter.CaptureAsync(order, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task PaymentCaptureFailedAsync(string id, string? reason, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode != OrderStatus.Dispatched)
            return;

        // The goods have shipped, so the order remains dispatched; the event alerts (finance) that manual intervention is required.
        _logger.LogWarning("Payment capture failed for dispatched order {OrderId}: {Reason}", id, reason);
        await PublishEventAsync(id, "PaymentCaptureFailed", ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task CancelAsync(string id, string reason, CancellationToken ct = default)
    {
        var order = await GetRequiredAsync(id, ct).ConfigureAwait(false);
        if (order.StatusCode == OrderStatus.Cancelled)
            return;

        if (order.StatusCode == OrderStatus.Dispatched)
            throw new BusinessException("Order cannot be cancelled as it has been dispatched.");

        // Release the authorized funds (idempotent per order) before the cancellation is committed.
        if (order.PaymentAuthorizationId is not null)
            await _paymentAdapter.VoidAsync(order, ct).ConfigureAwait(false);

        await CancelOrderAsync(order, reason.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the order; throws a <see cref="NotFoundException"/> where it does not exist.
    /// </summary>
    private async Task<Order> GetRequiredAsync(string id, CancellationToken ct)
    {
        var order = await _repository.GetAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        NotFoundException.ThrowIfDefault(order);
        return order;
    }

    /// <summary>
    /// Cancels the order and returns the (checkout-reserved) stock via the warehouse, within a single transaction.
    /// </summary>
    /// <remarks>The stock return is idempotent within the warehouse, so it is always requested; where the warehouse cancelled the shipment it has already returned the stock, and the request is a no-op.</remarks>
    private Task CancelOrderAsync(Order order, string reason, CancellationToken ct)
    {
        order.StatusCode = OrderStatus.Cancelled;
        order.CancelReason = reason.Length <= MaxCancelReasonLength ? reason : reason[..(char.IsHighSurrogate(reason[MaxCancelReasonLength - 1]) ? MaxCancelReasonLength - 1 : MaxCancelReasonLength)];
        return UpdateAsync(order, "Cancelled", ct, () => _warehouseAdapter.ReturnStock(order.Id!));
    }

    /// <summary>
    /// Updates the order and publishes the corresponding event (plus any additional outbox messages) within a single transaction.
    /// </summary>
    private Task UpdateAsync(Order order, string action, CancellationToken ct, Action? additional = null) => _unitOfWork.TransactionAsync(async tct =>
    {
        var dr = await _repository.UpdateAsync(order, tct).ConfigureAwait(false);
        dr.WhereMutated(v =>
        {
            _unitOfWork.Events.Add(EventData.CreateEventWith(v, action));
            additional?.Invoke();
        });
    }, ct);

    /// <summary>
    /// Publishes the key-only event via the outbox.
    /// </summary>
    private Task PublishEventAsync(string id, string action, CancellationToken ct) => _unitOfWork.TransactionAsync(_ =>
    {
        _unitOfWork.Events.Add(EventData.CreateEvent<Order>(action).WithKey(id));
        return Task.CompletedTask;
    }, ct);
}
