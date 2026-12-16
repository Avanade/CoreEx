namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Confirms the order; returns the resulting order status code.
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderService"/>.</param>
/// <remarks>Confirmation is idempotent, so a retried or re-executed activity is safe.</remarks>
[DurableTask(nameof(ConfirmOrderActivity))]
public sealed class ConfirmOrderActivity(ExecutionContext executionContext, IOrderService service) : CoreExTaskActivity<string, string?>(executionContext)
{
    private readonly IOrderService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<string?> OnRunAsync(TaskActivityContext context, string input)
    {
        var order = await _service.ConfirmAsync(input).ConfigureAwait(false);
        return order.StatusCode;
    }
}
