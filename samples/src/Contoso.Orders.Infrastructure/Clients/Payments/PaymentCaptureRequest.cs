namespace Contoso.Orders.Infrastructure.Clients.Payments;

/// <summary>
/// Represents the payment gateway capture request.
/// </summary>
public class PaymentCaptureRequest
{
    /// <summary>
    /// Gets or sets the amount to capture.
    /// </summary>
    public decimal Amount { get; set; }
}
