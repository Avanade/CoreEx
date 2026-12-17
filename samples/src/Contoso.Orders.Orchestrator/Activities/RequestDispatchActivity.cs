namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Requests the warehouse ship the order; the command is published via the outbox and its reply is awaited by the orchestration.
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>A re-executed step sends a duplicate request with the same identifier, which the warehouse tolerates.</remarks>
[DurableTask(nameof(RequestDispatchActivity))]
public sealed class RequestDispatchActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<DispatchRequest, object?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<object?> OnRunAsync(TaskActivityContext context, DispatchRequest input)
    {
        await _service.RequestDispatchAsync(input.OrderId, input.RequestId).ConfigureAwait(false);
        return null;
    }
}
