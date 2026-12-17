namespace Contoso.Orders.Application.Validators;

/// <summary>
/// Validates the checked-out <see cref="Basket"/> before the order is placed.
/// </summary>
public class BasketValidator : Validator<Basket, BasketValidator>
{
    private static readonly Validator<BasketItem> _itemValidator = Validator.Create<BasketItem>()
        .HasProperty(x => x.Id, p => p.Mandatory().MaximumLength(50))
        .HasProperty(x => x.ProductId, p => p.Mandatory().MaximumLength(100))
        .HasProperty(x => x.Sku, p => p.MaximumLength(50))
        .HasProperty(x => x.Text, p => p.MaximumLength(250))
        .HasProperty(x => x.Quantity, p => p.GreaterThan(0m).PrecisionScale(null, 4))
        .HasProperty(x => x.UnitOfMeasureCode, p => p.Mandatory().MaximumLength(50))
        .HasProperty(x => x.UnitPrice, p => p.GreaterThanOrEqualTo(0m).PrecisionScale(null, 4));

    private static readonly Validator<Address> _addressValidator = Validator.Create<Address>()
        .HasProperty(x => x.Street1, p => p.Mandatory())
        .HasProperty(x => x.City, p => p.Mandatory())
        .HasProperty(x => x.PostCode, p => p.Mandatory())
        .HasProperty(x => x.State, p => p.Mandatory());

    /// <summary>
    /// Initializes a new instance of the <see cref="BasketValidator"/> class.
    /// </summary>
    public BasketValidator()
    {
        Property(b => b.Id).Mandatory().MaximumLength(50);
        Property(b => b.CustomerId).Mandatory().MaximumLength(100);
        Property(b => b.Items).Mandatory().Collection(with => with.WithItemValidator(_itemValidator));
        Property(b => b.Pricing).Mandatory();
        Property(b => b.ShippingAddress).Mandatory().Entity(_addressValidator);
    }
}
