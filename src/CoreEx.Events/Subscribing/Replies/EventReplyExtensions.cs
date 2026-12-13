namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Provides reply extension methods for <see cref="EventData"/> (reply attributes and the shared reply factories) and <see cref="EventSubscriberArgs"/> (handler reply results and deferral).
/// </summary>
/// <remarks>The reply metadata is carried using the standard <see cref="EventData.Attributes"/>; with the default <see cref="EventFormatter"/> these are published as CloudEvents extension attributes. The per-delivery reply
/// state is carried using the standard <see cref="EventSubscriberArgs.Properties"/>, demonstrating how a behavior can extend the subscriber pipeline without changing its core types.</remarks>
public static class EventReplyExtensions
{
    private const string ReplyStatePropertyName = "CoreEx.Events.Subscribing.Replies.ReplyState";

    /// <summary>
    /// Gets the reply outcome attribute name.
    /// </summary>
    public const string OutcomeAttributeName = "replyoutcome";

    /// <summary>
    /// Gets the reply error code attribute name.
    /// </summary>
    public const string ErrorCodeAttributeName = "replyerrorcode";

    /// <summary>
    /// Gets the reply error code used where a failure has no known CoreEx error code.
    /// </summary>
    public const string FailedErrorCode = "CommandFailed";

    /// <summary>
    /// Sets the reply outcome attribute.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <param name="outcome">The <see cref="EventReplyOutcome"/>.</param>
    /// <returns>The <see cref="EventData"/> to support fluent-style method-chaining.</returns>
    public static EventData SetReplyOutcome(this EventData @event, EventReplyOutcome outcome) => @event.ThrowIfNull().SetAttribute(OutcomeAttributeName, outcome.ToString().ToLowerInvariant());

    /// <summary>
    /// Sets the reply error code attribute.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <param name="errorCode">The error code.</param>
    /// <returns>The <see cref="EventData"/> to support fluent-style method-chaining.</returns>
    public static EventData SetReplyErrorCode(this EventData @event, string errorCode) => @event.ThrowIfNull().SetAttribute(ErrorCodeAttributeName, errorCode.ThrowIfNullOrEmpty());

    extension(EventData @event)
    {
        /// <summary>
        /// Gets the reply outcome from the attribute; <see langword="null"/> where absent or invalid.
        /// </summary>
        public EventReplyOutcome? ReplyOutcome
            => @event.ThrowIfNull().Attributes.TryGetValue(OutcomeAttributeName, out var value) && Enum.TryParse<EventReplyOutcome>(value?.ToString(), true, out var outcome) && Enum.IsDefined(outcome) ? outcome : null;

        /// <summary>
        /// Gets the reply error code from the attribute; <see langword="null"/> where absent.
        /// </summary>
        public string? ReplyErrorCode => @event.ThrowIfNull().Attributes.TryGetValue(ErrorCodeAttributeName, out var value) ? value?.ToString() : null;

        /// <summary>
        /// Indicates whether the event requests an automatic reply: a non-native <see cref="MessageType.Command"/> with a <see cref="EventData.ReplyTo"/>.
        /// </summary>
        /// <remarks>Handlers rarely need this as <see cref="SetReplyResultData{T}(EventSubscriberArgs, T)"/> and <see cref="SetReplyResultLocation(EventSubscriberArgs, Uri?, string?)"/> are no-ops where a reply is not requested;
        /// use it to avoid computing an expensive reply result.</remarks>
        public bool IsReplyRequested => @event.ThrowIfNull().MessageType == MessageType.Command && @event.DataRepresentation != MessageRepresentation.Native && !string.IsNullOrWhiteSpace(@event.ReplyTo);
    }

