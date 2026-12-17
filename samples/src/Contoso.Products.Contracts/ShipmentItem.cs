namespace Contoso.Products.Contracts;

/// <summary>
/// Represents a shipment item (line) to be picked and dispatched.
/// </summary>
[Contract]
public partial class ShipmentItem
{
    /// <summary>
    /// Gets or sets the product identifier.
    /// </summary>
    [NonNullable]
    public string? ProductId { get; set; }

    /// <summary>
    /// Gets or sets the quantity.
    /// </summary>
    public decimal Quantity { get; set; }

    /// <summary>
    /// Gets or sets the unit-of-measure code.
    /// </summary>
    [ReferenceData<UnitOfMeasure>]
    [NonNullable]
    public partial string? UnitOfMeasureCode { get; set; }
}
