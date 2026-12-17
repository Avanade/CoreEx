namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Represents the <see cref="CancelOrderActivity"/> input; this is a persisted (orchestration history) contract.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
/// <param name="Reason">The cancellation reason.</param>
public sealed record OrderCancellation(string OrderId, string Reason);
