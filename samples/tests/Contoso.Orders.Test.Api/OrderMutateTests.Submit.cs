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

    [Test]
    public async Task Order_Submit_IdempotencyKey_ReplaysAfterConfirmation()
    {
        var order = CreateOrder("SUB-IK");
        var ik = Guid.NewGuid().ToString();

        var submitted = Test.Http<Contoso.Orders.Contracts.Order>()
            .ExpectSqlServerOutboxEvents()
            .Run(HttpMethod.Post, $"/api/orders/{order.Id}/submit", requestModifier: r => r.WithIdempotencyKey(ik))
            .AssertOK()
            .Value!;

        // Simulate the orchestration confirming the order before the client retries (e.g. the original response was lost).
        await using (var conn = new Microsoft.Data.SqlClient.SqlConnection(SqlConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("UPDATE [Orders].[Order] SET [StatusCode] = 'C' WHERE [OrderId] = @id", conn);
            cmd.Parameters.AddWithValue("@id", order.Id);
            (await cmd.ExecuteNonQueryAsync()).Should().Be(1);
        }

        // A retry with the original key replays the original successful response; there are no further events.
        Test.Http<Contoso.Orders.Contracts.Order>()
            .ExpectNoSqlServerOutboxEvents()
            .Run(HttpMethod.Post, $"/api/orders/{order.Id}/submit", requestModifier: r => r.WithIdempotencyKey(ik))
            .AssertOK()
            .AssertValue(submitted);

        // Without the key the confirmed order can no longer be submitted.
        Test.Http()
            .ExpectNoSqlServerOutboxEvents()
            .Run(HttpMethod.Post, $"/api/orders/{order.Id}/submit")
            .AssertBadRequest();
    }
}
