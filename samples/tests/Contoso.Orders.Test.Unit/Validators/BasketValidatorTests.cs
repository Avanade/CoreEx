namespace Contoso.Orders.Test.Unit.Validators;

public class BasketValidatorTests : WithGenericTester<EntryPoint>
{
    [Test]
    public void Empty_Required() => Test.Scoped(test =>
    {
        new BasketValidator().AssertErrors(new Basket(),
            ("id", "Identifier is required."),
            ("customerId", "Customer is required."),
            ("items", "Items is required."),
            ("pricing", "Pricing is required."),
            ("shippingAddress", "Shipping address is required."));
    });

    [Test]
    public void Invalid_ItemAndAddress() => Test.Scoped(test =>
    {
        var basket = CreateBasket();
        basket.Items![0].ProductId = null;
        basket.Items[0].Quantity = 0;
        basket.ShippingAddress!.City = null;

        new BasketValidator().AssertErrors(basket,
            ("items[0].productId", "Product is required."),
            ("items[0].quantity", "Quantity must be greater than '0'."),
            ("shippingAddress.city", "City is required."));
    });

    [Test]
    public void Empty_Items() => Test.Scoped(test =>
    {
        var basket = CreateBasket();
        basket.Items = [];
        new BasketValidator().AssertErrors(basket, ("items", "Items is required."));
    });

    [Test]
    public void Success() => Test.Scoped(test => new BasketValidator().AssertSuccess(CreateBasket()));

    /// <summary>
    /// Creates a valid checked-out <see cref="Basket"/>.
    /// </summary>
    private static Basket CreateBasket() => new()
    {
        Id = "BSK-1001",
        CustomerId = "CUST-1001",
        Items = [new BasketItem { Id = "BSK-1001-1", ProductId = "PROD-19", Sku = "SHIMANO-XT-M8100-RD", Quantity = 1, UnitOfMeasureCode = "EA", UnitPrice = 129, Total = 129 }],
        Pricing = new BasketPricing { Total = 129 },
        ShippingAddress = new Address { Street1 = "1 Dispatch Way", City = "Sydney", State = "NSW", PostCode = "2000" }
    };
}