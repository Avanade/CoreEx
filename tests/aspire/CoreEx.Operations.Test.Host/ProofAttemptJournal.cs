namespace CoreEx.Operations.Test.Host;

/// <summary>Records test-only observations outside the business transaction.</summary>
public sealed class ProofAttemptJournal
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<Attempt>> _attempts = new();
    private readonly ConcurrentDictionary<Guid, int> _deliveryCounts = new();

    /// <summary>Records an attempt.</summary>
    public int Add(Guid id, int inProcessAttempt, Guid scope, string? priorProgress)
    {
        var deliveryCount = _deliveryCounts.AddOrUpdate(id, 1, (_, count) => count + 1);
        _attempts.GetOrAdd(id, _ => new()).Enqueue(new(deliveryCount, inProcessAttempt, scope, priorProgress));
        return deliveryCount;
    }

    /// <summary>Gets the recorded attempts for a command.</summary>
    public Attempt[] Get(Guid id) => _attempts.TryGetValue(id, out var attempts) ? [.. attempts] : [];

    /// <summary>Describes a single attempt.</summary>
    public sealed record Attempt(int Number, int InProcessAttempt, Guid Scope, string? PriorProgress);
}
