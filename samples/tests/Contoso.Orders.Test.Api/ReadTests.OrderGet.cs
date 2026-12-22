namespace Contoso.Orders.Test.Api;

public partial class ReadTests
{
    [Test]
    public void Order_Get_NotFound()
    {
        Test.Http()
            .Run(HttpMethod.Get, "/api/orders/404")
            .AssertNotFound();
    }

    [Test]
    public void Order_Get_Found()
    {
        var order = Test.Http<Contoso.Orders.Contracts.Order>()
            .Run(HttpMethod.Get, "/api/orders/ORD-1001")
            .AssertOK()
            .RequiredValue;

        order.Id.Should().Be("ORD-1001");
        order.CustomerId.Should().Be("CUST-1001");
        order.StatusCode.Should().Be(OrderStatus.Placed);
        order.Total.Should().Be(298m);
        order.ShippingAddress.Should().BeEquivalentTo(new Address { Street1 = "1 Dispatch Way", City = "Sydney", State = "NSW", PostCode = "2000" });
        order.ETag.Should().NotBeNullOrEmpty();
        order.Items.Should().HaveCount(2);
        order.Items.Should().ContainEquivalentOf(new OrderItem { Id = "ORD-1001-1", ProductId = "PROD-19", Sku = "SHIMANO-XT-M8100-RD", Text = "Shimano Deore XT M8100 Rear Derailleur", Quantity = 2, UnitOfMeasureCode = "EA", UnitPrice = 129, Total = 258 });
    }

    [Test]
    public void Order_Get_Not_Modified()
    {
        var r = Test.Http()
            .Run(HttpMethod.Get, "/api/orders/ORD-1001")
            .AssertOK()
            .Response;

        r.Headers.ETag.Should().NotBeNull();

        Test.Http()
            .Run(HttpMethod.Get, "/api/orders/ORD-1001", requestModifier: rm => rm.WithIfNoneMatch(r.Headers.ETag!.Tag))
            .AssertNotModified();
    }

    [Test]
    public void Order_Query_ByStatus()
    {
        var orders = Test.Http<OrderLite[]>()
            .Run(HttpMethod.Get, "/api/orders?$filter=status eq 'D'")
            .AssertOK()
            .RequiredValue;

        orders.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = "ORD-3001", CustomerId = "CUST-3001", StatusCode = OrderStatus.Dispatched, Total = 99m, TrackingNumber = "TRK-3001" });
    }

    [Test]
    public void Order_Mutation_NotSupported()
    {
        // Orders are placed from a checked-out basket (event) and fulfilled by the order process saga; the API is read-only.
        Test.Http()
            .Run(HttpMethod.Post, "/api/orders", new { customerId = "CUST-1001" })
            .Assert(HttpStatusCode.MethodNotAllowed);
    }
}
