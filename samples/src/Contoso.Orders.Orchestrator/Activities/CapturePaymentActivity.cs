namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Captures the payment for the dispatched order.
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>The gateway capture is idempotent per order.</remarks>
[DurableTask(nameof(CapturePaymentActivity))]
public sealed class CapturePaymentActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<string, object?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<object?> OnRunAsync(TaskActivityContext context, string input)
    {
        await _service.CapturePaymentAsync(input).ConfigureAwait(false);
        return null;
    }
}
