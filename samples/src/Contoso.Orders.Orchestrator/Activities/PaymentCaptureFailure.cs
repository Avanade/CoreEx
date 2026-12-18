namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Represents the <see cref="PaymentCaptureFailedActivity"/> input; this is a persisted (orchestration history) contract.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
/// <param name="Reason">The failure reason.</param>
public sealed record PaymentCaptureFailure(string OrderId, string? Reason);
