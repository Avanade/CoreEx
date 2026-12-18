namespace Contoso.Orders.Application.Adapters.Payments;

/// <summary>
/// Provides the anti-corruption boundary to the (external) payment gateway.
/// </summary>
/// <remarks>Each operation is idempotent per order (the gateway idempotency key is derived from the order identifier), so a retried or re-executed operation is safe.</remarks>
public interface IPaymentAdapter
{
    /// <summary>
    /// Authorizes (reserves) the payment of the order total.
    /// </summary>
    /// <param name="order">The <see cref="Order"/>.</param>
    /// <param name="ct">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="PaymentAuthorization"/>; a decline is a (business) outcome, not an error.</returns>
    Task<PaymentAuthorization> AuthorizeAsync(Order order, CancellationToken ct = default);

    /// <summary>
    /// Captures (collects) the previously authorized payment.
    /// </summary>
    /// <param name="order">The <see cref="Order"/> (with its <see cref="Order.PaymentAuthorizationId"/>).</param>
    /// <param name="ct">The <see cref="CancellationToken"/>.</param>
    Task CaptureAsync(Order order, CancellationToken ct = default);

    /// <summary>
    /// Voids (releases) the previously authorized payment.
    /// </summary>
    /// <param name="order">The <see cref="Order"/> (with its <see cref="Order.PaymentAuthorizationId"/>).</param>
    /// <param name="ct">The <see cref="CancellationToken"/>.</param>
    Task VoidAsync(Order order, CancellationToken ct = default);
}
