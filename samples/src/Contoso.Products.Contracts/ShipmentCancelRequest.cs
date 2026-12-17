namespace Contoso.Products.Contracts;

/// <summary>
/// Represents the warehouse request to cancel a pending shipment that cannot be fulfilled.
/// </summary>
[Contract]
public partial class ShipmentCancelRequest
{
    /// <summary>
    /// Gets or sets the reason the shipment cannot be fulfilled; returned to the requester.
    /// </summary>
    [NonNullable]
    public string? Reason { get; set; }
}
