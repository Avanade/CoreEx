namespace CoreEx.Events;

/// <summary>
/// Provides the core event (message) data in a format agnostic manner.
/// </summary>
/// <remarks>Although the <see cref="EventData"/> is <see langword="sealed"/> extensions are supported; these should be implemented as extension properties/methods leveraging the underlying <see cref="Attributes"/> where applicable.</remarks>
public sealed partial class EventData : IIdentifier<string>, ITenantId, IPartitionKey
{
    /// <summary>
    /// Initializes a new instance of the <see cref="EventData"/> class.
    /// </summary>
    public EventData()
    {
        Id = Runtime.NewId();
        Timestamp = Runtime.UtcNow;

        if (ExecutionContext.TryGetCurrent(out var ec))
        {
            TenantId = ec.TenantId;
            if (Correlation.IsEnabled())
                CorrelationId = ec.CorrelationId;

            UserType = ec.User.Type;
            UserId = ec.User.Id;
        }
    }

    /// <summary>Reconstructs JSON metadata without inheriting absent correlation from the receiving execution.</summary>
    /// <param name="correlationId">The persisted correlation identifier, including absence.</param>
    [JsonConstructor]
    public EventData(string? correlationId) : this() => CorrelationId = correlationId;

    /// <summary>
    /// Gets or sets the unique event identifier.
    /// </summary>
    /// <remarks>Defaults to <see cref="Runtime.NewId"/>.</remarks>
    public string Id { get; set; }

    /// <summary>
    /// Gets or sets the event timestamp.
    /// </summary>
    /// <remarks>Defaults to <see cref="Runtime.UtcNow"/>.</remarks>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>
    /// Gets or sets the domain (<see href="https://en.wikipedia.org/wiki/Domain-driven_design">DDD</see> bounded context) name.
    /// </summary>
    /// <remarks>Represents the domain that <i>owns</i> the message contract (the <see cref="Entity"/> and <see cref="Action"/> vocabulary), and is the first segment of the <see cref="Title"/> (see <see cref="EventFormatter.Format(EventData)"/>). This is <b>not</b> the source of the message; that is conveyed by <see cref="Source"/>, which is derived from the host settings.
    /// <list type="bullet">
    /// <item><description><see cref="MessageType.Event"/>: the publishing domain; optional and defaults to the current host domain (<see cref="EventFormatter.DomainName"/>) and is not used for destination resolution.</description></item>
    /// <item><description><see cref="MessageType.Command"/>: the <i>target</i> domain that is to action the command (see <see cref="CreateCommand(string, string, string)"/>), which is also used to resolve the destination (see <see cref="Publishing.NamedDestinationProvider"/>). Where not specified the command is <i>self-addressed</i>; i.e. defaults to the current host domain.</description></item>
    /// </list>
    /// <para>Where the <see cref="Title"/> is parsed (see <see cref="EventFormatter.Parse(EventData)"/>) this reflects the first segment of the received <see cref="Title"/>.</para></remarks>
    public string? DomainName { get; set; }

    /// <inheritdoc/>
    public string? TenantId { get; set; }

    /// <summary>
    /// Gets or sets the entity/command (subject) name.
    /// </summary>
    /// <remarks>This is typically a noun describing the <i>what</i> that is being acted upon such as '<c>Order</c>' or '<c>Customer</c>'.</remarks>
    public string? Entity { get; set; }

    /// <summary>
    /// Gets or sets the action name.
    /// </summary>
    /// <remarks>This is typically a verb describing an <i>event</i> in past tense such as '<c>Created</c>' or '<c>Updated</c>'; or, describing a <i>command</i> such as '<c>Send</c>'.</remarks>
    public string? Action { get; set; }

    /// <summary>
    /// Gets or sets the unique key (or identifier) for the entity.
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Gets or sets the trace parent (set to <see cref="System.Diagnostics.Activity.Id"/> via the <see cref="EventFormatter"/>).
    /// </summary>
    public string? TraceParent { get; set; }

    /// <summary>
    /// Gets or sets the trace state (set to <see cref="System.Diagnostics.Activity.TraceStateString"/> via the <see cref="EventFormatter"/>).
    /// </summary>
    public string? TraceState { get; set; }

    /// <summary>
    /// Gets or sets the trace baggage (set to <see cref="System.Diagnostics.Activity.Baggage"/> via the <see cref="EventFormatter"/>).
    /// </summary>
    public IEnumerable<KeyValuePair<string, string?>>? TraceBaggage { get; set; }

    /// <summary>
    /// Gets or sets the user <see cref="AuthenticationType"/> (defaults to <see cref="ExecutionContext.User"/> <see cref="AuthenticationUser.Type"/>).
    /// </summary>
    public AuthenticationType? UserType { get; set; }

