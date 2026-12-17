namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Raises the payment capture failed event for the dispatched order (manual intervention is required).
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>Publishing the event is idempotent for consumers that deduplicate by order.</remarks>
[DurableTask(nameof(PaymentCaptureFailedActivity))]
public sealed class PaymentCaptureFailedActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<PaymentCaptureFailure, object?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override async Task<object?> OnRunAsync(TaskActivityContext context, PaymentCaptureFailure input)
    {
        await _service.PaymentCaptureFailedAsync(input.OrderId, input.Reason).ConfigureAwait(false);
        return null;
    }
}
