namespace Contoso.Orders.Infrastructure.Clients.Payments;

/// <summary>
/// Provides the HTTP facade for the external payment gateway.
/// </summary>
/// <param name="httpClient">The <see cref="HttpClient"/>.</param>
/// <remarks>Each request carries an explicit idempotency key so that a retried request (HTTP resilience, or a re-executed Durable Task activity) is processed at most once by the gateway.</remarks>
public class PaymentsHttpClient(HttpClient httpClient)
{
    private readonly HttpClient _httpClient = httpClient.ThrowIfNull();

    /// <summary>
    /// Authorizes the payment.
    /// </summary>
    public async Task<PaymentAuthorizeResponse> AuthorizeAsync(PaymentAuthorizeRequest request, string idempotencyKey, CancellationToken ct = default)
        => (await _httpClient.Post("api/payments/authorizations").WithIdempotencyKey(idempotencyKey).WithJson(request).ToResultAsync<PaymentAuthorizeResponse>(ct).ConfigureAwait(false)).Value;

    /// <summary>
    /// Captures the authorized payment.
    /// </summary>
    public async Task CaptureAsync(string authorizationId, PaymentCaptureRequest request, string idempotencyKey, CancellationToken ct = default)
        => (await _httpClient.Post($"api/payments/authorizations/{Uri.EscapeDataString(authorizationId)}/capture").WithIdempotencyKey(idempotencyKey).WithJson(request).ToResultAsync(ct).ConfigureAwait(false)).ThrowOnError();

    /// <summary>
    /// Voids the authorized payment.
    /// </summary>
    public async Task VoidAsync(string authorizationId, string idempotencyKey, CancellationToken ct = default)
        => (await _httpClient.Post($"api/payments/authorizations/{Uri.EscapeDataString(authorizationId)}/void").WithIdempotencyKey(idempotencyKey).ToResultAsync(ct).ConfigureAwait(false)).ThrowOnError();
}
