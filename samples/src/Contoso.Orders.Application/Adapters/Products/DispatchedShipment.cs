namespace Contoso.Orders.Application.Adapters.Products;

/// <summary>
/// Represents the <c>Products</c>-owned dispatched shipment (the successful <c>products.shipment.request</c> reply value); only the properties required by the order are declared.
/// </summary>
/// <param name="TrackingNumber">The shipment tracking number.</param>
public sealed record DispatchedShipment(string? TrackingNumber);
