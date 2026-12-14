namespace CoreEx.DurableTask;

/// <summary>
/// Represents an orchestration or activity input that carries the <see cref="DurableContext"/> envelope together with the business <see cref="Value"/>.
/// </summary>
/// <typeparam name="T">The business value <see cref="Type"/>.</typeparam>
/// <remarks>This is a persisted contract: the JSON property names are explicit and stable. Inputs are created by <see cref="DurableTaskClientExtensions"/> and the <see cref="CoreExTaskOrchestrator{TInput, TOutput}"/> helpers.</remarks>
public sealed record DurableInput<T>
{
    /// <summary>
    /// Gets the <see cref="DurableContext"/> envelope.
    /// </summary>
    [JsonPropertyName("context")]
    public required DurableContext Context { get; init => field = value.ThrowIfNull(); }

    /// <summary>
    /// Gets the business value.
    /// </summary>
    [JsonPropertyName("value")]
    public required T Value { get; init; }
}
