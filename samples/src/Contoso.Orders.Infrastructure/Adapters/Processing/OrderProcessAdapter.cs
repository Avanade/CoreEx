namespace Contoso.Orders.Infrastructure.Adapters.Processing;

/// <summary>
/// Provides the <see cref="IOrderProcessAdapter"/> using the Durable Task orchestration hosted by <c>Contoso.Orders.Orchestrator</c>.
/// </summary>
/// <param name="client">The <see cref="DurableTaskClient"/>.</param>
/// <param name="configuration">The <see cref="IConfiguration"/>.</param>
[ScopedService<IOrderProcessAdapter>]
public class OrderProcessAdapter(DurableTaskClient client, IConfiguration configuration) : IOrderProcessAdapter
{
    /// <summary>
    /// Gets the order process orchestrator name.
    /// </summary>
    public const string OrchestratorName = "OrderProcessOrchestrator";

    /// <summary>
    /// Gets the default dispatch overdue time (see <see cref="OrderProcessRequest.DispatchOverdueAfter"/>); overridable via the '<c>Orders:DispatchOverdueAfter</c>' configuration setting.
    /// </summary>
    public static readonly TimeSpan DefaultDispatchOverdueAfter = TimeSpan.FromDays(2);

    private readonly DurableTaskClient _client = client.ThrowIfNull();
    private readonly IConfiguration _configuration = configuration.ThrowIfNull();

    /// <inheritdoc/>
    public Task<bool> StartAsync(string orderId, CancellationToken ct = default)
        => _client.StartIfAbsentAsync(OrchestratorName, orderId.ThrowIfNullOrEmpty(), new OrderProcessRequest(orderId, _configuration.GetValue<TimeSpan?>("Orders:DispatchOverdueAfter") ?? DefaultDispatchOverdueAfter), cancellationToken: ct);
}
