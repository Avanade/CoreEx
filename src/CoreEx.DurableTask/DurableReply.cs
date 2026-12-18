namespace CoreEx.DurableTask;

/// <summary>
/// Represents a command reply raised as an orchestration external event (see <see cref="DurableReplySubscriber"/> and <see cref="CoreExTaskOrchestrator{TInput, TOutput}.WaitForReplyAsync(TaskOrchestrationContext, string, TimeSpan, CancellationToken)"/>).
/// </summary>
/// <remarks>This is a persisted contract: the JSON property names are explicit and stable. The wait name is per request (see <see cref="GetWaitName(string)"/>), so concurrent requests within an orchestration each await their own reply, and a late reply to an abandoned
/// request cannot satisfy another wait.</remarks>
public sealed record DurableReply
{
    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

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
    /// Gets the reply data as text where its media type is JSON or text (or not specified) and the data is valid UTF-8; for example, the result value or failure problem details.
    /// </summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Data { get; init; }

    /// <summary>
    /// Gets the reply data as Base64 where it cannot be represented losslessly as text (a non-JSON/text media type, or data that is not valid UTF-8), so that opaque binary data is preserved exactly (see <see cref="GetBinaryData"/>).
    /// </summary>
    [JsonPropertyName("dataBase64")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataBase64 { get; init; }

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
    /// Gets the reply result location media type (see <see cref="EventData.DataRefContentType"/>).
    /// </summary>
    [JsonPropertyName("dataRefContentType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DataRefContentType { get; init; }

    /// <summary>
    /// Gets the reply event's W3C trace parent, when supplied; activities called after the reply is received are linked to it (see <see cref="DurableContext.WithReplyLink(DurableReply?)"/>).
    /// </summary>
    [JsonPropertyName("traceParent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceParent { get; init; }

    /// <summary>
    /// Gets the reply event's W3C trace state, when supplied.
    /// </summary>
    [JsonPropertyName("traceState")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceState { get; init; }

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

        var text = @event.Data is not null && IsTextMediaType(@event.Data.MediaType) ? TryDecodeUtf8(@event.Data) : null;

        reply = new DurableReply
        {
            CausationId = @event.CausationId,
            Outcome = outcome,
            ErrorCode = @event.ReplyErrorCode,
            Data = text,
            DataBase64 = @event.Data is not null && text is null ? Convert.ToBase64String(@event.Data.ToMemory().Span) : null,
            DataContentType = @event.Data?.MediaType,
            DataRef = @event.DataRef,
            DataRefContentType = @event.DataRef is null ? null : @event.DataRefContentType,
            TraceParent = @event.TraceParent,
            TraceState = @event.TraceState
        };

        return true;
    }

    /// <summary>
    /// Gets the reply data as <see cref="BinaryData"/> (with the <see cref="DataContentType"/>), from either <see cref="Data"/> or <see cref="DataBase64"/>.
    /// </summary>
    /// <returns>The <see cref="BinaryData"/>; or <see langword="null"/> where there is no data.</returns>
    public BinaryData? GetBinaryData()
    {
        if (Data is not null)
            return new BinaryData(Encoding.UTF8.GetBytes(Data), DataContentType);

        return DataBase64 is null ? null : new BinaryData(Convert.FromBase64String(DataBase64), DataContentType);
    }

    /// <summary>
    /// Deserializes the JSON <see cref="Data"/> to the specified <typeparamref name="T"/>.
    /// </summary>
    /// <typeparam name="T">The value <see cref="Type"/>.</typeparam>
    /// <param name="options">The <see cref="JsonSerializerOptions"/>; defaults to <see cref="JsonDefaults.SerializerOptions"/>.</param>
    /// <returns>The value; or <see langword="default"/> where there is no text <see cref="Data"/>.</returns>
    public T? GetValue<T>(JsonSerializerOptions? options = null) => Data is null ? default : JsonSerializer.Deserialize<T>(Data, options ?? JsonDefaults.SerializerOptions);

    /// <summary>
    /// Gets the failure <see cref="ProblemDetails"/> where <see cref="EventReplyOutcome.Failed"/> and the <see cref="Data"/> is problem details JSON.
    /// </summary>
    /// <returns>The <see cref="ProblemDetails"/>; otherwise, <see langword="null"/>.</returns>
    public ProblemDetails? GetProblemDetails() => !IsSucceeded && Data is not null && GetMediaType(DataContentType).Equals(MediaTypeNames.Application.ProblemJson, StringComparison.OrdinalIgnoreCase) ? GetValue<ProblemDetails>() : null;

    /// <summary>
    /// Gets the media type without parameters.
    /// </summary>
    private static string GetMediaType(string? mediaType) => mediaType is null ? string.Empty : mediaType.Split(';', 2)[0].Trim();

    /// <summary>
    /// Decodes the data as strict UTF-8, which re-encodes byte-for-byte; returns <see langword="null"/> where the bytes are not valid UTF-8 (for example, opaque binary or another encoding), so they are preserved as Base64.
    /// </summary>
    private static string? TryDecodeUtf8(BinaryData data)
    {
        try
        {
            return _strictUtf8.GetString(data.ToMemory().Span);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Indicates whether the media type is JSON or text (or not specified), and can therefore be represented as text where the data is valid UTF-8.
    /// </summary>
    private static bool IsTextMediaType(string? mediaType)
    {
        var type = GetMediaType(mediaType);
        return type.Length == 0
            || type.Equals(MediaTypeNames.Application.Json, StringComparison.OrdinalIgnoreCase)
            || type.EndsWith("+json", StringComparison.OrdinalIgnoreCase)
            || type.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
    }
}
