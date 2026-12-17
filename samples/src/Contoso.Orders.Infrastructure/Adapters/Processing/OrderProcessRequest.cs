namespace Contoso.Orders.Infrastructure.Adapters.Processing;

/// <summary>
/// Represents the order processing orchestration input; this is a persisted (orchestration history) contract.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
public sealed record OrderProcessRequest(string OrderId);
