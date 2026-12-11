namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Publishes a best-effort terminal reply for commands that request one.
/// </summary>
/// <param name="replyPublisher">The independent reply publisher.</param>
/// <remarks>Replies are sent after the transport settles the request. A reply failure cannot change that settlement; replies can be lost or duplicated when a send has an ambiguous outcome.
/// <para>The reply outcome and any error code are published as the <see cref="EventReplyExtensions.OutcomeAttributeName"/> and <see cref="EventReplyExtensions.ErrorCodeAttributeName"/> attributes; a successful reply's
/// <see cref="EventData.Data"/> (or <see cref="EventData.DataRef"/>) is only the handler's result, so it can be versioned independently.</para></remarks>
public sealed class ReplyToSubscriberBehavior(IEventReplyPublisher replyPublisher) : ISubscriberBehavior
{
    private const string ReplyOutcomeTagName = "reply.outcome";
    private const string ReplyErrorCodeTagName = "reply.error_code";
    private const string ReplyToTagName = "reply.to";
    private const string ReplyCausationIdTagName = "reply.causation_id";

    private readonly IEventReplyPublisher _replyPublisher = replyPublisher.ThrowIfNull();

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

    /// <summary>
    /// Gets or sets the function that creates the reply <see cref="EventData.Title"/> from the request and <see cref="EventReplyOutcome"/>.
    /// </summary>
    /// <remarks>Defaults to <see cref="DefaultTitleFormatter"/>. A <see langword="null"/> result defers to the <see cref="IEventFormatter"/> default title convention.</remarks>
    public Func<EventData, EventReplyOutcome, string?> TitleFormatter { get; set => field = value.ThrowIfNull(); } = DefaultTitleFormatter;

    /// <summary>
    /// Creates the default reply title: the request <see cref="EventData.Title"/> suffixed with '<c>.reply.</c>' and the lowercase outcome; for example, '<c>contoso.products.product.reserve.v1.reply.succeeded</c>'.
    /// </summary>
    /// <param name="request">The request <see cref="EventData"/>.</param>
    /// <param name="outcome">The <see cref="EventReplyOutcome"/>.</param>
    /// <returns>The reply title; or <see langword="null"/> where the request has no title.</returns>
    public static string? DefaultTitleFormatter(EventData request, EventReplyOutcome outcome)
        => string.IsNullOrWhiteSpace(request.ThrowIfNull().Title) ? null : $"{request.Title}.reply.{outcome.ToString().ToLowerInvariant()}";

    /// <inheritdoc/>
    public async Task<Result> InvokeAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, CancellationToken cancellationToken)
    {
        var @event = args.Event;
        if (args.IsNative || @event is not { MessageType: MessageType.Command } || string.IsNullOrWhiteSpace(@event.ReplyTo))
            return await next(cancellationToken).ConfigureAwait(false);

        args.ResetReplyState();
        return await next(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task OnDispositionAsync(EventSubscriberArgs args, SubscriberDisposition disposition, CancellationToken cancellationToken)
    {
        var request = args.Event;
        if (args.IsNative || request is not { MessageType: MessageType.Command } || string.IsNullOrWhiteSpace(request.ReplyTo) || args.IsReplySuppressed)
            return;

        var outcome = GetOutcome(disposition);
        if (outcome is null)
            return;

        var errorCode = outcome == EventReplyOutcome.Failed
            ? disposition.Error is IExtendedException { ErrorCode: { Length: > 0 } code } ? code : "CommandFailed"
            : null;

        var reply = new EventData
        {
            DomainName = request.ReplyTo,
            Entity = "Reply",
            Action = outcome.Value.ToString(),
            Title = TitleFormatter(request, outcome.Value),
            Key = request.Key,
            MessageType = MessageType.ReplyTo,
            TenantId = request.TenantId,
            CorrelationId = request.CorrelationId,
            CausationId = request.Id,
            PartitionKey = request.ReplyPartitionKey ?? request.PartitionKey
        };

        reply.SetReplyOutcome(outcome.Value);
        if (errorCode is not null)
            reply.SetReplyErrorCode(errorCode);

        if (outcome == EventReplyOutcome.Succeeded && args.ReplyResult is { } result)
        {
            reply.Data = result.Data;
            reply.DataSchema = result.DataSchema;
            reply.DataSchemaVersion = result.DataSchemaVersion;
            reply.DataRef = result.DataRef;
            reply.DataRefContentType = result.DataRefContentType;
        }

        using var timeoutSource = new CancellationTokenSource(ReplyTimeout);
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