    /// <summary>
    /// Sets the result location (published as the reply <see cref="EventData.DataRef"/>) included in a successful reply when the current command requests one.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="resultLocation">The safe result location; <see langword="null"/> clears a previously set location.</param>
    /// <param name="contentType">The optional media type of the referenced result.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the final handler statement.</returns>
    /// <remarks>This is a no-op where the current command does not request a reply (see the <see cref="EventData"/> <c>IsReplyRequested</c> extension property).</remarks>
    /// <exception cref="InvalidOperationException">A result data value has already been set.</exception>
    public static Result SetReplyResultLocation(this EventSubscriberArgs args, Uri? resultLocation, string? contentType = null)
    {
        if (!args.ThrowIfNull().IsReplyRequested)
            return Result.Success;

        var state = GetOrCreateReplyState(args);
        if (resultLocation is null)
        {
            if (state.Result?.DataRef is not null)
                state.Result = null;

            return Result.Success;
        }

        if (state.Result is { DataRef: null })
            throw new InvalidOperationException("A reply result location and inline result data cannot both be set.");

        state.Result = new EventData().WithDataRef(resultLocation, contentType);
        return Result.Success;
    }

    /// <summary>
    /// Sets the result data (published as the reply <see cref="EventData.Data"/>) included in a successful reply when the current command requests one.
    /// </summary>
    /// <typeparam name="T">The result value type.</typeparam>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="value">The value; serialized immediately as per <see cref="EventData.WithValue{T}(T, IEnumerable{string})"/>, including any <see cref="SchemaAttribute"/> data schema and version.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the final handler statement.</returns>
    /// <remarks>This is a no-op, and the <paramref name="value"/> is not serialized, where the current command does not request a reply (see the <see cref="EventData"/> <c>IsReplyRequested</c> extension property).</remarks>
    /// <exception cref="InvalidOperationException">A result location has already been set.</exception>
    public static Result SetReplyResultData<T>(this EventSubscriberArgs args, T? value)
    {
        if (!args.ThrowIfNull().IsReplyRequested)
            return Result.Success;

        var state = GetOrCreateReplyState(args);
        if (state.Result?.DataRef is not null)
            throw new InvalidOperationException("A reply result location and inline result data cannot both be set.");

        state.Result = new EventData().WithValue(value);
        return Result.Success;
    }

    /// <summary>
    /// Sets opaque result data (published as the reply <see cref="EventData.Data"/>) included in a successful reply when the current command requests one.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="data">The byte-exact result payload, including its optional media type.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the final handler statement.</returns>
    /// <remarks>This is a no-op where the current command does not request a reply (see the <see cref="EventData"/> <c>IsReplyRequested</c> extension property).</remarks>
    /// <exception cref="InvalidOperationException">A result location has already been set.</exception>
    public static Result SetReplyResultData(this EventSubscriberArgs args, BinaryData data)
    {
        if (!args.ThrowIfNull().IsReplyRequested)
            return Result.Success;

        var state = GetOrCreateReplyState(args);
        if (state.Result?.DataRef is not null)
            throw new InvalidOperationException("A reply result location and inline result data cannot both be set.");

        state.Result = new EventData().WithData(data);
        return Result.Success;
    }

    /// <summary>
    /// Suppresses the automatic reply for the current command.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    public static void SuppressReply(this EventSubscriberArgs args) => GetOrCreateReplyState(args).IsSuppressed = true;

    /// <summary>
    /// Defers the reply for the current command: the handler takes ownership of sending it later, and the automatic success reply is not sent.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <returns>The <see cref="EventReplyContext"/> to persist with the handler's state; or <see langword="null"/> where the current command does not request a reply (so it can be called unconditionally).</returns>
    /// <remarks>A deferral stands only when the attempt succeeds. Where the attempt fails terminally, the automatic <see cref="EventReplyOutcome.Failed"/> reply is still sent by the <see cref="ReplyToSubscriberBehavior"/>, as the context
    /// was not persisted. Committing the transaction that stores the context must therefore be the handler's final action; any failure after that commit results in both a failure reply and a later deferred reply.
    /// <para>The reply destination is validated using the registered <see cref="IDestinationProvider"/> (where any) so an invalid requester domain is rejected now rather than when the deferred reply is added to a later unit of work.
    /// Later, create the reply with the <see cref="EventData"/> <c>CreateReply</c> or <c>CreateFailedReply</c> extension methods and publish it through the transactional outbox together with the completion state.</para>
    /// <para>Not supported within a tracked operation (see <c>CoreEx.Database.Operations</c>), as completing the operation would misreport the deferred work as finished.</para></remarks>
    /// <exception cref="EventSubscriberDeadLetterException">The requester domain is not a valid reply destination.</exception>
    public static EventReplyContext? DeferReply(this EventSubscriberArgs args)
    {
        if (!args.ThrowIfNull().IsReplyRequested)
            return null;

        var context = EventReplyContext.CreateFrom(args.Event!)!;

        if (ExecutionContext.GetService<IDestinationProvider>() is { } destinationProvider)
        {
            try
            {
                destinationProvider.CreateNew(MessageType.ReplyTo, context.ReplyTo);
            }
            catch (InvalidOperationException ex)
            {
                throw new EventSubscriberDeadLetterException("The command reply destination is invalid; the reply cannot be deferred.", ex);
            }
        }

        GetOrCreateReplyState(args).IsDeferred = true;
        return context;
    }

