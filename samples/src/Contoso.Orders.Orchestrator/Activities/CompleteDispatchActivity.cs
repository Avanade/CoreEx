namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Completes the order dispatch with the shipment tracking number.
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>The step is a no-op where the order is already dispatched.</remarks>
[DurableTask(nameof(CompleteDispatchActivity))]
public sealed class CompleteDispatchActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<DispatchCompletion, object?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<object?> OnRunAsync(TaskActivityContext context, DispatchCompletion input)
    {
        await _service.CompleteDispatchAsync(input.OrderId, input.TrackingNumber).ConfigureAwait(false);
        return null;
    }
}
