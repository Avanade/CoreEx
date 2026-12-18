namespace Contoso.Products.Application.Validators;

public class ShipmentRequestValidator : Validator<ShipmentRequest, ShipmentRequestValidator>
{
    private static readonly Validator<ShipmentAddress> _addressValidator = Validator.Create<ShipmentAddress>()
        .HasProperty(x => x.Street1, p => p.Mandatory().MaximumLength(100))
        .HasProperty(x => x.Street2, p => p.MaximumLength(100))
        .HasProperty(x => x.City, p => p.Mandatory().MaximumLength(100))
        .HasProperty(x => x.PostCode, p => p.Mandatory().MaximumLength(20))
        .HasProperty(x => x.State, p => p.MaximumLength(50));

    private static readonly Validator<ShipmentItem> _itemValidator = Validator.Create<ShipmentItem>()
        .HasProperty(x => x.ProductId, p => p.Mandatory().MaximumLength(50))
        .HasProperty(x => x.Quantity, p => p.GreaterThan(0m))
        .HasProperty(x => x.UnitOfMeasure, p => p.Mandatory().IsValid());

    public ShipmentRequestValidator()
    {
        Property(x => x.Id).Mandatory().MaximumLength(50);
        Property(x => x.ShippingAddress).Mandatory().Entity(_addressValidator);
        Property(x => x.Items).Mandatory().Collection(1, null, c => c.WithItemValidator(_itemValidator));
    }
}
