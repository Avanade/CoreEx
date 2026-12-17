namespace Contoso.Orders.Contracts;

public partial class OrderStatus
{
    /// <summary>The code for the placed status; the order has been placed from a checked-out basket and is awaiting payment authorization.</summary>
    public const string Placed = "P";

    /// <summary>The code for the authorized status; the payment has been authorized and the order is awaiting dispatch by the warehouse.</summary>
    public const string Authorized = "A";

    /// <summary>The code for the dispatched status; the warehouse has dispatched the shipment (the payment is then captured).</summary>
    public const string Dispatched = "D";

    /// <summary>The code for the cancelled status; the payment was declined or the warehouse cancelled the shipment.</summary>
    public const string Cancelled = "X";
}
