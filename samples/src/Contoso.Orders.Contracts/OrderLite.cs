namespace Contoso.Orders.Contracts;

/// <summary>
/// Represents the lightweight <see cref="Order"/> returned by a query.
/// </summary>
[Contract]
public partial class OrderLite : IIdentifier<string?>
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
    /// Gets or sets the total (amount to pay).
    /// </summary>
    [ReadOnly(true)]
    public decimal Total { get; set; }

    /// <summary>
    /// Gets or sets the shipment tracking number where dispatched.
    /// </summary>
    [ReadOnly(true)]
    public string? TrackingNumber { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="ChangeLog"/>.
    /// </summary>
    [ReadOnly(true)]
    public ChangeLog? ChangeLog { get; set; }
}