    extension(EventData)
    {
        /// <summary>
        /// Creates a <see cref="EventReplyOutcome.Succeeded"/> reply from the <see cref="EventReplyContext"/>.
        /// </summary>
        /// <param name="context">The <see cref="EventReplyContext"/>.</param>
        /// <param name="options">The <see cref="EventReplyOptions"/>; defaults to the registered options, or <see cref="EventReplyOptions.Default"/>.</param>
        /// <returns>The reply <see cref="EventData"/>; set any result using <c>WithValue</c>, <c>WithData</c> or <c>WithDataRef</c>.</returns>
        /// <remarks>This is the same factory used for automatic replies, so the title, attributes, routing and metadata are identical. The tenant and correlation come from the <paramref name="context"/>, not the ambient
        /// <see cref="ExecutionContext"/>. Publish through the transactional outbox (for example, <c>IUnitOfWork.Events</c>) together with the completion state; duplicates are possible, so requesters deduplicate by
        /// <see cref="EventData.CausationId"/>.</remarks>
        public static EventData CreateReply(EventReplyContext context, EventReplyOptions? options = null) => CreateReplyCore(context, EventReplyOutcome.Succeeded, null, null, EventReplyOptions.Resolve(options));

        /// <summary>
        /// Creates a <see cref="EventReplyOutcome.Failed"/> reply from the <see cref="EventReplyContext"/> and processing exception.
        /// </summary>
        /// <param name="context">The <see cref="EventReplyContext"/>.</param>
        /// <param name="error">The processing exception; <see langword="null"/> where unknown.</param>
        /// <param name="options">The <see cref="EventReplyOptions"/>; defaults to the registered options, or <see cref="EventReplyOptions.Default"/>.</param>
        /// <returns>The reply <see cref="EventData"/>.</returns>
        /// <remarks>The error code is that of a known (<see cref="IExtendedException.IsError"/>) CoreEx error; otherwise, '<c>CommandFailed</c>'. The data is the <see cref="EventReplyOptions.FailureDetailsFormatter"/> problem details.</remarks>
        public static EventData CreateFailedReply(EventReplyContext context, Exception? error, EventReplyOptions? options = null)
        {
            var resolved = EventReplyOptions.Resolve(options);
            return CreateReplyCore(context, EventReplyOutcome.Failed, EventReplyOptions.GetErrorCode(error), resolved.FailureDetailsFormatter(error), resolved);
        }

        /// <summary>
        /// Creates a <see cref="EventReplyOutcome.Failed"/> reply from the <see cref="EventReplyContext"/> and explicit <see cref="ProblemDetails"/>.
        /// </summary>
        /// <param name="context">The <see cref="EventReplyContext"/>.</param>
        /// <param name="details">The <see cref="ProblemDetails"/> published as the reply data; its <see cref="ProblemDetails.ErrorCode"/> (or '<c>CommandFailed</c>') is the reply error code.</param>
        /// <param name="options">The <see cref="EventReplyOptions"/>; defaults to the registered options, or <see cref="EventReplyOptions.Default"/>.</param>
        /// <returns>The reply <see cref="EventData"/>.</returns>
        /// <remarks>Use where a business failure is determined without an exception; the <paramref name="details"/> are published as-is, so must not contain internal diagnostics.</remarks>
        public static EventData CreateFailedReply(EventReplyContext context, ProblemDetails details, EventReplyOptions? options = null)
            => CreateReplyCore(context, EventReplyOutcome.Failed, details.ThrowIfNull().ErrorCode, details, EventReplyOptions.Resolve(options));
    }

