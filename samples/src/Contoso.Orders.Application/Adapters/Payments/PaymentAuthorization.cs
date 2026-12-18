namespace Contoso.Orders.Application.Adapters.Payments;

/// <summary>
/// Represents the payment authorization outcome.
/// </summary>
/// <param name="IsApproved">Indicates whether the payment was approved.</param>
/// <param name="AuthorizationId">The gateway authorization identifier where approved.</param>
/// <param name="DeclineReason">The decline reason where not approved.</param>
public sealed record PaymentAuthorization(bool IsApproved, string? AuthorizationId, string? DeclineReason);
