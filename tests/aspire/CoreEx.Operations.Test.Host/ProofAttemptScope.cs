namespace CoreEx.Operations.Test.Host;

/// <summary>Identifies one subscriber dependency scope.</summary>
public sealed class ProofAttemptScope
{
    /// <summary>Gets the scope identifier.</summary>
    public Guid Id { get; } = Guid.NewGuid();
}
