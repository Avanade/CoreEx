namespace Contoso.Orders.Application.Adapters.Shopping;

/// <summary>
/// Represents the <c>Shopping</c>-owned checked-out basket (the <c>contoso.shopping.basket.checkedout.v1</c> event payload); only the properties required to place the order are declared.
/// </summary>
/// <remarks>This is the anti-corruption boundary for the upstream event schema: the <c>Orders</c> contracts are never deserialized directly from another domain's payload.</remarks>
public class Basket
{
    /// <summary>
    /// Gets or sets the basket identifier; this becomes the order identifier.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the customer identifier.
    /// </summary>
    public string? CustomerId { get; set; }

    /// <summary>
    /// Gets or sets the items.
    /// </summary>
    public List<BasketItem>? Items { get; set; }

    /// <summary>
    /// Gets or sets the pricing.
    /// </summary>
    public BasketPricing? Pricing { get; set; }

    /// <summary>
    /// Gets or sets the shipping address (the JSON shape is compatible with <see cref="Contracts.Address"/>).
    /// </summary>
    public Address? ShippingAddress { get; set; }
}
