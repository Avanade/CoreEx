namespace Contoso.Orders.Infrastructure.Adapters.Payments;

/// <summary>
/// Provides the <see cref="IPaymentAdapter"/> using the external payment gateway (see <see cref="PaymentsHttpClient"/>).
/// </summary>
/// <param name="client">The <see cref="PaymentsHttpClient"/>.</param>
[ScopedService<IPaymentAdapter>]
public class PaymentAdapter(PaymentsHttpClient client) : IPaymentAdapter
{
    private readonly PaymentsHttpClient _client = client.ThrowIfNull();

    /// <inheritdoc/>
    public async Task<PaymentAuthorization> AuthorizeAsync(Order order, CancellationToken ct = default)
    {
        var response = await _client.AuthorizeAsync(new PaymentAuthorizeRequest { Reference = order.ThrowIfNull().Id, CustomerId = order.CustomerId, Amount = order.Total }, GetIdempotencyKey(order, "authorize"), ct).ConfigureAwait(false);
        return string.Equals(response.Status, PaymentAuthorizeResponse.ApprovedStatus, StringComparison.OrdinalIgnoreCase)
            ? new PaymentAuthorization(true, response.Id.ThrowIfNullOrEmpty(), null)
            : new PaymentAuthorization(false, null, response.DeclineReason);
    }

    /// <inheritdoc/>
    public Task CaptureAsync(Order order, CancellationToken ct = default)
        => _client.CaptureAsync(order.ThrowIfNull().PaymentAuthorizationId.ThrowIfNullOrEmpty(), new PaymentCaptureRequest { Amount = order.Total }, GetIdempotencyKey(order, "capture"), ct);

    /// <inheritdoc/>
    public Task VoidAsync(Order order, CancellationToken ct = default)
        => _client.VoidAsync(order.ThrowIfNull().PaymentAuthorizationId.ThrowIfNullOrEmpty(), GetIdempotencyKey(order, "void"), ct);

    /// <summary>
    /// Gets the deterministic (per order and operation) gateway idempotency key.
    /// </summary>
    private static string GetIdempotencyKey(Order order, string operation) => $"{order.Id}:{operation}";
}
