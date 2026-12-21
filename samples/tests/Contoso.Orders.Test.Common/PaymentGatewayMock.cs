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

        return client.ScenarioAsync($"payment-{authorizationId}", s =>
        {
            s.Request(HttpMethod.Post, "api/payments/authorizations").WithJsonBodyPartial(new { reference = orderId })
                .From(HttpMockState.Initial, Authorized).To(Authorized).Respond.WithJson(new { id = authorizationId, status = "approved" });

            s.Request(HttpMethod.Post, $"{path}/capture").WithAnyBody().From(Authorized, Captured).To(Captured).Respond.With();

            s.Request(HttpMethod.Post, $"{path}/void").WithNoBody().From(Authorized, Voided).To(Voided).Respond.With();

            foreach (var state in new[] { Authorized, Captured, Voided })
                s.Request(HttpMethod.Get, path).In(state).Respond.WithJson(new { id = authorizationId, status = state });
        });
    }
}
