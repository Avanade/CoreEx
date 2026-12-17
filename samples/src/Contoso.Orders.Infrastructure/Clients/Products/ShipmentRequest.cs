namespace Contoso.Orders.Infrastructure.Clients.Products;

/// <summary>
/// Represents the <c>Products</c>-owned <c>contoso.products.shipment.request.v1</c> command payload (wire contract).
/// </summary>
public class ShipmentRequest
{
    /// <summary>
    /// Gets or sets the shipment identifier (the order identifier).
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the shipping address (the JSON shape is compatible with <see cref="Contracts.Address"/>).
    /// </summary>
    public Contracts.Address? ShippingAddress { get; set; }

    /// <summary>
    /// Gets or sets the items to ship.
    /// </summary>
    public List<ShipmentRequestItem>? Items { get; set; }
}
