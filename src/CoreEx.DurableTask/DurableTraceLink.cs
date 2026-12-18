namespace CoreEx.DurableTask;

/// <summary>
/// Represents a W3C trace context that an activity adds as a span link; it never changes the activity's parent.
/// </summary>
/// <remarks>This is a persisted contract: the JSON property names are explicit and stable, as it is stored within the <see cref="DurableContext"/> in orchestration history.</remarks>
public sealed record DurableTraceLink
{
    /// <summary>
    /// Gets the W3C trace parent.
    /// </summary>
    [JsonPropertyName("traceParent")]
    public required string TraceParent { get; init => field = value.ThrowIfNullOrEmpty(); }

    /// <summary>
    /// Gets the optional W3C trace state.
    /// </summary>
    [JsonPropertyName("traceState")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceState { get; init; }

    /// <summary>
    /// Adds the trace context as a link to the <paramref name="activity"/> where valid and not already represented by its ancestry or existing links.
    /// </summary>
    /// <param name="activity">The <see cref="Activity"/>; a no-op where <see langword="null"/>.</param>
    public void AddTo(Activity? activity)
    {
        if (activity is not null && ActivityContext.TryParse(TraceParent, TraceState, isRemote: true, out var context))
            activity.LinkTraceContext(context);
    }
}
