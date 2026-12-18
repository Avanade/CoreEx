namespace Contoso.Orders.Contracts;

/// <summary>
/// Represents a (shipping) address.
/// </summary>
[Contract]
public partial class Address
{
    /// <summary>
    /// Gets or sets the first street line.
    /// </summary>
    [NonNullable]
    public string? Street1 { get; set; }

    /// <summary>
    /// Gets or sets the second street line.
    /// </summary>
    public string? Street2 { get; set; }

    /// <summary>
    /// Gets or sets the city.
    /// </summary>
    [NonNullable]
    public string? City { get; set; }

    /// <summary>
    /// Gets or sets the post code.
    /// </summary>
    [NonNullable]
    public string? PostCode { get; set; }

    /// <summary>
    /// Gets or sets the state.
    /// </summary>
    [NonNullable]
    public string? State { get; set; }
}
