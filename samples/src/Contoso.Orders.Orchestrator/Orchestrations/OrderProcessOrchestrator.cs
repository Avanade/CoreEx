namespace Contoso.Orders.Orchestrator.Orchestrations;

/// <summary>
/// Orchestrates the processing of a submitted order through to its confirmation.
/// </summary>
/// <remarks>The instance identifier is the order identifier, so the orchestration is started at most once per order (see <see cref="OrderProcessAdapter"/>). The orchestration is a deterministic process manager: all
/// I/O is performed by the (thin, idempotent) activities, which delegate to the application services.</remarks>
[DurableTask(OrderProcessAdapter.OrchestratorName)]
public sealed class OrderProcessOrchestrator : CoreExTaskOrchestrator<OrderProcessRequest, string?>
{
    /// <inheritdoc/>
    protected override async Task<string?> OnRunAsync(TaskOrchestrationContext context, OrderProcessRequest input)
    {
        var status = await CallActivityAsync<string, string?>(context, nameof(ConfirmOrderActivity), input.OrderId, DurableRetry.DefaultOptions);

        Logger.LogInformation("Order {OrderId} processed with status {Status}.", input.OrderId, status);
        return status;
    }
}
