namespace Contoso.Test.Aspire;

public partial class E2ETest
{
    private readonly string _ordersApi = "orders-api";

    [Test]
    public void Orders_Submit_ConfirmedByOrchestration()
    {
        Test.Checkpoint("Create a new pending Order in the Orders domain.");

        var order = Test.Http<Contoso.Orders.Contracts.Order>(_ordersApi)
            .Run(HttpMethod.Post, "/api/orders", new Contoso.Orders.Contracts.Order
            {
                CustomerId = $"E2E-{Runtime.NewId()[..8]}",
                Items = [new() { Id = "OI-E2E-1", ProductId = "PROD-E2E-1", Quantity = 1, UnitPrice = 9.95m }]
            }, r => r.WithIdempotencyKey())
            .AssertCreated()
            .Value!;

        order.StatusCode.Should().Be("P");

        Test.Checkpoint("Submit the Order; this atomically writes the status change, the 'submitted' event and the self-addressed 'process' command to the outbox.");

        order = Test.Http<Contoso.Orders.Contracts.Order>(_ordersApi)
            .Run(HttpMethod.Post, $"/api/orders/{order.Id}/submit", r => r.WithIdempotencyKey())
            .AssertOK()
            .Value!;

        order.StatusCode.Should().Be("S");

        const int maxAttempts = 60;
        for (var attempt = 1; order.StatusCode != "C"; attempt++)
        {
            if (attempt > maxAttempts)
                Assert.Fail($"Order confirmation timed out after {maxAttempts} polls: OrderId='{order.Id}', StatusCode='{order.StatusCode}'. Expected path: Orders outbox -> Orders Relay -> contoso-orders command queue -> Orders Subscribe -> Durable Task Scheduler -> Orders Orchestrator (ConfirmOrderActivity).");

            Test.Delay(1000, $"Waiting for the Order to be confirmed by the orchestration; iteration {attempt} of {maxAttempts}.");
            order = Test.Http<Contoso.Orders.Contracts.Order>(_ordersApi)
                .Run(HttpMethod.Get, $"/api/orders/{order.Id}")
                .AssertOK()
                .Value!;
        }

        Test.Checkpoint("The Order was confirmed by the orchestration.");
    }
}
