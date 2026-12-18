namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Raises the dispatch overdue event; the orchestration continues to wait for the warehouse reply.
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>Each overdue interval raises a further event; consumers (for example, customer service) should tolerate repeats.</remarks>
[DurableTask(nameof(DispatchOverdueActivity))]
public sealed class DispatchOverdueActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<string, object?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<object?> OnRunAsync(TaskActivityContext context, string input)
    {
        await _service.DispatchOverdueAsync(input).ConfigureAwait(false);
        return null;
    }
}
