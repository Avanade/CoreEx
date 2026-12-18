namespace Contoso.Orders.Contracts;

/// <summary>
/// Represents an order; placed from a checked-out <c>Shopping</c> basket (the order identifier is the basket identifier) and fulfilled by the order process saga (payment, dispatch).
/// </summary>
/// <remarks>The order is server-managed throughout its lifecycle; it is only ever read via the API.</remarks>
[Contract]
public partial class Order : IIdentifier<string?>, IETag, IChangeLog
{
    /// <summary>
    /// Gets or sets the identifier (the checked-out basket identifier).
    /// </summary>
    [ReadOnly(true)]
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the customer identifier.
    /// </summary>
    [ReadOnly(true)]
    [NonNullable]
    public string? CustomerId { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="OrderStatus"/> code.
    /// </summary>
    [ReferenceData<OrderStatus>]
    [Localization("Order status")]
    [ReadOnly(true)]
    [NonNullable]
    public partial string? StatusCode { get; set; }

    /// <summary>
    /// Gets or sets the shipping address.
    /// </summary>
    [ReadOnly(true)]
    public Address? ShippingAddress { get; set; }

    /// <summary>
    /// Gets or sets the items.
    /// </summary>
    [ReadOnly(true)]
    public List<OrderItem>? Items { get; set; }

    /// <summary>
    /// Gets or sets the total (amount to pay).
    /// </summary>
    [ReadOnly(true)]
    public decimal Total { get; set; }

    /// <summary>
    /// Gets or sets the payment authorization identifier (from the payment gateway) where authorized.
    /// </summary>
    [ReadOnly(true)]
    public string? PaymentAuthorizationId { get; set; }

    /// <summary>
    /// Gets or sets the shipment tracking number where dispatched.
    /// </summary>
    [ReadOnly(true)]
    public string? TrackingNumber { get; set; }

    /// <summary>
    /// Gets or sets the reason where cancelled.
    /// </summary>
    [ReadOnly(true)]
    public string? CancelReason { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="ChangeLog"/>.
    /// </summary>
    [ReadOnly(true)]
    public ChangeLog? ChangeLog { get; set; }

    /// <summary>
    /// Gets or sets the ETag.
    /// </summary>
    [ReadOnly(true)]
    public string? ETag { get; set; }
}
