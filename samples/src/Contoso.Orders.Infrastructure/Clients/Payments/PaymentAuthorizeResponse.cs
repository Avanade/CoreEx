namespace Contoso.Orders.Infrastructure.Clients.Payments;

/// <summary>
/// Represents the payment gateway authorization response.
/// </summary>
public class PaymentAuthorizeResponse
{
    /// <summary>
    /// Gets the approved status value.
    /// </summary>
    public const string ApprovedStatus = "approved";

    /// <summary>
    /// Gets the declined status value.
    /// </summary>
    public const string DeclinedStatus = "declined";

    /// <summary>
    /// Gets or sets the authorization identifier.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the status; either '<c>approved</c>' or '<c>declined</c>'.
    /// </summary>
    public string? Status { get; set; }

    /// <summary>
    /// Gets or sets the decline reason.
    /// </summary>
    public string? DeclineReason { get; set; }
}
