namespace Contoso.Orders.Orchestrator.Activities;

/// <summary>
/// Authorizes the order payment; returns the resulting order status code (authorized, or cancelled where declined).
/// </summary>
/// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
/// <param name="service">The <see cref="IOrderFulfilmentService"/>.</param>
/// <remarks>The gateway authorization is idempotent per order, and the step is a no-op where the order has already progressed.</remarks>
[DurableTask(nameof(AuthorizePaymentActivity))]
public sealed class AuthorizePaymentActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<string, string?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected override Task<string?> OnRunAsync(TaskActivityContext context, string input) => _service.AuthorizePaymentAsync(input);
}
