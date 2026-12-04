namespace CoreEx.Data;

/// <summary>
/// Exposes whether a component currently participates in an active transaction.
/// </summary>
/// <remarks>
/// <see langword="true"/> means writes made through this component may still be rolled back.
/// <see langword="false"/> means only that no active transaction is visible to this component; it does not imply that prior writes were committed durably.
/// Components that cannot determine their transaction state should not implement this interface.
/// </remarks>
public interface ITransactionState
{
    /// <summary>
    /// Indicates whether a transaction is currently in progress for this component.
    /// </summary>
    bool IsInTransaction { get; }
}
