namespace Contoso.E2E.Runner.Scenarios;

/// <summary>
/// Scenario: Warehouse shipment fulfilment; completes the Orders saga by dispatching (or occasionally cancelling) a pending Products shipment.
/// </summary>
/// <remarks>A shipment is requested by the Orders saga after a checked-out basket's payment is authorized; the saga then waits for the warehouse's deferred reply. Dispatching sends a succeeded reply (the payment is
/// captured and the order dispatched); cancelling (~10%) sends a failed reply (the payment is voided, stock returned and the order cancelled). Run the Shopping Basket Lifecycle to create pending shipments.
/// <para>Concurrent workers each claim a shipment before actioning it, so the same shipment is never dispatched/cancelled twice; an actioned shipment stays claimed as an earlier (stale) query may still list it.</para></remarks>
[Scenario("Orders-Fulfilment", "Warehouse Shipment Fulfilment", 3)]
public class WarehouseFulfilmentScenario : IScenario
{
    private static readonly ConcurrentDictionary<string, bool> _claimed = new();

    /// <inheritdoc/>
    public async Task RunAsync(ScenarioContext context)
    {
        // Step 1: Find the pending shipments (awaiting dispatch).
        var shipments = await context.StepAsync("Find pending shipments.", async () =>
        {
            var response = await context.TestContext.ProductsHttpClient.GetAsync($"/api/shipments?$filter={Uri.EscapeDataString($"status eq '{ShipmentStatus.Pending}'")}&$take=50");
            return await response.GetValueAsync<Shipment[]>();
        }, result => $"{result!.Length} pending shipment(s) found.");

        // Step 2: Claim a random unclaimed pending shipment (another worker may already be actioning the others).
        var shipment = shipments?.OrderBy(_ => Random.Shared.Next()).FirstOrDefault(s => s.Id is not null && _claimed.TryAdd(s.Id, true));
        if (shipment is null)
            return;

        var actioned = false;
        try
        {
            await ScenarioContext.RandomizedDelayAsync(context);

            // Step 3: Cancel ~10% (compensation path); otherwise, dispatch (happy path).
            if (Random.Shared.Next(10) == 5)
            {
                await context.StepAsync($"Cancel shipment '{shipment.Id}'.", async () =>
                {
                    var request = new ShipmentCancelRequest { Reason = "Unable to fulfil (E2E demo)." };
                    var response = await context.TestContext.ProductsHttpClient.PostAsJsonAsync($"/api/shipments/{shipment.Id}/cancel", request, JsonDefaults.SerializerOptions);
                    return await response.GetValueAsync<Shipment>();
                }, s => $"Shipment '{s!.Id}' cancelled; order will be cancelled and payment voided.");
            }
            else
            {
                await context.StepAsync($"Dispatch shipment '{shipment.Id}'.", async () =>
                {
                    var request = new ShipmentDispatchRequest { TrackingNumber = $"E2E-{Random.Shared.Next(100000, 999999)}" };
                    var response = await context.TestContext.ProductsHttpClient.PostAsJsonAsync($"/api/shipments/{shipment.Id}/dispatch", request, JsonDefaults.SerializerOptions);
                    return await response.GetValueAsync<Shipment>();
                }, s => $"Shipment '{s!.Id}' dispatched with tracking number '{s.TrackingNumber}'; payment will be captured.");
            }

            actioned = true;
        }
        finally
        {
            // Release a failed claim so the shipment can be retried by a later run.
            if (!actioned)
                _claimed.TryRemove(shipment.Id!, out _);
        }
    }
}
