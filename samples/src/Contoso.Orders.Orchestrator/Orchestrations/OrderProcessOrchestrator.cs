namespace Contoso.Orders.Orchestrator.Orchestrations;

/// <summary>
/// Orchestrates the fulfilment of a placed order (the order process saga): authorize the payment, request the warehouse ship the order (awaiting its deferred reply), then capture the payment; or compensate.
/// </summary>
/// <remarks>The instance identifier is the order identifier, so the orchestration is started at most once per order (see <see cref="OrderProcessAdapter"/>). The orchestration is a deterministic process manager: all
/// I/O is performed by the (thin, idempotent) activities, which delegate to the application services; each state change and its events commit atomically via the outbox.
/// <list type="number">
/// <item><description>Authorize the payment; where declined, the order is cancelled (and the stock returned) by the step itself and the saga ends.</description></item>
/// <item><description>Request the shipment from the <c>Products</c> warehouse (a command with <c>ReplyTo</c>); the warehouse defers its reply until it dispatches or cancels the shipment, which may take days.</description></item>
/// <item><description>Wait for the reply; each time the overdue interval elapses a <c>dispatchoverdue</c> event is raised and the wait continues (the same request, so a late reply is still received).</description></item>
/// <item><description>Where the warehouse cancelled (a failed reply), compensate: void the payment, return the stock and cancel the order.</description></item>
/// <item><description>Where dispatched, record the tracking number then capture the payment; a capture failure cannot un-ship the goods, so a <c>paymentcapturefailed</c> event is raised for manual intervention.</description></item>
/// </list>
/// A payment authorization that fails (other than a decline) after its retries fails the orchestration, leaving the order placed for operational intervention; it is not cancelled as the gateway outcome is unknown.</remarks>
[DurableTask(OrderProcessAdapter.OrchestratorName)]
public sealed class OrderProcessOrchestrator : CoreExTaskOrchestrator<OrderProcessRequest, string?>
{
    /// <inheritdoc/>
    protected override async Task<string?> OnRunAsync(TaskOrchestrationContext context, OrderProcessRequest input)
    {
        // Authorize the payment; where declined, the order is cancelled (and the stock returned) by the step itself and the saga ends.
        var status = await CallActivityAsync<string, string?>(context, nameof(AuthorizePaymentActivity), input.OrderId, DurableRetry.DefaultOptions);
        if (status != OrderStatus.Authorized)
        {
            Logger.LogInformation("Order {OrderId} payment was not authorized; status {Status}.", input.OrderId, status);
            return status;
        }

        // Request the warehouse ship the order (awaiting its deferred reply).
        var requestId = NewRequestId(context);
        await CallActivityAsync(context, nameof(RequestDispatchActivity), new DispatchRequest(input.OrderId, requestId), DurableRetry.DefaultOptions);

        // Wait for the warehouse to dispatch the order (or cancel it); each time the overdue interval elapses a <c>dispatchoverdue</c> event is raised and the wait continues (the same request, so a late reply is still received).
        DurableReply? reply;
        while ((reply = await WaitForReplyAsync(context, requestId, input.DispatchOverdueAfter)) is null)
        {
            Logger.LogWarning("Order {OrderId} has not been dispatched within {DispatchOverdueAfter}; continuing to wait.", input.OrderId, input.DispatchOverdueAfter);
            await CallActivityAsync(context, nameof(DispatchOverdueActivity), input.OrderId, DurableRetry.DefaultOptions);
        }

        if (!reply.IsSucceeded)
        {
            var problem = reply.GetProblemDetails();
            var reason = $"Shipment cancelled by the warehouse: {problem?.Detail ?? problem?.Title ?? reply.ErrorCode ?? "no reason provided"}";

            // The warehouse cancelled the shipment, so cancel the order (and return the stock).
            await CallActivityAsync(context, nameof(CancelOrderActivity), new OrderCancellation(input.OrderId, reason), DurableRetry.DefaultOptions);
            Logger.LogInformation("Order {OrderId} cancelled; {Reason}.", input.OrderId, reason);
            return OrderStatus.Cancelled;
        }

        // The order has been dispatched, so record the tracking number and capture the payment.
        await CallActivityAsync(context, nameof(CompleteDispatchActivity), new DispatchCompletion(input.OrderId, reply.GetValue<DispatchedShipment>()?.TrackingNumber), DurableRetry.DefaultOptions);

        try
        {
            // Capture the payment; where it fails, raise an event for operational intervention.
            await CallActivityAsync(context, nameof(CapturePaymentActivity), input.OrderId, DurableRetry.DefaultOptions);
        }
        catch (TaskFailedException ex)
        {
            // The payment capture failed, so raise an event for operational intervention.
            await CallActivityAsync(context, nameof(PaymentCaptureFailedActivity), new PaymentCaptureFailure(input.OrderId, ex.FailureDetails.ErrorMessage), DurableRetry.DefaultOptions);
        }

        // The order is now dispatched and the payment captured (or failed), so the saga ends.
        Logger.LogInformation("Order {OrderId} dispatched.", input.OrderId);
        return OrderStatus.Dispatched;
    }
}
