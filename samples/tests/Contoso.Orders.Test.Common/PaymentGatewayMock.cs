namespace Contoso.Orders.Test.Common;

/// <summary>
/// Provides the stateful payment gateway mock shared by the in-memory (<c>MockHttpClient</c>) and Aspire (WireMock.Net) test tiers.
/// </summary>
public static class PaymentGatewayMock
{
    /// <summary>
    /// The authorized state.
    /// </summary>
    public const string Authorized = "authorized";

    /// <summary>
    /// The captured state.
    /// </summary>
    public const string Captured = "captured";

    /// <summary>
    /// The voided state.
    /// </summary>
    public const string Voided = "voided";

    /// <summary>
    /// Mocks the payment authorization lifecycle for an order as a stateful scenario: initial → authorized → captured or voided.
    /// </summary>
    /// <param name="client">The <see cref="IHttpMockClient"/> for the payment gateway.</param>
    /// <param name="orderId">The order identifier (the authorization's merchant reference).</param>
    /// <param name="authorizationId">The authorization identifier returned by the gateway.</param>
    /// <returns>The <see cref="IHttpMockScenario"/> used to observe and wait for lifecycle state.</returns>
    /// <remarks>Replays from the target state are accepted, as broker and activity delivery are at-least-once. Status reads respond in each state without changing it.</remarks>
    public static Task<IHttpMockScenario> MockPaymentLifecycleAsync(this IHttpMockClient client, string orderId, string authorizationId)
    {
        var path = $"api/payments/authorizations/{authorizationId}";

        // One scenario per authorization, so concurrent tests cannot share lifecycle state.
        return client.ScenarioAsync($"payment-{authorizationId}", s =>
        {
            // Authorize: Initial → authorized, approving with the given authorization id. Matching on the order reference ties the request to this order;
            // the authorized source state accepts an at-least-once replay without a second authorization.
            s.Request(HttpMethod.Post, "api/payments/authorizations").WithJsonBodyPartial(new { reference = orderId })
                .From(HttpMockState.Initial, Authorized).To(Authorized).Respond.WithJson(new { id = authorizationId, status = "approved" });

            // Capture: authorized → captured, replay accepted. Not valid before authorization, so an out-of-order capture is unmatched.
            s.Request(HttpMethod.Post, $"{path}/capture").WithAnyBody().From(Authorized, Captured).To(Captured).Respond.With();

            // Void: authorized → voided, replay accepted. Not valid after capture, so voiding a captured payment is unmatched.
            s.Request(HttpMethod.Post, $"{path}/void").WithNoBody().From(Authorized, Voided).To(Voided).Respond.With();

            // Status read in each state: reports the current status without changing it (no To(...)).
            foreach (var state in new[] { Authorized, Captured, Voided })
                s.Request(HttpMethod.Get, path).In(state).Respond.WithJson(new { id = authorizationId, status = state });
        });
    }
}
