namespace Contoso.Orders.Test.Api;

public partial class OtherTests
{
    [Test]
    public void RefData_OrderStatuses()
    {
        var statuses = Test.Http<OrderStatus[]>()
            .Run(HttpMethod.Get, "/api/refdata/order-statuses")
            .AssertOK()
            .RequiredValue;

        statuses.Select(s => (s.Code, s.Text)).Should().BeEquivalentTo([("A", "Authorized"), ("D", "Dispatched"), ("P", "Placed"), ("X", "Cancelled")]);
    }
}
