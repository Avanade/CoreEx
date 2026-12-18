namespace Contoso.Orders.Infrastructure.Adapters.Processing;

/// <summary>
/// Represents the order process saga input; this is a persisted (orchestration history) contract.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
/// <param name="DispatchOverdueAfter">The time to wait for the warehouse to dispatch (reply) before raising a <c>dispatchoverdue</c> event and continuing to wait; captured at start so that the orchestration remains deterministic.</param>
public sealed record OrderProcessRequest(string OrderId, TimeSpan DispatchOverdueAfter);
