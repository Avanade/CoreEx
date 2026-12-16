namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Publishes a best-effort terminal reply for commands that request one.
/// </summary>
/// <param name="replyPublisher">The independent reply publisher.</param>
/// <param name="options">The optional <see cref="EventReplyOptions"/>; where <see langword="null"/>, the registered <see cref="EventReplyOptions"/> is resolved from the current <see cref="ExecutionContext"/> (otherwise <see cref="EventReplyOptions.Default"/>), as for deferred replies.</param>
/// <remarks>Replies are sent after the transport settles the request. A reply failure cannot change that settlement; replies can be lost or duplicated when a send has an ambiguous outcome.
/// <para>The reply outcome and any error code are published as the <see cref="EventReplyExtensions.OutcomeAttributeName"/> and <see cref="EventReplyExtensions.ErrorCodeAttributeName"/> attributes; a successful reply's
/// <see cref="EventData.Data"/> (or <see cref="EventData.DataRef"/>) is only the handler's result, so it can be versioned independently. A failure reply's <see cref="EventData.Data"/> is the <see cref="EventReplyOptions.FailureDetailsFormatter"/> problem details.</para>
/// <para>Replies are created using the same factory as deferred replies (the <see cref="EventData"/> <c>CreateReply</c> and <c>CreateFailedReply</c> extension methods). Where a handler defers the reply
/// (see <see cref="EventReplyExtensions.DeferReply(EventSubscriberArgs)"/>), a successful attempt sends no reply; a terminal failure still sends the <see cref="EventReplyOutcome.Failed"/> reply.</para></remarks>
public sealed class ReplyToSubscriberBehavior(IEventReplyPublisher replyPublisher, EventReplyOptions? options = null) : ISubscriberBehavior
{
    private const string ReplyOutcomeTagName = "reply.outcome";
    private const string ReplyErrorCodeTagName = "reply.error_code";
    private const string ReplyToTagName = "reply.to";
    private const string ReplyCausationIdTagName = "reply.causation_id";

    private readonly IEventReplyPublisher _replyPublisher = replyPublisher.ThrowIfNull();

    /// <summary>
    /// Gets the <see cref="EventReplyOptions"/>.
    /// </summary>
    /// <remarks>Where not passed to the constructor, this is resolved per access from the current <see cref="ExecutionContext"/> (otherwise <see cref="EventReplyOptions.Default"/>), consistent with deferred replies.</remarks>
    public EventReplyOptions Options => EventReplyOptions.Resolve(options);

    /// <summary>
    /// Gets the reply <see cref="EventReplyExtensions.ErrorCodeAttributeName"/> used where no subscriber matched the command (see <see cref="EventSubscriberArgs.IsUnmatched"/>).
    /// </summary>
    public const string NotSubscribedErrorCode = "NotSubscribed";

    /// <inheritdoc/>
    /// <remarks>Defaults to <see langword="true"/> so that a command that no subscriber matched receives a <see cref="EventReplyOutcome.Failed"/> reply with the <see cref="NotSubscribedErrorCode"/>; this suits a
    /// receiver dedicated to the domain's own commands, where an unmatched command is a defect (for example, an unsupported version). Set to <see langword="false"/> where the receiver also consumes commands addressed to
    /// other domains (for example, a shared topic), as those are expected to be unmatched.</remarks>
    public bool IncludeUnmatched { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum time allowed to publish a reply; defaults to thirty seconds.
    /// </summary>
    /// <remarks>Bounds how long a reply can occupy the receiver's processing slot. The default allows for cold-start costs (connection, sender link and credential acquisition) on the first reply to a destination.
    /// <para>Must be greater than <see cref="TimeSpan.Zero"/>; otherwise, an <see cref="ArgumentOutOfRangeException"/> is thrown.</para></remarks>
    public TimeSpan ReplyTimeout
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            field = value;
        }
    } = TimeSpan.FromSeconds(30);

    /// <inheritdoc/>
    /// <remarks>The reply is determined from the applied settlement within <see cref="OnDispositionAsync"/>; the receive itself is passed through unchanged.</remarks>
    public Task<Result> InvokeAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, CancellationToken cancellationToken) => next(cancellationToken);

    /// <inheritdoc/>
    public async Task OnDispositionAsync(EventSubscriberArgs args, SubscriberDisposition disposition, CancellationToken cancellationToken)
    {
        var request = args.Event;
        if (!args.IsReplyRequested || request is null || args.IsReplySuppressed || args.ResultingException is EventSubscriberSkipException)
            return;

        var outcome = GetOutcome(disposition);
        if (outcome is null)
            return;

        if (outcome == EventReplyOutcome.Succeeded && args.IsReplyDeferred)
            return;

        if (EventReplyContext.CreateFrom(request) is not { } context)
            return;

        EventData reply;
        if (outcome == EventReplyOutcome.Succeeded)
        {
            reply = EventData.CreateReply(context, Options);
            if (args.ReplyResult is { } result)
            {
                reply.Data = result.Data;
                reply.DataSchema = result.DataSchema;
                reply.DataSchemaVersion = result.DataSchemaVersion;
                reply.DataRef = result.DataRef;
                reply.DataRefContentType = result.DataRefContentType;
                reply.IsDataOpaque = result.IsDataOpaque;
            }
        }
        else
        {
            reply = args.IsUnmatched
                ? EventData.CreateFailedReply(context, new ProblemDetails { Title = "No subscriber matched the command.", ErrorCode = NotSubscribedErrorCode }, Options)
                : EventData.CreateFailedReply(context, disposition.Error, Options);
        }

        var errorCode = reply.ReplyErrorCode;

        using var timeoutSource = new CancellationTokenSource(ReplyTimeout);
        try
        {
            await EventReplyInvoker.Default.InvokeAsync(this, async (tracer, ct) =>
            {
                if (tracer.Activity is not null)
                {
                    tracer.Activity.SetTag(ReplyOutcomeTagName, outcome.Value.ToString());
                    tracer.Activity.SetTag(ReplyErrorCodeTagName, errorCode);
                    tracer.Activity.SetTag(ReplyToTagName, request.ReplyTo);
                    tracer.Activity.SetTag(ReplyCausationIdTagName, request.Id);
                }

                await _replyPublisher.PublishAsync(reply, ct).ConfigureAwait(false);
            }, timeoutSource.Token, nameof(OnDispositionAsync)).ConfigureAwait(false);

            EventSubscriberMetrics.RecordReplySent(outcome.Value);
        }
        catch (Exception ex)
        {
            var errorType = ex is TimeoutException || ex is OperationCanceledException && timeoutSource.IsCancellationRequested
                ? "timeout"
                : ex.GetType().FullName ?? ex.GetType().Name;

            EventSubscriberMetrics.RecordReplyFailed(outcome.Value, errorType);
            throw;
        }
    }

    /// <summary>
    /// Determines whether the applied settlement represents a terminal command outcome.
    /// </summary>
    private static EventReplyOutcome? GetOutcome(SubscriberDisposition disposition)
        => disposition.IsCancelled ? null : disposition.Settlement switch
        {
            SubscriberSettlement.Completed when disposition.Classification is null => EventReplyOutcome.Succeeded,
            SubscriberSettlement.Completed when disposition.Classification is ErrorHandling.CompleteAsSilent or ErrorHandling.CompleteAsInformation or ErrorHandling.CompleteAsWarning or ErrorHandling.CompleteAsError => EventReplyOutcome.Failed,
            SubscriberSettlement.DeadLettered => EventReplyOutcome.Failed,
            _ => null
        };
}
