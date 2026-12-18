namespace Contoso.Orders.Orchestrator;

/// <summary>
/// Provides the order Durable Task orchestrator and activity registrations; shared by the host and its tests.
/// </summary>
public static class OrderTasks
{
    /// <summary>
    /// Registers the order orchestrators and activities.
    /// </summary>
    /// <param name="registry">The <see cref="DurableTaskRegistry"/>.</param>
    public static void Register(DurableTaskRegistry registry)
    {
        registry.ThrowIfNull();
        registry.AddOrchestrator<OrderProcessOrchestrator>();
        registry.AddActivity<AuthorizePaymentActivity>();
        registry.AddActivity<RequestDispatchActivity>();
        registry.AddActivity<DispatchOverdueActivity>();
        registry.AddActivity<CompleteDispatchActivity>();
        registry.AddActivity<CapturePaymentActivity>();
        registry.AddActivity<PaymentCaptureFailedActivity>();
        registry.AddActivity<CancelOrderActivity>();
    }
}
