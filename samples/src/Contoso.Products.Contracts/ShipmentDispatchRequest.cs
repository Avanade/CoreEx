namespace Contoso.Products.Contracts;

/// <summary>
/// Represents the warehouse request to dispatch a pending shipment.
/// </summary>
[Contract]
public partial class ShipmentDispatchRequest
{
    /// <summary>
    /// Gets or sets the carrier tracking number.
    /// </summary>
    [NonNullable]
    public string? TrackingNumber { get; set; }
}
