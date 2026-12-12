namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Publishes a best-effort terminal reply for commands that request one.
/// </summary>
/// <param name="replyPublisher">The independent reply publisher.</param>
/// <remarks>Replies are sent after the transport settles the request. A reply failure cannot change that settlement; replies can be lost or duplicated when a send has an ambiguous outcome.
/// <para>The reply outcome and any error code are published as the <see cref="EventReplyExtensions.OutcomeAttributeName"/> and <see cref="EventReplyExtensions.ErrorCodeAttributeName"/> attributes; a successful reply's
/// <see cref="EventData.Data"/> (or <see cref="EventData.DataRef"/>) is only the handler's result, so it can be versioned independently. A failure reply's <see cref="EventData.Data"/> is the <see cref="FailureDetailsFormatter"/> problem details.</para></remarks>
public sealed class ReplyToSubscriberBehavior(IEventReplyPublisher replyPublisher) : ISubscriberBehavior
{
    private const string ReplyOutcomeTagName = "reply.outcome";
    private const string ReplyErrorCodeTagName = "reply.error_code";
    private const string ReplyToTagName = "reply.to";
    private const string ReplyCausationIdTagName = "reply.causation_id";

    private readonly IEventReplyPublisher _replyPublisher = replyPublisher.ThrowIfNull();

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

    /// <summary>
    /// Gets or sets the function that creates the failure reply <see cref="ProblemDetails"/> (published as <see cref="EventData.Data"/> with a <see cref="MediaTypeNames.Application.ProblemJson"/> content type) from the processing exception.
    /// </summary>
    /// <remarks>Defaults to <see cref="DefaultFailureDetailsFormatter"/>. A <see langword="null"/> result publishes the failure reply without data.</remarks>
    public Func<Exception?, ProblemDetails?> FailureDetailsFormatter { get; set => field = value.ThrowIfNull(); } = DefaultFailureDetailsFormatter;

    /// <summary>
    /// Creates the default failure reply <see cref="ProblemDetails"/> from the first <see cref="IExtendedException"/> within the processing exception or its inner exceptions.
    /// </summary>
    /// <param name="error">The processing exception; <see langword="null"/> where unknown.</param>
    /// <returns>The <see cref="ProblemDetails"/>.</returns>
    /// <remarks>Mirrors the CoreEx HTTP problem details without the HTTP-specific members: the <see cref="ProblemDetails.Title"/>, <see cref="ProblemDetails.Detail"/>, <see cref="ProblemDetails.Status"/>, <see cref="ProblemDetails.ErrorType"/>,
    /// <see cref="ProblemDetails.ErrorCode"/> and <see cref="IExtendedException.Extensions"/>; plus, for a <see cref="ValidationException"/>, the error messages grouped by property within the <see cref="ProblemDetails.ErrorsKey"/> extension.
    /// <para>Any other exception, or an <see cref="IExtendedException"/> that is not <see cref="IExtendedException.IsError"/> (an unexpected failure), results in the generic <see cref="UnexpectedInternalException"/> message only, so internal diagnostics are never exposed.</para></remarks>
    public static ProblemDetails DefaultFailureDetailsFormatter(Exception? error)
    {
        var extended = GetExtendedException(error);
        if (extended is null || !extended.IsError)
            return new ProblemDetails { Title = new UnexpectedInternalException().Message, Status = (int)System.Net.HttpStatusCode.InternalServerError };

        var details = new ProblemDetails
        {
            Title = extended.Message,
            Detail = extended.Detail,
            Status = (int)extended.StatusCode,
            ErrorType = extended.ErrorType,
            ErrorCode = extended.ErrorCode
        };

        if (extended is ValidationException { Messages.Count: > 0 } vex)
        {
            var errors = vex.Messages.GetMessagesForType(CoreEx.Entities.MessageType.Error)
                .Where(x => x.Property is not null && x.Text is not null)
                .GroupBy(x => x.Property!)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Text!.ToString()!).ToArray());

            if (errors.Count > 0)
                details.Extensions![ProblemDetails.ErrorsKey] = errors;
        }

        if (extended.HasExtensions)
        {
            foreach (var kvp in extended.Extensions)
            {
                details.Extensions!.TryAdd(kvp.Key, kvp.Value);
            }
        }

        return details;
    }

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

        var errorCode = outcome != EventReplyOutcome.Failed ? null : args.IsUnmatched ? NotSubscribedErrorCode : GetErrorCode(disposition.Error) ?? "CommandFailed";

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

        if (outcome == EventReplyOutcome.Failed && (args.IsUnmatched ? new ProblemDetails { Title = "No subscriber matched the command.", ErrorCode = NotSubscribedErrorCode } : FailureDetailsFormatter(disposition.Error)) is { } details)
            reply.Data = BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(details, JsonDefaults.SerializerOptions), MediaTypeNames.Application.ProblemJson);
        else if (outcome == EventReplyOutcome.Succeeded && args.ReplyResult is { } result)
        {
            reply.Data = result.Data;
            reply.DataSchema = result.DataSchema;
            reply.DataSchemaVersion = result.DataSchemaVersion;
            reply.DataRef = result.DataRef;
            reply.DataRefContentType = result.DataRefContentType;
            reply.IsDataOpaque = result.IsDataOpaque;
        }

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

    /// <summary>
    /// Gets the error code where the first <see cref="IExtendedException"/> within the processing exception or its inner exceptions is a known (<see cref="IExtendedException.IsError"/>) error.
    /// </summary>
    /// <remarks>An unexpected extended exception stops the search so that no diagnostic error code from it, or its inner exceptions, is exposed.</remarks>
    private static string? GetErrorCode(Exception? error)
        => GetExtendedException(error) is { IsError: true, ErrorCode: { Length: > 0 } code } ? code : null;

    /// <summary>
    /// Gets the first <see cref="IExtendedException"/> from the processing exception or its inner exceptions.
    /// </summary>
    private static IExtendedException? GetExtendedException(Exception? error)
    {
        while (error is not null)
        {
            if (error is IExtendedException extended)
                return extended;

            error = error.InnerException;
        }

        return null;
    }
}
