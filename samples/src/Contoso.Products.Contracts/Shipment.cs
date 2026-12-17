namespace Contoso.Products.Contracts;

/// <summary>
/// Represents a warehouse shipment: the fulfilment of a checked-out basket (order) that is pending dispatch, dispatched, or cancelled.
/// </summary>
[Contract]
public partial class Shipment : IIdentifier<string?>, IETag, IChangeLog
{
    /// <summary>
    /// Gets or sets the shipment identifier; the order identifier, which is also the originating basket (stock-reservation reference) identifier.
    /// </summary>
    [ReadOnly(true)]
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the status code.
    /// </summary>
    [ReferenceData<ShipmentStatus>]
    [ReadOnly(true)]
    public partial string? StatusCode { get; set; }

    /// <summary>
    /// Gets or sets the delivery address.
    /// </summary>
    [ReadOnly(true)]
    public ShipmentAddress? ShippingAddress { get; set; }

    /// <summary>
    /// Gets or sets the items to be dispatched.
    /// </summary>
    [ReadOnly(true)]
    public List<ShipmentItem>? Items { get; set; }

    /// <summary>
    /// Gets or sets the carrier tracking number; set when dispatched.
    /// </summary>
    [ReadOnly(true)]
    public string? TrackingNumber { get; set; }

    /// <summary>
    /// Gets or sets the reason the shipment was cancelled.
    /// </summary>
    [ReadOnly(true)]
    public string? CancelReason { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="ChangeLog"/>.
    /// </summary>
    [ReadOnly(true)]
    public ChangeLog? ChangeLog { get; set; }

    /// <summary>
    /// Gets or sets the entity tag.
    /// </summary>
    [ReadOnly(true)]
    public string? ETag { get; set; }
}
