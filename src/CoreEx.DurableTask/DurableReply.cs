namespace CoreEx.DurableTask;

/// <summary>
/// Represents a command reply raised as an orchestration external event (see <see cref="DurableReplySubscriber"/> and <see cref="CoreExTaskOrchestrator{TInput, TOutput}.WaitForReplyAsync(TaskOrchestrationContext, string, TimeSpan, CancellationToken)"/>).
/// </summary>
/// <remarks>This is a persisted contract: the JSON property names are explicit and stable. The wait name is per request (see <see cref="GetWaitName(string)"/>), so concurrent requests within an orchestration each await their own reply, and a late reply to an abandoned
/// request cannot satisfy another wait.</remarks>
public sealed record DurableReply
{
    /// <summary>
    /// Gets the wait name prefix.
    /// </summary>
    public const string WaitNamePrefix = "Reply:";

    /// <summary>
    /// Gets the reply <see cref="EventData.CausationId"/>; i.e. the request <see cref="EventData.Id"/>.
    /// </summary>
    [JsonPropertyName("causationId")]
    public required string CausationId { get; init => field = value.ThrowIfNullOrEmpty(); }

    /// <summary>
    /// Gets the <see cref="EventReplyOutcome"/>.
    /// </summary>
    [JsonPropertyName("outcome")]
    public required EventReplyOutcome Outcome { get; init; }

    /// <summary>
    /// Gets the reply error code where <see cref="EventReplyOutcome.Failed"/>.
    /// </summary>
    [JsonPropertyName("errorCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; init; }

    /// <summary>
    /// Gets the reply data as text (expected to be JSON); for example, the result value or failure problem details.
    /// </summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Data { get; init; }

    /// <summary>
    /// Gets the reply data media type.
    /// </summary>
    [JsonPropertyName("dataContentType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataContentType { get; init; }

    /// <summary>
    /// Gets the reply result location (see <see cref="EventData.DataRef"/>).
    /// </summary>
    [JsonPropertyName("dataRef")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Uri? DataRef { get; init; }

    /// <summary>
    /// Indicates whether the <see cref="Outcome"/> is <see cref="EventReplyOutcome.Succeeded"/>.
    /// </summary>
    [JsonIgnore]
    public bool IsSucceeded => Outcome == EventReplyOutcome.Succeeded;

    /// <summary>
    /// Gets the wait name for the specified request; i.e. the Durable Task external event name the orchestration waits on and the reply is raised with.
    /// </summary>
    /// <param name="requestId">The request <see cref="EventData.Id"/>; i.e. the reply <see cref="EventData.CausationId"/>.</param>
    /// <returns>The wait name, '<c>Reply:{requestId}</c>'.</returns>
    /// <remarks>This is an orchestration-internal name shared by <see cref="CoreExTaskOrchestrator{TInput, TOutput}.WaitForReplyAsync(TaskOrchestrationContext, string, TimeSpan, CancellationToken)"/> and <see cref="DurableReplySubscriber"/>; it is
    /// not a message title and is never published. It is persisted in orchestration history, so it must remain stable.</remarks>
    public static string GetWaitName(string requestId) => WaitNamePrefix + requestId.ThrowIfNullOrEmpty();

    /// <summary>
    /// Tries to create a <see cref="DurableReply"/> from the received reply <see cref="EventData"/>.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <param name="reply">The resulting <see cref="DurableReply"/> where valid.</param>
    /// <returns><see langword="true"/> where the <paramref name="event"/> is a valid reply (i.e. has a <see cref="EventData.CausationId"/> and reply outcome); otherwise, <see langword="false"/>.</returns>
    public static bool TryCreate(EventData @event, [NotNullWhen(true)] out DurableReply? reply)
    {
        @event.ThrowIfNull();
        if (string.IsNullOrEmpty(@event.CausationId) || @event.ReplyOutcome is not { } outcome)
        {
            reply = null;
            return false;
        }

        reply = new DurableReply
        {
            CausationId = @event.CausationId,
            Outcome = outcome,
            ErrorCode = @event.ReplyErrorCode,
            Data = @event.Data?.ToString(),
            DataContentType = @event.Data?.MediaType,
            DataRef = @event.DataRef
        };

        return true;
    }

    /// <summary>
    /// Deserializes the JSON <see cref="Data"/> to the specified <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
    /// <param name="options">The <see cref="JsonSerializerOptions"/>; defaults to <see cref="JsonDefaults.SerializerOptions"/>.</param>
    /// <returns>The value; or <see langword="default"/> where there is no <see cref="Data"/>.</returns>
    public T? GetValue<T>(JsonSerializerOptions? options = null) => Data is null ? default : JsonSerializer.Deserialize<T>(Data, options ?? JsonDefaults.SerializerOptions);

    /// <summary>
    /// Gets the failure <see cref="ProblemDetails"/> where <see cref="EventReplyOutcome.Failed"/> and the <see cref="Data"/> is problem details JSON.
    /// </summary>
    /// <returns>The <see cref="ProblemDetails"/>; otherwise, <see langword="null"/>.</returns>
    public ProblemDetails? GetProblemDetails() => !IsSucceeded && Data is not null && DataContentType == MediaTypeNames.Application.ProblemJson ? GetValue<ProblemDetails>() : null;
}
