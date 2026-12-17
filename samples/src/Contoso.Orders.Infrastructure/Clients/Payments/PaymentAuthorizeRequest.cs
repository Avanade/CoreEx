namespace Contoso.Orders.Infrastructure.Clients.Payments;

/// <summary>
/// Represents the payment gateway authorization request.
/// </summary>
public class PaymentAuthorizeRequest
{
    /// <summary>
    /// Gets or sets the merchant reference (the order identifier).
    /// </summary>
    public string? Reference { get; set; }

    /// <summary>
    /// Gets or sets the customer identifier.
    /// </summary>
    public string? CustomerId { get; set; }

    /// <summary>
    /// Gets or sets the amount.
    /// </summary>
    public decimal Amount { get; set; }
}
