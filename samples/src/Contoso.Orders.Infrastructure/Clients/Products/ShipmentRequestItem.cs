namespace Contoso.Orders.Infrastructure.Clients.Products;

/// <summary>
/// Represents the <c>Products</c>-owned shipment request item (wire contract).
/// </summary>
public class ShipmentRequestItem
{
    /// <summary>
    /// Gets or sets the product identifier.
    /// </summary>
    public string? ProductId { get; set; }

    /// <summary>
    /// Gets or sets the quantity.
    /// </summary>
    public decimal Quantity { get; set; }

    /// <summary>
    /// Gets or sets the unit of measure code.
    /// </summary>
    public string? UnitOfMeasureCode { get; set; }
}
