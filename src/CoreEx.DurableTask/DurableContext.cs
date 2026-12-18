namespace CoreEx.DurableTask;

/// <summary>
/// Represents the serializable CoreEx execution envelope that flows from an orchestration start through to each orchestration, sub-orchestration and activity.
/// </summary>
/// <remarks>The Durable Task SDK has no worker middleware, and orchestration tags are not visible to activities, so the trusted <see cref="ExecutionContext"/> metadata travels within the input (see <see cref="DurableInput{T}"/>).
/// This is a persisted contract: the JSON property names are explicit and stable, as the envelope is stored within the orchestration history of in-flight instances.
/// <para>The envelope is created by the starting application (see <see cref="Create(ExecutionContext?, EventReplyContext?)"/>) and is therefore trusted; it is not a substitute for authorization at the start boundary.</para></remarks>
public sealed record DurableContext
{
    /// <summary>
    /// Gets the <see cref="ExecutionContext.CorrelationId"/>.
    /// </summary>
    [JsonPropertyName("correlationId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CorrelationId { get; init => field = Correlation.Validate(value); }

    /// <summary>
    /// Gets the <see cref="ExecutionContext.TenantId"/>.
    /// </summary>
    [JsonPropertyName("tenantId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TenantId { get; init; }

    /// <summary>
    /// Gets the <see cref="ExecutionContext.User"/> <see cref="AuthenticationUser.Type"/>.
    /// </summary>
    [JsonPropertyName("userType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(JsonStringEnumConverter<AuthenticationType>))]
    public AuthenticationType? UserType { get; init; }

    /// <summary>
    /// Gets the <see cref="ExecutionContext.User"/> <see cref="AuthenticationUser.Id"/>.
    /// </summary>
    [JsonPropertyName("userId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UserId { get; init; }

    /// <summary>
    /// Gets the <see cref="ExecutionContext.User"/> <see cref="AuthenticationUser.UserName"/>.
    /// </summary>
    [JsonPropertyName("userName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UserName { get; init; }

    /// <summary>
    /// Gets the deferred command <see cref="EventReplyContext"/> where the orchestration owns the reply to a requester (see <see cref="EventReplyExtensions.DeferReply(EventSubscriberArgs)"/>); otherwise, <see langword="null"/>.
    /// </summary>
    /// <remarks>Create the reply using <see cref="TryCreateReply(EventReplyOptions?)"/> or <c>TryCreateFailedReply</c> within the final activity, and add it to the unit of work together with the completion state.</remarks>
    [JsonPropertyName("reply")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EventReplyContext? Reply { get; init; }

    /// <summary>
    /// Gets the trace context of the most recently received command reply (see <see cref="WithReplyLink(DurableReply?)"/>); activities add it as a span link.
    /// </summary>
    [JsonPropertyName("link")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DurableTraceLink? Link { get; init; }

    /// <summary>
    /// Creates a <see cref="DurableContext"/> from the <paramref name="executionContext"/>.
    /// </summary>
    /// <param name="executionContext">The <see cref="ExecutionContext"/>; defaults to the <see cref="ExecutionContext.Current"/> where it exists.</param>
    /// <param name="reply">The optional deferred command <see cref="EventReplyContext"/>.</param>
    /// <returns>The <see cref="DurableContext"/>.</returns>
    public static DurableContext Create(ExecutionContext? executionContext = null, EventReplyContext? reply = null)
    {
        if (executionContext is null)
            ExecutionContext.TryGetCurrent(out executionContext);

        if (executionContext is null)
            return new DurableContext { Reply = reply };

        return new DurableContext
        {
            CorrelationId = executionContext.CorrelationId,
            TenantId = executionContext.TenantId,
            UserType = executionContext.User.Type,
            UserId = executionContext.User.Id,
            UserName = executionContext.User.UserName,
            Reply = reply
        };
    }

    /// <summary>
    /// Applies the envelope to the <paramref name="executionContext"/>.
    /// </summary>
    /// <param name="executionContext">The <see cref="ExecutionContext"/>.</param>
    /// <remarks>The <see cref="ExecutionContext.CorrelationId"/> and <see cref="ExecutionContext.TenantId"/> are always replaced, including absence; the <see cref="ExecutionContext.User"/> is replaced only where a <see cref="UserName"/> is present.</remarks>
    public void ApplyTo(ExecutionContext executionContext)
    {
        executionContext.ThrowIfNull();
        executionContext.CorrelationId = CorrelationId;
        executionContext.TenantId = TenantId;
        if (!string.IsNullOrEmpty(UserName))
            executionContext.User = new AuthenticationUser { Type = UserType ?? AuthenticationType.Unknown, Id = UserId, UserName = UserName };
    }

    /// <summary>
    /// Creates a copy of the envelope linked to the received <paramref name="reply"/>'s trace context, so that subsequently called activities add a span link to the trace that produced the reply.
    /// </summary>
    /// <param name="reply">The received <see cref="DurableReply"/>; the envelope is returned unchanged where <see langword="null"/> (for example, timed out) or the reply has no trace context.</param>
    /// <returns>The linked <see cref="DurableContext"/>.</returns>
    /// <remarks>This is deterministic (the reply is replayed from history) and is applied automatically by <see cref="CoreExTaskOrchestrator{TInput, TOutput}"/> when awaiting a reply; orchestrators that do not derive
    /// from the base pass the result to subsequent <see cref="TaskOrchestrationContextExtensions"/> activity calls. The link never changes the activity's parent; the orchestration hierarchy is preserved.</remarks>
    public DurableContext WithReplyLink(DurableReply? reply) => string.IsNullOrEmpty(reply?.TraceParent) ? this : this with { Link = new DurableTraceLink { TraceParent = reply.TraceParent, TraceState = reply.TraceState } };

    /// <summary>
    /// Establishes the <paramref name="executionContext"/> for an activity invocation: makes it the <see cref="ExecutionContext.Current"/>, applies the envelope (see <see cref="ApplyTo(ExecutionContext)"/>), and adds the correlation to the
    /// current trace span and logging scope.
    /// </summary>
    /// <param name="executionContext">The scoped <see cref="ExecutionContext"/> for the activity invocation.</param>
    /// <param name="logger">The optional <see cref="ILogger"/> used to begin the correlation logging scope; defaults to a logger created from the <paramref name="executionContext"/> services.</param>
    /// <returns>The scope to dispose when the activity completes; this ends the correlation logging scope and restores the previously current <see cref="ExecutionContext"/> (see <see cref="ExecutionContext.BeginCurrent(ExecutionContext)"/>).</returns>
    /// <remarks>This is used by <see cref="CoreExTaskActivity{TInput, TOutput}"/>, and is the equivalent for activities that do not derive from it; for example, an Azure Functions <c>[ActivityTrigger]</c> method:
    /// <code>using var scope = input.Context.BeginActivityScope(_executionContext);</code>
    /// <para>A different, previously current <see cref="ExecutionContext"/> (for example, of a parent DI scope) is replaced for the activity but never disposed; its lifetime remains with its owner.</para></remarks>
    public IDisposable BeginActivityScope(ExecutionContext executionContext, ILogger? logger = null)
    {
        executionContext.ThrowIfNull();
        var currentScope = ExecutionContext.BeginCurrent(executionContext);
        ApplyTo(executionContext);
        Link?.AddTo(Activity.Current);

        if (!Correlation.IsEnabled())
            return currentScope;

        Activity.Current?.SetTag(Correlation.ActivityTagName, executionContext.CorrelationId);
        return new ActivityScope(Correlation.BeginScope(logger ?? executionContext.ServiceProvider?.GetService<ILoggerFactory>()?.CreateLogger<DurableContext>()), currentScope);
    }

    /// <summary>
    /// Creates a <see cref="EventReplyOutcome.Succeeded"/> reply where a <see cref="Reply"/> context exists.
    /// </summary>
    /// <param name="options">The optional <see cref="EventReplyOptions"/>.</param>
    /// <returns>The reply <see cref="EventData"/>; otherwise, <see langword="null"/> where no reply was requested (so it can be called unconditionally).</returns>
    /// <remarks>See the <see cref="EventData"/> <c>CreateReply</c> extension method.</remarks>
    public EventData? TryCreateReply(EventReplyOptions? options = null) => Reply is null ? null : EventData.CreateReply(Reply, options);

    /// <summary>
    /// Creates a <see cref="EventReplyOutcome.Failed"/> reply from the processing exception where a <see cref="Reply"/> context exists.
    /// </summary>
    /// <param name="error">The processing exception; <see langword="null"/> where unknown.</param>
    /// <param name="options">The optional <see cref="EventReplyOptions"/>.</param>
    /// <returns>The reply <see cref="EventData"/>; otherwise, <see langword="null"/> where no reply was requested (so it can be called unconditionally).</returns>
    /// <remarks>See the <see cref="EventData"/> <c>CreateFailedReply</c> extension method.</remarks>
    public EventData? TryCreateFailedReply(Exception? error, EventReplyOptions? options = null) => Reply is null ? null : EventData.CreateFailedReply(Reply, error, options);

    /// <summary>
    /// Creates a <see cref="EventReplyOutcome.Failed"/> reply from the explicit <see cref="ProblemDetails"/> where a <see cref="Reply"/> context exists.
    /// </summary>
    /// <param name="details">The <see cref="ProblemDetails"/> published as the reply data.</param>
    /// <param name="options">The optional <see cref="EventReplyOptions"/>.</param>
    /// <returns>The reply <see cref="EventData"/>; otherwise, <see langword="null"/> where no reply was requested (so it can be called unconditionally).</returns>
    /// <remarks>See the <see cref="EventData"/> <c>CreateFailedReply</c> extension method.</remarks>
    public EventData? TryCreateFailedReply(ProblemDetails details, EventReplyOptions? options = null) => Reply is null ? null : EventData.CreateFailedReply(Reply, details, options);

    /// <summary>
    /// Ends the correlation logging scope and then restores the previously current <see cref="ExecutionContext"/>.
    /// </summary>
    /// <param name="loggingScope">The optional correlation logging scope.</param>
    /// <param name="currentScope">The current <see cref="ExecutionContext"/> scope.</param>
    private sealed class ActivityScope(IDisposable? loggingScope, IDisposable currentScope) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose()
        {
            try
            {
                loggingScope?.Dispose();
            }
            finally
            {
                currentScope.Dispose();
            }
        }
    }
}