    /// <summary>
    /// Gets or sets the user (auth) identifier (defaults to <see cref="ExecutionContext.User"/> <see cref="AuthenticationUser.Id"/>).
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Gets or sets the event data.
    /// </summary>
    /// <remarks>This is set automatically by <see cref="WithValue{T}(T, IEnumerable{string})"/>. Assigning <see cref="BinaryData"/> directly does not copy its backing bytes; do not mutate those bytes after adding this event to a publisher queue. Use <see cref="WithData(BinaryData)"/> when the source buffer may be reused or changed.
    /// <para>When serialized as <see cref="EventData"/> JSON this is written as raw JSON (<c>data</c>) where the content is JSON; otherwise, as Base64 (<c>dataBase64</c>). The media type is written as <c>dataContentType</c>.</para></remarks>
    [JsonIgnore]
    public BinaryData? Data { get; set; }

    /// <summary>
    /// Gets or sets the event data schema <see cref="Uri"/>.
    /// </summary>
    /// <remarks>This is set automatically by the <see cref="WithValue{T}(T, IEnumerable{string})"/>.</remarks>
    public Uri? DataSchema { get; set; }

    /// <summary>
    /// Gets or sets the event data schema <see cref="Version"/>.
    /// </summary>
    /// <remarks>This is set automatically by the <see cref="WithValue{T}(T, IEnumerable{string})"/>.</remarks>
    public Version? DataSchemaVersion { get; set; }

    /// <summary>
    /// Gets or sets the CloudEvents <c>dataref</c> reference to the event data.
    /// </summary>
    /// <remarks>May be supplied with <see cref="Data"/> or instead of it. CoreEx transports and persists the reference but does not resolve it.</remarks>
    public Uri? DataRef { get; set; }

    /// <summary>
    /// Gets or sets the media type of data identified by <see cref="DataRef"/> when <see cref="Data"/> is not present.
    /// </summary>
    public string? DataRefContentType { get; set; }

    /// <summary>
    /// Gets or sets the partition key.
    /// </summary>
    /// <remarks>This is set automatically by the <see cref="WithValue{T}(T, IEnumerable{string})"/>; either with the implemented <see cref="IReadOnlyPartitionKey.PartitionKey"/> or falls back to the <see cref="Key"/> (see default <see cref="EventFormatter.Format(EventData)"/>).</remarks>
    public string? PartitionKey { get; set; }

    /// <summary>
    /// Gets or sets the reply-to destination.
    /// </summary>
    /// <remarks>This is a logical requester domain used to route a best-effort terminal reply for a command. It is not a broker address; the configured destination provider resolves it.
    /// <para>Replies are sent only when the receiving subscriber has <see cref="Subscribing.Replies.ReplyToSubscriberBehavior"/> configured.</para></remarks>
    public string? ReplyTo { get; set; }

    /// <summary>
    /// Gets or sets the partition key to use for a reply to this message.
    /// </summary>
    /// <remarks>When not specified, the request's <see cref="PartitionKey"/> is used. This is portable message metadata; transports may map it to their own ordering or session mechanisms.</remarks>
    public string? ReplyPartitionKey { get; set; }

    /// <summary>
    /// Gets or sets the business workflow identifier shared by related messages.
    /// </summary>
    /// <remarks>Snapshots <see cref="ExecutionContext.CorrelationId"/> when created. Explicit replacement or null is authoritative; not inferred from tracing or filled at publication.</remarks>
    public string? CorrelationId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the message that directly caused this message.
    /// </summary>
    /// <remarks>Optional. Normally the triggering message's Id.</remarks>
    public string? CausationId { get; set; }

    /// <summary>
    /// Gets or sets the title; being the fully qualified (segmented) value used for routing, observability, policy enforcement, etc.
    /// </summary>
    /// <remarks>This is typically set/formatted when the event is being published.</remarks>
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets the source <see cref="Uri"/>; typically the originating system or service that produced the event.
    /// </summary>
    /// <remarks>This is typically set/formatted when the event is being published.</remarks>
    public Uri? Source { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="Events.MessageType"/>.
    /// </summary>
    /// <remarks>This is set by the event and command factories; otherwise, defaults to <see cref="MessageType.Event"/>. The formatter persists message type as a CloudEvents extension so subscribers can distinguish commands from events and replies.</remarks>
    [JsonIgnore]
    public MessageType MessageType { get; set; }

    /// <summary>
    /// Gets or sets the external representation independently of <see cref="MessageType"/>.
    /// </summary>
    [JsonIgnore]
    public MessageRepresentation DataRepresentation { get; set; }

    /// <summary>
    /// Gets or sets whether payload bytes must be preserved exactly rather than interpreted as JSON.
    /// </summary>
    /// <remarks>Set by <see cref="WithData"/>; reset by <see cref="WithValue{T}(T, IEnumerable{string})"/>.</remarks>
    [JsonIgnore]
    public bool IsDataOpaque { get; set; }
}
