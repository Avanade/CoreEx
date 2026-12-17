namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Represents the <see cref="CompleteDispatchActivity"/> input; this is a persisted (orchestration history) contract.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
/// <param name="TrackingNumber">The shipment tracking number.</param>
public sealed record DispatchCompletion(string OrderId, string? TrackingNumber);
