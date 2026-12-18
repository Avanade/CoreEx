namespace Contoso.Orders.Application.Adapters.Shopping;

/// <summary>
/// Represents the <c>Shopping</c>-owned checked-out basket item.
/// </summary>
public class BasketItem
{
    /// <summary>
    /// Gets or sets the basket item identifier.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the product identifier.
    /// </summary>
    public string? ProductId { get; set; }

    /// <summary>
    /// Gets or sets the product SKU.
    /// </summary>
    public string? Sku { get; set; }

    /// <summary>
    /// Gets or sets the product text.
    /// </summary>
    public string? Text { get; set; }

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

    /// <summary>
    /// Gets or sets the unit price.
    /// </summary>
    public decimal UnitPrice { get; set; }

    /// <summary>
    /// Gets or sets the total.
    /// </summary>
    public decimal Total { get; set; }
}