    /// <summary>
    /// Creates the reply; shared by the automatic and deferred reply paths.
    /// </summary>
    private static EventData CreateReplyCore(EventReplyContext context, EventReplyOutcome outcome, string? errorCode, ProblemDetails? details, EventReplyOptions options)
    {
        context.ThrowIfNull();
        var reply = new EventData
        {
            DomainName = context.ReplyTo,
            Entity = "Reply",
            Action = outcome.ToString(),
            Title = options.TitleFormatter(context, outcome),
            Key = context.RequestKey,
            MessageType = MessageType.ReplyTo,
            TenantId = context.TenantId,
            CorrelationId = context.CorrelationId,
            CausationId = context.RequestId,
            PartitionKey = context.PartitionKey
        };

        if (context.Attributes is not null)
        {
            foreach (var kvp in context.Attributes)
            {
                reply.SetAttribute(kvp.Key, kvp.Value);
            }
        }

        reply.SetReplyOutcome(outcome);
        if (outcome == EventReplyOutcome.Failed)
            reply.SetReplyErrorCode(string.IsNullOrEmpty(errorCode) ? FailedErrorCode : errorCode);

        if (details is not null)
            reply.Data = BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(details, JsonDefaults.SerializerOptions), MediaTypeNames.Application.ProblemJson);

        return reply;
    }

    extension(EventSubscriberArgs args)
    {
        /// <summary>
        /// Indicates whether the current command's automatic reply is suppressed.
        /// </summary>
        internal bool IsReplySuppressed => TryGetReplyState(args)?.IsSuppressed ?? false;

        /// <summary>
        /// Indicates whether the current attempt has deferred its reply (see <see cref="DeferReply(EventSubscriberArgs)"/>).
        /// </summary>
        public bool IsReplyDeferred => TryGetReplyState(args)?.IsDeferred ?? false;


        /// <summary>
        /// Indicates whether the current (non-native) event requests an automatic reply.
        /// </summary>
        internal bool IsReplyRequested => !args.IsNative && (args.Event?.IsReplyRequested ?? false);

        /// <summary>
        /// Gets the reply result captured for the current attempt; only the data, data schema, and data reference properties are meaningful.
        /// </summary>
        public EventData? ReplyResult => TryGetReplyState(args)?.Result;
    }

    /// <summary>
    /// Gets the existing reply state for the current attempt, if any.
    /// </summary>
    private static ReplyState? TryGetReplyState(EventSubscriberArgs args)
        => args.ThrowIfNull().Properties.TryGetValue(ReplyStatePropertyName, out var value) && value is ReplyState state && state.AttemptCount == args.AttemptCount ? state : null;

    /// <summary>
    /// Gets the existing reply state or creates and stores a new one.
    /// </summary>
    private static ReplyState GetOrCreateReplyState(EventSubscriberArgs args)
    {
        if (TryGetReplyState(args) is { } state)
            return state;

        state = new ReplyState(args.AttemptCount);
        args.Properties[ReplyStatePropertyName] = state;
        return state;
    }

    /// <summary>
    /// Represents the per-delivery reply state.
    /// </summary>
    private sealed class ReplyState(int attemptCount)
    {
        /// <summary>
        /// Gets the attempt that owns this reply state.
        /// </summary>
        public int AttemptCount { get; } = attemptCount;

        /// <summary>
        /// Gets or sets the captured reply result.
        /// </summary>
        public EventData? Result { get; set; }

        /// <summary>
        /// Gets or sets whether the reply is suppressed.
        /// </summary>
        public bool IsSuppressed { get; set; }

        /// <summary>
        /// Gets or sets whether the reply is deferred.
        /// </summary>
        public bool IsDeferred { get; set; }
    }
}
