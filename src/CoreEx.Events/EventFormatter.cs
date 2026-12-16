namespace CoreEx.Events;

/// <summary>
/// Provides the formatting (<see cref="Format"/>) and parsing (<see cref="Parse"/>) of an <see cref="EventData"/>, and its conversion to (<see cref="ConvertToCloudEvent"/>) and from (<see cref="ConvertFromCloudEvent"/>) a <see cref="CloudEvent"/>.
/// </summary>
/// <remarks>The <see cref="IEventFormatter"/> methods are <i>virtual</i> to allow this class to be easily extended; this is the <i>intended</i> behavior.</remarks>
public class EventFormatter : IEventFormatter
{
    private const string _defaultSegment = "?";
    private bool _initializeNameArray = true;
    private string[] _nameArray = [];
    private readonly BaggagePropagator _propagator = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="EventFormatter"/> class.
    /// </summary>
    /// <param name="hostSettings">The optional <see cref="Hosting.IHostSettings"/> used to default the <see cref="TitlePrefix"/> (<see cref="IHostSettings.SolutionName"/>), <see cref="DomainName"/> and <see cref="SourceBaseUri"/>.</param>
    public EventFormatter(IHostSettings? hostSettings = null)
    {
        HostSettings = hostSettings ?? ExecutionContext.GetService<IHostSettings>();
        TitlePrefix = HostSettings?.SolutionName;
        SourceBaseUri = HostSettings?.Source;
        DomainName = HostSettings?.DomainName;
    }

    /// <summary>
    /// Gets the <see cref="HostSettings"/>.
    /// </summary>
    /// <remarks>Enables the <see cref="TitlePrefix"/> (<see cref="IHostSettings.SolutionName"/>) and <see cref="DomainName"/> (<see cref="IHostSettings.DomainName"/>).</remarks>
    public IHostSettings? HostSettings { get; }

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.TraceParent"/>.
    /// </summary>
    public string TraceParentAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "traceparent";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.TraceState"/>.
    /// </summary>
    public string TraceStateAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "tracestate";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.TraceBaggage"/>.
    /// </summary>
    public string TraceBaggageAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "baggage";

