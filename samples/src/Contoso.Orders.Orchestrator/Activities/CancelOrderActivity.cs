namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Cancels the order; voids the authorized payment and returns the stock (compensation).
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>The step is a no-op where the order is already cancelled; the payment void and stock return are idempotent.</remarks>
[DurableTask(nameof(CancelOrderActivity))]
public sealed class CancelOrderActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<OrderCancellation, object?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<object?> OnRunAsync(TaskActivityContext context, OrderCancellation input)
    {
        await _service.CancelAsync(input.OrderId, input.Reason).ConfigureAwait(false);
        return null;
    }
}
