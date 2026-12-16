namespace Contoso.Orders.Test.Api;

public partial class OrderMutateTests
{
    [Test]
    public void Order_Delete_NotFound()
    {
        Test.Http()
            .Run(HttpMethod.Delete, "/api/orders/404")
            .AssertNoContent();
    }

    [Test]
    public void Order_Delete_Success()
    {
        var order = CreateOrder("DEL-OK");

        Test.Http()
            .Run(HttpMethod.Get, $"/api/orders/{order.Id}")
            .AssertOK();

        Test.Http()
            .ExpectSqlServerOutboxEvents(e => e.AssertMetadata("contoso", "contoso.orders.order.deleted", order.Id!))
            .Run(HttpMethod.Delete, $"/api/orders/{order.Id}")
            .AssertNoContent();

        Test.Http()
            .Run(HttpMethod.Delete, $"/api/orders/{order.Id}")
            .AssertNoContent();

        Test.Http()
            .Run(HttpMethod.Get, $"/api/orders/{order.Id}")
            .AssertNotFound();
    }

    [Test]
    public void Order_Delete_NotPending()
    {
        var order = Submit(CreateOrder("DEL-NP"));

        Test.Http()
            .Run(HttpMethod.Delete, $"/api/orders/{order.Id}")
            .AssertBadRequest()
            .AssertProblemDetails(p => p.Title.Should().Be("Order cannot be deleted as it is no longer pending."));
    }
}
