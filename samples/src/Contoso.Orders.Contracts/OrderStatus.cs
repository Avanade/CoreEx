namespace Contoso.Orders.Contracts;

[ReferenceData]
public partial class OrderStatus : ReferenceData<OrderStatus>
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

/// <summary>Represents a collection of order statuses.</summary>
public class OrderStatusCollection() : ReferenceDataCollection<OrderStatus>(ReferenceDataSortOrder.Code) { }
