namespace Contoso.Products.Contracts;

public partial class ShipmentStatus
{
    /// <summary>
    /// Gets the pending (awaiting dispatch by the warehouse) code.
    /// </summary>
    public const string Pending = "P";

    /// <summary>
    /// Gets the dispatched code.
    /// </summary>
    public const string Dispatched = "D";

    /// <summary>
    /// Gets the cancelled code.
    /// </summary>
    public const string Cancelled = "X";
}
