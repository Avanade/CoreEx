namespace Contoso.Products.Contracts;

/// <summary>
/// Represents the <c>shipment.request</c> command payload: a request for the warehouse to pick, pack and dispatch the items.
/// </summary>
/// <remarks>The stock was already issued (reserved and confirmed) when the basket was checked out; a shipment is fulfilment only, and does not adjust inventory unless it is cancelled.</remarks>
[Contract]
public partial class ShipmentRequest : IIdentifier<string?>
{
    /// <summary>
    /// Gets or sets the shipment identifier; the order identifier, which is also the originating basket (stock-reservation reference) identifier.
    /// </summary>
    [NonNullable]
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the delivery address.
    /// </summary>
    [NonNullable]
    public ShipmentAddress? ShippingAddress { get; set; }

    /// <summary>
    /// Gets or sets the items to be dispatched.
    /// </summary>
    [NonNullable]
    public List<ShipmentItem>? Items { get; set; }
}
