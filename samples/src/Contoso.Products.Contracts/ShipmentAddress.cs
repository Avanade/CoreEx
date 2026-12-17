namespace Contoso.Products.Contracts;

/// <summary>
/// Represents the shipment delivery address.
/// </summary>
[Contract]
public partial class ShipmentAddress
{
    /// <summary>
    /// Gets or sets the first street line.
    /// </summary>
    public string? Street1 { get; set; }

    /// <summary>
    /// Gets or sets the second street line.
    /// </summary>
    public string? Street2 { get; set; }

    /// <summary>
    /// Gets or sets the city.
    /// </summary>
    public string? City { get; set; }

    /// <summary>
    /// Gets or sets the post code.
    /// </summary>
    public string? PostCode { get; set; }

    /// <summary>
    /// Gets or sets the state.
    /// </summary>
    public string? State { get; set; }
}
