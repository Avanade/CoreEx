namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Represents the serializable request metadata required to send a command reply later (see <see cref="EventReplyExtensions.DeferReply(EventSubscriberArgs)"/>).
/// </summary>
/// <remarks>This is a persisted contract: the JSON property names are explicit and stable. Store it with the handler's own state, then create the reply using the <see cref="EventData"/> <c>CreateReply</c> or
/// <c>CreateFailedReply</c> extension methods and publish it through the transactional outbox alongside the completion state.
/// <para>The <see cref="Attributes"/> carry small routing or correlation metadata that is copied onto the reply; they are not intended for business state, which belongs in the handler's own store.</para></remarks>
public sealed record EventReplyContext
{
    private static readonly string[] _reservedAttributeNames = [EventReplyExtensions.OutcomeAttributeName, EventReplyExtensions.ErrorCodeAttributeName, CloudEventExtensionAttributes.DataRefName];

    /// <summary>
    /// Gets the requester domain the reply is routed to (from the request <see cref="EventData.ReplyTo"/>).
    /// </summary>
    [JsonPropertyName("replyTo")]
    public required string ReplyTo { get; init => field = value.ThrowIfNullOrEmpty(); }

    /// <summary>
    /// Gets the request <see cref="EventData.Id"/>; published as the reply <see cref="EventData.CausationId"/>.
    /// </summary>
    [JsonPropertyName("requestId")]
    public string? RequestId { get; init; }

    /// <summary>
    /// Gets the request <see cref="EventData.Title"/>; used by the <see cref="EventReplyOptions.TitleFormatter"/>.
    /// </summary>
    [JsonPropertyName("requestTitle")]
    public string? RequestTitle { get; init; }

    /// <summary>
    /// Gets the request <see cref="EventData.Key"/>; published as the reply <see cref="EventData.Key"/>.
    /// </summary>
    [JsonPropertyName("requestKey")]
    public string? RequestKey { get; init; }

    /// <summary>
    /// Gets the request <see cref="EventData.CorrelationId"/>.
    /// </summary>
    [JsonPropertyName("correlationId")]
    public string? CorrelationId { get; init; }

    /// <summary>
    /// Gets the request <see cref="EventData.TenantId"/>.
    /// </summary>
    [JsonPropertyName("tenantId")]
    public string? TenantId { get; init; }

    /// <summary>
    /// Gets the reply partition key: the request <see cref="EventData.ReplyPartitionKey"/>; otherwise, the request <see cref="EventData.PartitionKey"/>.
    /// </summary>
    [JsonPropertyName("partitionKey")]
    public string? PartitionKey { get; init; }

    /// <summary>
    /// Gets the additional attributes copied onto the reply <see cref="EventData.Attributes"/>; <see langword="null"/> where there are none.
    /// </summary>
    /// <remarks>Names must contain only lowercase ASCII letters and digits (as per CloudEvents extension attributes), and cannot be a CloudEvents, CoreEx-mapped or reply attribute name; values cannot be <see langword="null"/>.
    /// An empty dictionary is stored as <see langword="null"/>. Populated from the request using <see cref="EventReplyOptions.EchoAttributeNames"/>, or added using <see cref="WithAttribute(string, string)"/>.</remarks>
    [JsonPropertyName("attributes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? Attributes { get; init => field = CreateAttributes(value); }

    /// <summary>
    /// Creates the <see cref="EventReplyContext"/> from the request where it requests a reply (see the <see cref="EventData"/> <c>IsReplyRequested</c> extension property).
    /// </summary>
    /// <param name="request">The request <see cref="EventData"/>.</param>
    /// <param name="echoAttributeNames">The names of the request <see cref="EventData.Attributes"/> to copy onto the reply, where present.</param>
    /// <returns>The <see cref="EventReplyContext"/>; or <see langword="null"/> where the request does not request a reply.</returns>
    public static EventReplyContext? CreateFrom(EventData request, IEnumerable<string>? echoAttributeNames = null)
    {
        if (!request.ThrowIfNull().IsReplyRequested)
            return null;

        Dictionary<string, string>? attributes = null;
        if (echoAttributeNames is not null)
        {
            foreach (var name in echoAttributeNames)
            {
                if (request.Attributes.TryGetValue(name, out var value) && ToAttributeValue(value) is { } text)
                    (attributes ??= new(StringComparer.Ordinal))[name] = text;
            }
        }

        return new EventReplyContext
        {
            ReplyTo = request.ReplyTo!,
            RequestId = request.Id,
            RequestTitle = request.Title,
            RequestKey = request.Key,
            CorrelationId = request.CorrelationId,
            TenantId = request.TenantId,
            PartitionKey = request.ReplyPartitionKey ?? request.PartitionKey,
            Attributes = attributes
        };
    }

    /// <summary>
    /// Creates a copy of the <see cref="EventReplyContext"/> with the specified attribute added or replaced.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    /// <param name="value">The attribute value.</param>
    /// <returns>The new <see cref="EventReplyContext"/>.</returns>
    public EventReplyContext WithAttribute(string name, string value)
    {
        var attributes = Attributes is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(Attributes, StringComparer.Ordinal);
        attributes[name] = value;
        return this with { Attributes = attributes };
    }

    /// <summary>
    /// Validates an attribute name: lowercase ASCII letters and digits only, and not a reserved name.
    /// </summary>
    /// <param name="name">The attribute name.</param>
    /// <exception cref="ArgumentException">The name is invalid or reserved.</exception>
    internal static void ValidateAttributeName(string name)
    {
        if (string.IsNullOrEmpty(name) || !name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)))
            throw new ArgumentException($"The reply attribute name '{name}' must contain only lowercase ASCII letters and digits.", nameof(name));

        if (CloudEventExtensionAttributes.IsReserved(name) || CloudEventExtensionAttributes.IsDefaultMappedAttributeName(name) || _reservedAttributeNames.Contains(name)
            || CloudEventsSpecVersion.Default.AllAttributes.Any(x => x.Name == name))
            throw new ArgumentException($"The reply attribute name '{name}' is reserved.", nameof(name));
    }

    /// <summary>
    /// Validates and copies the attributes; an empty set results in <see langword="null"/>.
    /// </summary>
    private static ReadOnlyDictionary<string, string>? CreateAttributes(IReadOnlyDictionary<string, string>? value)
    {
        if (value is null || value.Count == 0)
            return null;

        var attributes = new Dictionary<string, string>(value.Count, StringComparer.Ordinal);
        foreach (var kvp in value)
        {
            ValidateAttributeName(kvp.Key);
            attributes[kvp.Key] = kvp.Value ?? throw new ArgumentException($"The reply attribute '{kvp.Key}' value cannot be null.", nameof(value));
        }

        return new ReadOnlyDictionary<string, string>(attributes);
    }

    /// <summary>
    /// Converts a request attribute value to its invariant string representation; <see langword="null"/> where it has none.
    /// </summary>
    private static string? ToAttributeValue(object? value) => value switch
    {
        string text => text,
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => null
    };
}
