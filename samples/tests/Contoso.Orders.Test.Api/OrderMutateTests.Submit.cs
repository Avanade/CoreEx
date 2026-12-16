namespace Contoso.Orders.Test.Api;

public partial class OrderMutateTests
{
    [Test]
    public void Order_Submit_NotFound()
    {
        Test.Http()
            .Run(HttpMethod.Post, "/api/orders/404/submit")
            .AssertNotFound();
    }

    [Test]
    public void Order_Submit_Success()
    {
        var order = CreateOrder("SUB-OK");

        // The status change, the 'submitted' event and the self-addressed 'process' command (which starts the orchestration) are committed atomically via the outbox.
        var submitted = Test.Http<Contoso.Orders.Contracts.Order>()
            .ExpectETag(order.ETag)
            .ExpectChangeLogUpdated()
            .ExpectSqlServerOutboxEvents(e => e
                .AssertWithValue("contoso", "contoso.orders.order.submitted.v1")
                .AssertMetadata("contoso-orders", "contoso.orders.order.process", order.Id))
            .Run(HttpMethod.Post, $"/api/orders/{order.Id}/submit")
            .AssertOK()
            .Value!;

        submitted.StatusCode.Should().Be("S");

        // A repeated submit is idempotent; there are no further changes or events.
        Test.Http<Contoso.Orders.Contracts.Order>()
            .ExpectNoSqlServerOutboxEvents()
            .Run(HttpMethod.Post, $"/api/orders/{order.Id}/submit")
            .AssertOK()
            .AssertValue(submitted);
    }
}