    /// <summary>
    /// Gets or sets whether publishing captures ambient activity baggage when inferring trace context.
    /// </summary>
    /// <remarks>Defaults to false. Explicit EventData baggage or AddTracing baggage arguments remain intentional wire data and are preserved independently of this setting.</remarks>
    public bool CaptureBaggage { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.TenantId"/>.
    /// </summary>
    public string TenantIdAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "tenantid";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.DataSchemaVersion"/>.
    /// </summary>
    public string DataSchemaVersionAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "dataschemaversion";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.UserType"/>.
    /// </summary>
    public string AuthTypeAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "authtype";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.UserId"/>.
    /// </summary>
    public string AuthIdAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "authid";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.ReplyTo"/>.
    /// </summary>
    public string ReplyToAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "replyto";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.ReplyPartitionKey"/>.
    /// </summary>
    public string ReplyPartitionKeyAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "replypartitionkey";

    /// <summary>
    /// Gets or sets the <see cref="CloudEvent"/> extension attribute name for the <see cref="EventData.MessageType"/>.
    /// </summary>
    public string MessageTypeAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "messagetype";

    /// <summary>
    /// Gets or sets the CloudEvent extension attribute name for <see cref="EventData.CorrelationId"/>.
    /// </summary>
    public string CorrelationIdAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "correlationid";

    /// <summary>
    /// Gets or sets the CloudEvent extension attribute name for <see cref="EventData.CausationId"/>.
    /// </summary>
    public string CausationIdAttributeName { get; set => field = SetAndInitializeNameArray(value); } = "causationid";

    /// <summary>
    /// Gets or sets the casing to apply to the <see cref="EventData.Title"/>.
    /// </summary>
    /// <remarks>Defaults to <see cref="StringCase.Lower"/>. As the <see cref="EventData.Title"/> is a wire-level routing identifier (the CloudEvents <c>type</c>, used for subscription matching) rather than user-facing
    /// display text, the casing is applied using <see cref="CultureInfo.InvariantCulture"/> (unlike the general-purpose <see cref="Cleaner.Clean(string?, StringTrim, StringTransform, StringCase)"/> casing, which is
    /// culture-sensitive) to ensure a deterministic result regardless of the current thread/request culture.</remarks>
    public StringCase TitleCase { get; set; } = StringCase.Lower;

    /// <summary>
    /// Gets or sets the casing to apply to the <see cref="EventData.Source"/>.
    /// </summary>
    /// <remarks>As the <see cref="EventData.Source"/> is a wire-level routing identifier rather than user-facing display text, the casing is applied using <see cref="CultureInfo.InvariantCulture"/> (unlike the
    /// general-purpose <see cref="Cleaner.Clean(string?, StringTrim, StringTransform, StringCase)"/> casing, which is culture-sensitive) to ensure a deterministic result regardless of the current thread/request culture.</remarks>
    public StringCase SourceCase { get; set; } = StringCase.Lower;

    /// <summary>
    /// Indicates whether to set the <see cref="EventData.PartitionKey"/> where <see langword="null"/> to the <see cref="EventData.Key"/>.
    /// </summary>
    /// <remarks>Defaults to <see langword="true"/>.</remarks>
    public bool SetPartitionKeyToKey { get; set; } = true;

    /// <summary>
    /// Indicates whether to throw an <see cref="InvalidOperationException"/> during <see cref="Format(EventData)"/> when the <see cref="EventData.PartitionKey"/> is <see langword="null"/>.
    /// </summary>
    public bool PartitionKeyIsRequired { get; set; } = true;

    /// <summary>
    /// Gets or sets the <see cref="EventData.Title"/> prefix used by the default formatting.
    /// </summary>
    /// <remarks>This should use the '<c>.</c>' to separate segments.
    /// <para>This defaults to the <see cref="IHostSettings.SolutionName"/>.</para></remarks>
    public string? TitlePrefix { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="EventData.Source"/> base <see cref="Uri"/> used by the default formatting.
    /// </summary>
    public Uri? SourceBaseUri { get; set; }

    /// <summary>
    /// Gets or sets the default Domain (DDD) name to be used where not specified on the <see cref="EventData"/> (see <see cref="EventData.DomainName"/>).
    /// </summary>
    /// <remarks>This defaults to the <see cref="IHostSettings.DomainName"/>; therefore an event defaults to being owned by the publishing (current) domain, and a <see cref="MessageType.Command"/> without a domain is self-addressed.</remarks>
    public string? DomainName { get; set; }

    /// <summary>
    /// Gets or sets the list of JSON paths (see <see cref="Json.JsonFilter"/>) to exclude from the <see cref="EventData.Data"/> of every formatted event.
    /// </summary>
    /// <remarks>Applied during <see cref="Format(EventData)"/>, before <see cref="ConvertToCloudEvent(EventData)"/>, using <see cref="JsonFilterOption.Exclude"/>. Supports recursive descent paths
    /// (e.g. <c>$..etag</c>) to remove a property irrespective of where it appears within the payload, without each call site needing to specify <c>excludePaths</c> on
    /// <see cref="EventData.WithValue{T}(T, IEnumerable{string}, JsonSerializerOptions)"/> individually.
    /// <para>Defaults to excluding <c>$..etag</c>: an optimistic-concurrency token has no meaning to a downstream event consumer, and is not reliably assignable in the first place for events raised
    /// transactionally via an outbox against a NoSQL store (there is no single, post-commit <c>ETag</c> to capture at the point the event is written to the outbox). Set to <see langword="null"/> or an
    /// empty list to opt out and retain the previous behavior of leaving <see cref="EventData.Data"/> untouched.</para>
    /// <para>Only applied to non-opaque CloudEvent representation where <see cref="EventData.Data"/> is present and its <see cref="BinaryData.MediaType"/> is <see cref="MediaTypeNames.Application.Json"/>; native messages, opaque payloads and other content types are left as-is.</para>
    /// <para>Because <c>etag</c> is excluded by this default, <c>CoreEx.UnitTesting</c>'s <c>EventExpectationsConfig.DefaultDataPathsToIgnore</c> does <b>not</b> need to (and does not) ignore it -
    /// there is nothing left in a captured event's <see cref="EventData.Data"/> to ignore. If this default is opted out of (see above), and <c>etag</c> can therefore reappear in published event data,
    /// add an equivalent ignore path to <c>EventExpectationsConfig.PathsToIgnore</c> so comparisons are unaffected.</para></remarks>
    public List<string>? DataExcludePaths { get; set; } = ["$..etag"];

    /// <inheritdoc/>
    /// <remarks>The <see cref="EventData.Title"/> is formatted by default using the following convention:
    /// <code>[{EventFormatter.TitlePrefix}.]{EventData.DomainName}.{EventData.Entity}.{EventData.Action}[.v{EventData.DataSchemaVersion.Major}]</code></remarks>
    public virtual EventData Format(EventData @event)
    {
        if (!Enum.IsDefined(@event.DataRepresentation))
            throw new NotSupportedException("The message representation is not supported.");

        if (!Enum.IsDefined(@event.MessageType))
            throw new NotSupportedException("The message type is not supported.");

        string[] tpa = TitlePrefix is null ? [] : [TitlePrefix];

        if (@event.Title is null)
        {
            var domainName = string.IsNullOrEmpty(@event.DomainName) ? DomainName : @event.DomainName;
            if (string.IsNullOrEmpty(domainName) && @event.MessageType == MessageType.Command)
                throw new InvalidOperationException($"A {nameof(EventData)}.{nameof(EventData.DomainName)} is required for a '{nameof(MessageType.Command)}' where the {nameof(EventFormatter)}.{nameof(DomainName)} is not available to default the (self-addressed) target domain.");

            @event.Title = ApplyInvariantCasing(Cleaner.Clean(string.Join('.', [.. tpa, domainName ?? _defaultSegment, @event.Entity ?? _defaultSegment, @event.Action ?? _defaultSegment]), casing: StringCase.None), TitleCase);
            if (@event.DataSchemaVersion is not null)
                @event.Title += $".v{@event.DataSchemaVersion.Major}";
        }

        if (@event.Source is null)
        {
            if (@event.TenantId is null)
            {
                if (SourceBaseUri is not null)
                    @event.Source = new Uri(SourceBaseUri.OriginalString);
            }
            else if (SourceBaseUri is not null && Uri.TryCreate(SourceBaseUri, ApplyInvariantCasing(Cleaner.Clean(@event.TenantId, casing: StringCase.None), SourceCase), out var uri))
                @event.Source = uri;

            if (@event.Source is null)
            {
                if (SourceBaseUri is not null)
                    throw new InvalidOperationException($"The {nameof(EventData)}.{nameof(EventData.Source)} URI could not be successfully created using the {nameof(SourceBaseUri)} and {nameof(EventData)}.{nameof(EventData.TenantId)}");
                else
                    @event.Source = SourceBaseUri;
            }
        }

        if (SetPartitionKeyToKey)
            @event.PartitionKey ??= @event.Key;

        if (@event.PartitionKey is null && PartitionKeyIsRequired)
            throw new InvalidOperationException($"A {nameof(EventData)}.{nameof(EventData.PartitionKey)} PartitionKey is required.");

        if (@event.DataRepresentation == MessageRepresentation.Native)
        {
            @event.Source ??= new Uri("urn:coreex:native");
            if (string.IsNullOrWhiteSpace(@event.Title))
                @event.Title = "coreex.native";
        }

        if (@event.DataRepresentation != MessageRepresentation.Native && !@event.IsDataOpaque && @event.Data is not null && DataExcludePaths is { Count: > 0 } && string.Equals(@event.Data.MediaType, MediaTypeNames.Application.Json, StringComparison.OrdinalIgnoreCase))
            @event.Data = FilterData(@event.Data, DataExcludePaths);

        return @event;
    }

    /// <summary>
    /// Applies the <see cref="DataExcludePaths"/> to the <paramref name="data"/> using <see cref="Json.JsonFilter.TryExcludeUtf8Json"/>.
    /// </summary>
    /// <remarks>Uses the single-pass, <see cref="JsonNode"/>-free streaming filter since <see cref="Format(EventData)"/> runs for every published event; avoiding a document object model here
    /// meaningfully reduces both CPU and GC pressure on this hot path. Deliberately uses <see cref="Json.JsonFilter.TryExcludeUtf8Json"/>'s default (compact) <see cref="JsonWriterOptions"/> rather than
    /// deriving one from an ambient <see cref="JsonSerializerOptions"/> - an event payload sent over a message bus should always be compact regardless of unrelated formatting preferences (e.g. indented
    /// HTTP responses in a development environment) that might otherwise be picked up via <see cref="JsonDefaults.SerializerOptions"/>.</remarks>
    private static BinaryData FilterData(BinaryData data, List<string> excludePaths)
    {
        if (!JsonFilter.TryExcludeUtf8Json(data.ToMemory().Span, excludePaths, out var filtered))
            return data;

        return BinaryData.FromBytes(filtered, MediaTypeNames.Application.Json);
    }

    /// <inheritdoc/>
    /// <remarks>Parses with the following convention:
    /// <code>[{EventFormatter.TitlePrefix}.]{EventData.DomainName}.{EventData.Entity}.{EventData.Action}[.v{EventData.DataSchemaVersion.Major}]</code>
    /// <para>Updates the corresponding <see cref="EventData"/> properties where not currently set; however, where there is a mismatch with the convention during parsing no update will occur.</para></remarks>
    public virtual EventData Parse(EventData @event)
    {
        var title = @event.Title?.Trim();
        if (string.IsNullOrEmpty(title))
            return @event;

        if (TitlePrefix is not null)
        {
            if (title.Length <= TitlePrefix.Length + 1)
                return @event;

            if (title.StartsWith(TitlePrefix, StringComparison.OrdinalIgnoreCase) && title[TitlePrefix.Length] == '.')
                title = title[TitlePrefix.Length..].TrimStart('.');
            else
                return @event;
        }

        var segments = title.Split('.');
        if (segments.Length < 3)
            return @event;

        // At this point we believe we have at least 3 segments: DomainName, Entity, Action - which is enough to carry on.
        @event.DomainName ??= segments[0];
        @event.Entity ??= segments[1];
        @event.Action ??= segments[2];

        // The fourth segment is optional and represents the DataSchemaVersion.
        if (segments.Length >= 4)
        {
            if (segments[3].Length > 1 && segments[3].StartsWith("v", StringComparison.OrdinalIgnoreCase) && int.TryParse(segments[3][1..], out var major))
                @event.DataSchemaVersion ??= new Version(major, 0);
        }

        return @event;
    }

    /// <inheritdoc/>
    public virtual CloudEvent ConvertToCloudEvent(EventData @event)
    {
        @event.ThrowIfNull();
        InitializeNameArray();
        if (@event.Attributes.Keys.Any(CloudEventExtensionAttributes.IsReserved)
            || @event.Attributes.Keys.Any(x => x.Equals(CloudEventExtensionAttributes.DataRefName, StringComparison.OrdinalIgnoreCase))
            || @event.Attributes.Keys.Any(x => !x.StartsWith('_') && (_nameArray.Contains(x, StringComparer.OrdinalIgnoreCase)
                || (@event.DataRepresentation == MessageRepresentation.Native && CloudEventExtensionAttributes.IsDefaultMappedAttributeName(x)))))
            throw new InvalidOperationException("Event attributes cannot override framework-owned metadata.");

        var isNative = @event.DataRepresentation == MessageRepresentation.Native;
        if (isNative && @event.DataRef is not null)
            throw new NotSupportedException("The dataref attribute is not supported for the Native representation.");

        var ce = CloudEventExtensionAttributes.CreateCloudEvent();
        ce.Id = @event.ThrowIfNull().Id;
        ce.Type = @event.Title;
        ce.Source = @event.Source;
        ce.Subject = @event.Key;
        ce.Time = @event.Timestamp;

        WriteRepresentation(@event, ce);
        ce.SetExtensionAttribute(GetAttributeName(isNative, TenantIdAttributeName, "tenantid"), @event.TenantId);

        var pk = @event.PartitionKey ?? @event.Key;
        if (pk is not null)
            ce.SetPartitionKey(pk);

        ce.SetExtensionAttribute(GetAttributeName(isNative, ReplyToAttributeName, "replyto"), @event.ReplyTo);
        if (!isNative)
        {
            ce.SetExtensionAttribute(ReplyPartitionKeyAttributeName, @event.ReplyPartitionKey);
            if (@event.MessageType != MessageType.Event)
                ce.SetExtensionAttribute(MessageTypeAttributeName, @event.MessageType.ToString().ToLowerInvariant());
        }

        ce.SetExtensionAttribute(GetAttributeName(isNative, CorrelationIdAttributeName, "correlationid"), @event.CorrelationId);
        ce.SetExtensionAttribute(GetAttributeName(isNative, CausationIdAttributeName, "causationid"), @event.CausationId);
        ce.SetExtensionAttribute(GetAttributeName(isNative, AuthTypeAttributeName, "authtype"), ConvertFromAuthenticationType(@event.UserType));
        ce.SetExtensionAttribute(GetAttributeName(isNative, AuthIdAttributeName, "authid"), @event.UserId);

        AddTracing(ce, @event.TraceParent, @event.TraceState, @event.TraceBaggage,
            GetAttributeName(isNative, TraceParentAttributeName, "traceparent"),
            GetAttributeName(isNative, TraceStateAttributeName, "tracestate"),
            GetAttributeName(isNative, TraceBaggageAttributeName, "baggage"));

        foreach (var kvp in @event.Attributes.Where(x => !x.Key.StartsWith('_')).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            ce.SetExtensionAttribute(kvp.Key, kvp.Value);
        }

        if (@event.Data is not null || @event.DataRef is not null)
        {
            ce.SetExtensionAttribute(GetAttributeName(isNative, DataSchemaVersionAttributeName, "dataschemaversion"), @event.DataSchemaVersion?.ToString());
            ce.DataSchema = @event.DataSchema;
            ce.DataContentType = @event.Data?.MediaType ?? @event.DataRefContentType;
            if (@event.DataRef is not null)
                ce[CloudEventExtensionAttributes.DataRefName] = @event.DataRef;

            if (@event.Data is not null)
            {
                if (@event.IsDataOpaque)
                    ce.Data = @event.Data.ToMemory();
                else
                    ce.Data = @event.Data;
            }
        }

        return ce;
    }

    /// <inheritdoc/>
    /// <remarks>The <see cref="CloudEvent.Data"/> must be of type <see cref="BinaryData"/>, <see cref="ReadOnlyMemory{T}"/> or <see cref="byte"/> array otherwise a <see cref="NotSupportedException"/> will be thrown.</remarks>
    public virtual EventData ConvertFromCloudEvent(CloudEvent cloudEvent)
    {
        var isNative = cloudEvent.GetMessageRepresentation() == MessageRepresentation.Native;
        if (isNative && cloudEvent[CloudEventExtensionAttributes.DataRefName] is not null)
            throw new NotSupportedException("The dataref attribute is not supported for the Native representation.");

        var @event = new EventData
        {
            Id = cloudEvent.ThrowIfNull().Id ?? string.Empty,
            Timestamp = cloudEvent.Time ?? DateTimeOffset.MinValue,
            DataSchema = cloudEvent.DataSchema,
            Key = cloudEvent.Subject,
            CorrelationId = null,
            PartitionKey = cloudEvent.GetPartitionKey()
        };

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, CorrelationIdAttributeName, "correlationid"), out string? correlationId))
            @event.CorrelationId = correlationId;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, CausationIdAttributeName, "causationid"), out string? causationId))
            @event.CausationId = causationId;

        if (cloudEvent.Data is BinaryData ed)
            @event.Data = ed.WithMediaType(cloudEvent.DataContentType);
        else if (cloudEvent.Data is ReadOnlyMemory<byte> opaqueData)
        {
            @event.Data = BinaryData.FromBytes(opaqueData, cloudEvent.DataContentType);
            @event.IsDataOpaque = true;
        }
        else if (cloudEvent.Data is byte[] bytes)
        {
            @event.Data = BinaryData.FromBytes(bytes, cloudEvent.DataContentType);
            @event.IsDataOpaque = true;
        }
        else if (cloudEvent.Data is not null)
            throw new NotSupportedException($"The {nameof(CloudEvent)}.{nameof(CloudEvent.Data)} type must be {nameof(BinaryData)}, {nameof(ReadOnlyMemory<byte>)} or {nameof(Byte)}[]; not '{cloudEvent.Data.GetType().FullName}'.");

        var dataRef = cloudEvent[CloudEventExtensionAttributes.DataRefName];
        if (dataRef is Uri dataRefUri)
            @event.DataRef = dataRefUri;
        else if (dataRef is string dataRefString && Uri.TryCreate(dataRefString, UriKind.RelativeOrAbsolute, out var parsedDataRef))
            @event.DataRef = parsedDataRef;
        else if (dataRef is not null)
            throw new InvalidOperationException($"The CloudEvent '{CloudEventExtensionAttributes.DataRefName}' attribute must be a URI reference.");

        if (@event.DataRef is not null)
            @event.DataRefContentType = cloudEvent.DataContentType;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, DataSchemaVersionAttributeName, "dataschemaversion"), out string? val))
            @event.DataSchemaVersion = Version.TryParse(val, out var ver) ? ver : null;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, TenantIdAttributeName, "tenantid"), out val))
            @event.TenantId = val;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, ReplyToAttributeName, "replyto"), out val))
            @event.ReplyTo = val;

        if (!isNative && cloudEvent.TryGetExtensionAttribute(ReplyPartitionKeyAttributeName, out val))
            @event.ReplyPartitionKey = val;

        if (!isNative && cloudEvent.TryGetExtensionAttribute(MessageTypeAttributeName, out val))
        {
            if (!Enum.TryParse<MessageType>(val, true, out var messageType) || !Enum.IsDefined(messageType))
                throw new InvalidOperationException($"The CloudEvent '{MessageTypeAttributeName}' attribute has an invalid value.");

            @event.MessageType = messageType;
        }

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, AuthTypeAttributeName, "authtype"), out val))
            @event.UserType = ConvertToAuthenticationType(val);

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, AuthIdAttributeName, "authid"), out val))
            @event.UserId = val;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, TraceParentAttributeName, "traceparent"), out val))
            @event.TraceParent = val;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, TraceStateAttributeName, "tracestate"), out val))
            @event.TraceState = val;

        if (cloudEvent.TryGetExtensionAttribute(GetAttributeName(isNative, TraceBaggageAttributeName, "baggage"), out val) && !string.IsNullOrEmpty(val))
            @event.TraceBaggage = EventBaggage.Parse(val);

        if (cloudEvent.Source is not null)
            @event.Source = cloudEvent.Source;

        if (!string.IsNullOrEmpty(cloudEvent.Type))
            @event.Title = cloudEvent.Type;

        InitializeNameArray();
        if (isNative)
        {
            foreach (var kvp in cloudEvent.GetNativeAttributes())
                @event.SetAttribute(kvp.Key, kvp.Value);
        }
        else
        {
            foreach (var kvp in cloudEvent.GetPopulatedAttributes().Where(x => !_nameArray.Contains(x.Key.Name, StringComparer.OrdinalIgnoreCase)
                && !CloudEventExtensionAttributes.IsReserved(x.Key.Name)
                && !x.Key.Name.Equals(CloudEventExtensionAttributes.DataRefName, StringComparison.OrdinalIgnoreCase)))
                @event.SetAttribute(kvp.Key.Name, kvp.Value);
        }

        if (cloudEvent.GetMessageRepresentation() == MessageRepresentation.Native)
            @event.DataRepresentation = MessageRepresentation.Native;

        return @event;
    }

    /// <summary>
    /// Validates the requested representation and writes the native-representation marker; intentionally non-virtual as <see cref="Publishing.EventPublisherBase"/> uses it as the reference to verify custom formatters.
    /// </summary>
    internal static void WriteRepresentation(EventData source, CloudEvent destination)
    {
        if (!Enum.IsDefined(source.DataRepresentation))
            throw new NotSupportedException("The message representation is not supported.");

        if (source.Attributes.Keys.Any(CloudEventExtensionAttributes.IsReserved))
            throw new InvalidOperationException("CoreEx-owned extension names cannot be supplied through Attributes.");

        if (source.DataRepresentation == MessageRepresentation.Native)
            destination[CloudEventExtensionAttributes.NativeName] = true;
    }

    /// <summary>
    /// Gets the attribute name.
    /// </summary>
    private static string GetAttributeName(bool isNative, string configuredName, string standardName) => isNative ? standardName : configuredName;

    /// <summary>
    /// Applies the specified <paramref name="casing"/> to the <paramref name="value"/> using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    /// <remarks>Used for <see cref="EventData.Title"/> and <see cref="EventData.Source"/> casing specifically, as these are wire-level routing identifiers rather than user-facing display text; see <see cref="TitleCase"/>/<see cref="SourceCase"/>.</remarks>
    [return: NotNullIfNotNull(nameof(value))]
    protected static string? ApplyInvariantCasing(string? value, StringCase casing) => casing switch
    {
        StringCase.Lower => value?.ToLowerInvariant(),
        StringCase.Upper => value?.ToUpperInvariant(),
        StringCase.Title => value is null ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value),
        _ => value
    };

    /// <summary>
    /// Flags that the initialization of the name array is required.
    /// </summary>
    private string SetAndInitializeNameArray(string value)
    {
        _initializeNameArray = true;
        return value.ThrowIfNullOrEmpty();
    }

    /// <summary>
    /// (Re)initializes the name array used for attribute name checking.
    /// </summary>
    private void InitializeNameArray()
    {
        if (!_initializeNameArray)
            return;

        _initializeNameArray = false;
        _nameArray = [.. CloudEventsSpecVersion.Default.AllAttributes.Select(x => x.Name), Partitioning.PartitionKeyAttribute.Name, TraceParentAttributeName, TraceStateAttributeName, TraceBaggageAttributeName, TenantIdAttributeName, DataSchemaVersionAttributeName, AuthTypeAttributeName, AuthIdAttributeName, ReplyToAttributeName, ReplyPartitionKeyAttributeName, MessageTypeAttributeName, CorrelationIdAttributeName, CausationIdAttributeName];
    }

    /// <inheritdoc/>
    public void AddTracing(CloudEvent @event, string? traceParent = null, string? traceState = null, IEnumerable<KeyValuePair<string, string?>>? traceBaggage = null)
    {
        var isNative = @event.GetMessageRepresentation() == MessageRepresentation.Native;
        AddTracing(@event, traceParent, traceState, traceBaggage,
            GetAttributeName(isNative, TraceParentAttributeName, "traceparent"),
            GetAttributeName(isNative, TraceStateAttributeName, "tracestate"),
            GetAttributeName(isNative, TraceBaggageAttributeName, "baggage"));
    }

    /// <summary>
    /// Adds trace attributes using the specified CloudEvents attribute names.
    /// </summary>
    /// <param name="event">The CloudEvent.</param>
    /// <param name="traceParent">The trace parent.</param>
    /// <param name="traceState">The trace state.</param>
    /// <param name="traceBaggage">The trace baggage.</param>
    /// <param name="traceParentAttributeName">The trace parent attribute name.</param>
    /// <param name="traceStateAttributeName">The trace state attribute name.</param>
    /// <param name="traceBaggageAttributeName">The trace baggage attribute name.</param>
    private void AddTracing(CloudEvent @event, string? traceParent, string? traceState, IEnumerable<KeyValuePair<string, string?>>? traceBaggage, string traceParentAttributeName, string traceStateAttributeName, string traceBaggageAttributeName)
    {
        @event.ThrowIfNull();
        if (@event.TryGetExtensionAttribute(traceParentAttributeName, out string _))
            return;

        if (string.IsNullOrEmpty(traceParent) && Activity.Current is not null)
        {
            traceParent = Activity.Current.Id;
            traceState = Activity.Current.TraceStateString;
            if (CaptureBaggage)
                traceBaggage ??= Activity.Current.Baggage;
        }

        if (string.IsNullOrEmpty(traceParent))  
            return;

        string? formattedBaggage = null;
        if (traceBaggage is not null)
        {
            var baggage = default(Baggage);
            foreach (var item in traceBaggage)
                baggage = baggage.SetBaggage(item.Key, item.Value);

            if (baggage.Count > 0)
            {
                var carrier = new Dictionary<string, string?>();
                var ac = Activity.Current?.Context ?? (ActivityContext.TryParse(traceParent, traceState, out var context) ? context : default);
                if (ac != default)
                {
                    _propagator.Inject(new PropagationContext(Activity.Current?.Context ?? ActivityContext.Parse(traceParent, traceState), baggage), carrier, (msg, key, value) => msg[key] = value);
                    carrier.TryGetValue("baggage", out formattedBaggage);
                }
            }
        }

        @event.SetExtensionAttribute(traceParentAttributeName, traceParent);
        @event.SetExtensionAttribute(traceStateAttributeName, traceState);
        @event.SetExtensionAttribute(traceBaggageAttributeName, formattedBaggage);
    }

    /// <summary>
    /// Converts the <see cref="AuthenticationType"/> to a corresponding CloudEvent 'authtype' attribute value.
    /// </summary>
    /// <param name="type">The <see cref="AuthenticationType"/>.</param>
    /// <returns>The corresponding CloudEvent 'authtype' attribute value.</returns>
    protected string? ConvertFromAuthenticationType(AuthenticationType? type) => type switch
    {
        null => null,
        AuthenticationType.Unknown => "unknown",
        AuthenticationType.Unauthenticated => "unauthenticated",
        AuthenticationType.ApplicationUser => "app_user",
        AuthenticationType.AccountUser => "user",
        AuthenticationType.SystemUser => "system",
        _ => throw new InvalidOperationException($"{nameof(AuthenticationType)} of '{type}' is unable to be converted to a corresponding CloudEvent 'authtype' attribute.")
    };

    /// <summary>
    /// Converts the CloudEvent 'authtype' attribute value to a corresponding <see cref="AuthenticationType"/>.
    /// </summary>
    /// <param name="type">The CloudEvent 'authtype' attribute value.</param>
    /// <returns>The corresponding <see cref="AuthenticationType"/>.</returns>
    protected AuthenticationType? ConvertToAuthenticationType(string? type) => type switch
    {
        null => null,
        "unknown" => AuthenticationType.Unknown,
        "unauthenticated" => AuthenticationType.Unauthenticated,
        "app_user" => AuthenticationType.ApplicationUser,
        "user" => AuthenticationType.AccountUser,
        "system" => AuthenticationType.SystemUser,
        _ => throw new InvalidOperationException($"The CloudEvent 'authtype' attribute value of '{type}' is unable to be converted to a corresponding {nameof(AuthenticationType)}.")
    };
}
