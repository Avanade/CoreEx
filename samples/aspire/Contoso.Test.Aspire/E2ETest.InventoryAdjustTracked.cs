namespace Contoso.Test.Aspire;

public partial class E2ETest
{
    [Test]
    public async Task InventoryAdjustTracked_Api_Outbox_Relay_Subscribe_CompletesOperation()
    {
        Test.Checkpoint("Create and activate a dedicated Product so the inventory assertions are isolated from other tests.");
        var product = Test.Http<Product>(_productsApi)
            .Run(HttpMethod.Post, "/api/products", new Product { Sku = $"TRK-{Runtime.NewId()[..8]}", Text = "Tracked adjustment", Price = 10m, SubCategoryCode = "XC", UnitOfMeasureCode = "EA" }, r => r.WithIdempotencyKey())
            .AssertCreated().Value ?? throw new InvalidOperationException("The Products API returned no product.");

        var productId = product.Id ?? throw new InvalidOperationException("The created product has no identifier.");
        Test.Http(_productsApi).Run(HttpMethod.Post, $"/api/products/{productId}/activate").AssertOK();

        Test.Checkpoint("Polling: POST the tracked adjustment; expect 202 + Operation-Location, then poll the operation until the Products Subscribe host completes it.");
        var request = CreateTrackedRequest(productId, 3);
        var idempotencyKey = Runtime.NewId();
        var accepted = Test.Http(_productsApi)
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", request, r => r.WithIdempotencyKey(idempotencyKey))
            .AssertAccepted();

        var location = accepted.Response.GetOperationLocation()?.ToString() ?? throw new InvalidOperationException("The tracked POST returned no Operation-Location.");
        location.Should().Contain("/operations/");

        await WaitForOperationStatusAsync(location, "succeeded").ConfigureAwait(false);

        Test.Checkpoint("The /result endpoint returns the movements created by the subscriber.");
        var result = await Test.Http(_productsApi).Run(HttpMethod.Get, $"{location}/result").AssertOK().Response.Content.ReadAsStringAsync().ConfigureAwait(false);
        AssertSingleMovement(result, request.Id!, productId, 3m);

        Test.Checkpoint("Idempotency replay: the same Idempotency-Key replays the original 202 and Operation-Location without republishing.");
        var replay = Test.Http(_productsApi)
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", request, r => r.WithIdempotencyKey(idempotencyKey))
            .AssertAccepted();

        replay.Response.GetOperationLocation()?.ToString().Should().Be(location);

        Test.Checkpoint("Operation key: a new Idempotency-Key with the same request id reconciles to the existing operation.");
        var reconciled = Test.Http(_productsApi)
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", request, r => r.WithIdempotencyKey(Runtime.NewId()))
            .AssertAccepted();

        reconciled.Response.GetOperationLocation()?.ToString().Should().Be(location);

        Test.Checkpoint("The adjustment was applied exactly once for the request id.");
        Test.Http<Movement[]>(_productsApi)
            .Run(HttpMethod.Get, "/api/inventory/movements", r => r.WithQuery($"referenceid eq '{request.Id}'"))
            .AssertOK()
            .Value.Should().ContainSingle().Which.Quantity.Should().Be(3m);

        Test.Checkpoint("Prefer wait: POST a second adjustment with 'Prefer: wait=10'; completion within the window returns the inline result (200 + Preference-Applied), otherwise the ordinary 202 without it.");
        var waitRequest = CreateTrackedRequest(productId, 2);
        var waited = Test.Http(_productsApi)
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", waitRequest, r => r.WithIdempotencyKey().WithPreferWait(TimeSpan.FromSeconds(10)));

        var waitLocation = waited.Response.GetOperationLocation()?.ToString() ?? throw new InvalidOperationException("The tracked POST returned no Operation-Location.");
        string waitResult;
        if (waited.Response.StatusCode == HttpStatusCode.OK)
        {
            waited.Response.IsPreferenceApplied("wait").Should().BeTrue();
            waitResult = await waited.Response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }
        else
        {
            // Relay/broker latency exceeded the wait window; 'Preference-Applied' may still be present as the wait was honoured.
            waited.Response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            await WaitForOperationStatusAsync(waitLocation, "succeeded").ConfigureAwait(false);
            waitResult = await Test.Http(_productsApi).Run(HttpMethod.Get, $"{waitLocation}/result").AssertOK().Response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        Test.Checkpoint($"Prefer wait outcome: {(int)waited.Response.StatusCode}.");
        AssertSingleMovement(waitResult, waitRequest.Id!, productId, 2m);

        Test.Checkpoint("Cancel after completion: 409 'operation-already-terminal'; the operation remains succeeded.");
        var cancel = await Test.Http(_productsApi).Run(HttpMethod.Post, $"{location}/cancel").AssertConflict().Response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using (var problem = JsonDocument.Parse(cancel))
            problem.RootElement.GetProperty("errorCode").GetString().Should().Be("operation-already-terminal");

        await WaitForOperationStatusAsync(location, "succeeded", 1).ConfigureAwait(false);
    }

    private static MovementRequest CreateTrackedRequest(string productId, decimal quantity) => new()
    {
        Id = Runtime.NewGuid().ToString(),
        Products = new() { { productId, new MovementRequestProduct { Quantity = quantity, UnitOfMeasureCode = "EA" } } }
    };

    private static void AssertSingleMovement(string json, string referenceId, string productId, decimal quantity)
    {
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        doc.RootElement.GetArrayLength().Should().Be(1);
        var movement = doc.RootElement[0];
        movement.GetProperty("referenceId").GetString().Should().Be(referenceId);
        movement.GetProperty("productId").GetString().Should().Be(productId);
        movement.GetProperty("quantity").GetDecimal().Should().Be(quantity);
    }

    private async Task WaitForOperationStatusAsync(string location, string expected, int maxAttempts = 60)
    {
        string? status = null;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var content = await Test.Http(_productsApi).Run(HttpMethod.Get, location).AssertOK().Response.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(content);
            status = doc.RootElement.GetProperty("status").GetString();
            if (status == expected)
                return;

            if (status is "failed" or "canceled" or "expired")
                Assert.Fail($"Operation '{location}' reached terminal status '{status}' rather than '{expected}': {content}");

            if (attempt < maxAttempts)
                Test.Delay(1000, $"Waiting for operation '{location}' to be '{expected}' (currently '{status}'); iteration {attempt} of {maxAttempts}.");
        }

        Assert.Fail($"Operation '{location}' did not reach '{expected}' after {maxAttempts} polls (last '{status}'). Expected path: Products outbox -> Products Relay -> contoso-products command queue -> Products Subscribe (DatabaseOperationSubscriberBehavior).");
    }
}
