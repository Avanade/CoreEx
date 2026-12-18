namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Represents the <see cref="RequestDispatchActivity"/> input; this is a persisted (orchestration history) contract.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
/// <param name="RequestId">The request (command) identifier whose reply is awaited.</param>
public sealed record DispatchRequest(string OrderId, string RequestId);
