namespace CoreEx.Database;

/// <summary>
/// Identifies a component that participates in the transaction of a specific relational database instance.
/// </summary>
/// <remarks>Decorators must forward the binding of the component that actually performs the database work.</remarks>
public interface IDatabaseBound
{
    /// <summary>
    /// Gets the database instance used by the component.
    /// </summary>
    IDatabase Database { get; }
}
