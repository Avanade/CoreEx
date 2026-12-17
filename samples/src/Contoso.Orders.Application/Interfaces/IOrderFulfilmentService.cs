namespace Contoso.Orders.Application.Interfaces;

/// <summary>
/// Provides the order fulfilment operations; i.e. the steps of the order process saga (payment, dispatch, compensation).
/// </summary>
/// <remarks>Each step is idempotent (a re-executed step for an order that has already progressed is a no-op) as a Durable Task activity may be executed more than once.</remarks>
public interface IOrderFulfilmentService
{
    /// <summary>
    /// Authorizes the payment; the order is authorized where approved, or cancelled (and the stock returned) where declined.
    /// </summary>
    /// <returns>The resulting order status code.</returns>
    Task<string?> AuthorizePaymentAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Requests the authorized order be shipped by the warehouse; the <paramref name="requestId"/> is the identifier of the command whose reply is awaited.
    /// </summary>
    Task RequestDispatchAsync(string id, string requestId, CancellationToken ct = default);

    /// <summary>
    /// Raises the <c>dispatchoverdue</c> event where the authorized order has not been dispatched within the expected time.
    /// </summary>
    Task DispatchOverdueAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Completes the dispatch of the authorized order with the shipment <paramref name="trackingNumber"/>.
    /// </summary>
    Task CompleteDispatchAsync(string id, string? trackingNumber, CancellationToken ct = default);

    /// <summary>
    /// Captures the payment for the dispatched order.
    /// </summary>
    Task CapturePaymentAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Raises the <c>paymentcapturefailed</c> event where the payment could not be captured for the dispatched order (requires manual intervention; the goods have shipped).
    /// </summary>
    Task PaymentCaptureFailedAsync(string id, string? reason, CancellationToken ct = default);

    /// <summary>
    /// Cancels the order, voiding any authorized payment and returning the stock.
    /// </summary>
    Task CancelAsync(string id, string reason, CancellationToken ct = default);
}