namespace Contoso.Orders.Contracts;

public partial class OrderStatus
{
    /// <summary>The code for the pending status.</summary>
    public const string Pending = "P";

    /// <summary>The code for the submitted status.</summary>
    public const string Submitted = "S";

    /// <summary>The code for the confirmed status.</summary>
    public const string Confirmed = "C";

    /// <summary>The code for the cancelled status.</summary>
    public const string Cancelled = "X";
}
