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
    /// <remarks>Serialized as '<c>unitOfMeasure</c>' to match the wire contract; CoreEx serializes a reference-data code property without its '<c>Code</c>' suffix.</remarks>
    [JsonPropertyName("unitOfMeasure")]
    public string? UnitOfMeasureCode { get; set; }
}
