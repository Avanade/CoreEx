namespace Contoso.Orders.Infrastructure.Adapters.Processing;

/// <summary>
/// Provides the <see cref="IOrderProcessAdapter"/> using the Durable Task orchestration hosted by <c>Contoso.Orders.Orchestrator</c>.
/// </summary>
/// <param name="client">The <see cref="DurableTaskClient"/>.</param>
[ScopedService<IOrderProcessAdapter>]
public class OrderProcessAdapter(DurableTaskClient client) : IOrderProcessAdapter
{
    /// <summary>
    /// Gets the order processing orchestrator name.
    /// </summary>
    public const string OrchestratorName = "OrderProcessOrchestrator";

    private readonly DurableTaskClient _client = client.ThrowIfNull();

    /// <inheritdoc/>
    public Task<bool> StartAsync(string orderId, CancellationToken ct = default)
        => _client.StartIfAbsentAsync(OrchestratorName, orderId.ThrowIfNullOrEmpty(), new OrderProcessRequest(orderId), cancellationToken: ct);
}
