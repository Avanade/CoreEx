namespace Contoso.Orders.Application.Adapters.Shopping;

/// <summary>
/// Represents the <c>Shopping</c>-owned checked-out basket pricing.
/// </summary>
public class BasketPricing
{
    /// <summary>
    /// Gets or sets the total (after any discount); i.e. the amount to pay.
    /// </summary>
    public decimal Total { get; set; }
}
