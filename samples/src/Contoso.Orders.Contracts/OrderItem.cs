namespace Contoso.Orders.Contracts;

/// <summary>
/// Represents an order item; captured from the checked-out basket item.
/// </summary>
[Contract]
public partial class OrderItem : IIdentifier<string?>
{
    /// <summary>
    /// Gets or sets the identifier (the basket item identifier).
    /// </summary>
    [ReadOnly(true)]
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the product identifier.
    /// </summary>
    [ReadOnly(true)]
    [NonNullable]
    public string? ProductId { get; set; }

    /// <summary>
    /// Gets or sets the product SKU.
    /// </summary>
    [ReadOnly(true)]
    public string? Sku { get; set; }

    /// <summary>
    /// Gets or sets the product text.
    /// </summary>
    [ReadOnly(true)]
    public string? Text { get; set; }

    /// <summary>
    /// Gets or sets the quantity.
    /// </summary>
    [ReadOnly(true)]
    public decimal Quantity { get; set; }

    /// <summary>
    /// Gets or sets the unit of measure code (owned by the <c>Products</c> domain).
    /// </summary>
    [ReadOnly(true)]
    public string? UnitOfMeasureCode { get; set; }

    /// <summary>
    /// Gets or sets the unit price.
    /// </summary>
    [ReadOnly(true)]
    public decimal UnitPrice { get; set; }

    /// <summary>
    /// Gets or sets the total (quantity * unit price).
    /// </summary>
    [ReadOnly(true)]
    public decimal Total { get; set; }
}
