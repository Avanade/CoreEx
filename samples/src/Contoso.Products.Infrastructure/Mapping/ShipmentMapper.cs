namespace Contoso.Products.Infrastructure.Mapping;

public class ShipmentMapper : BiDirectionMapper<Contracts.Shipment, Persistence.Shipment, ShipmentMapper>
{
    protected override Persistence.Shipment OnMap(Contracts.Shipment source) => new()
    {
        Id = source.Id!,
        ShipmentStatusCode = source.StatusCode!,
        ShippingAddress = source.ShippingAddress,
        Items = source.Items,
        TrackingNumber = source.TrackingNumber,
        CancelReason = source.CancelReason
    };

    protected override Contracts.Shipment OnMap(Persistence.Shipment source) => new()
    {
        Id = source.Id,
        StatusCode = source.ShipmentStatusCode,
        ShippingAddress = source.ShippingAddress,
        Items = source.Items,
        TrackingNumber = source.TrackingNumber,
        CancelReason = source.CancelReason
    };
}
