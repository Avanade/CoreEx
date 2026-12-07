namespace CoreEx.Events.Subscribing;

/// <summary>
/// Provides <see cref="EventSubscriberBase"/> arguments.
/// </summary>
/// <remarks>Where additional properties are required then leverage the <see cref="Properties"/> dictionary.</remarks>
public sealed class EventSubscriberArgs
{
    private EventSubscriberBase? _owner;
    private Func<string?, CancellationToken, Task>? _operationProgress;
    private string? _operationResultLocation;
    private string? _operationResultData;

    /// <summary>
    /// Gets or sets the owning <see cref="EventSubscriberBase"/>.
    /// </summary>
    /// <remarks>The public setter is immutable.</remarks>
    public EventSubscriberBase? Owner { get => _owner; set => _owner = _owner is null ? value : throw new InvalidOperationException($"The {nameof(Owner)} is immutable."); }

    /// <summary>
    /// Gets the properties <see cref="IDictionary{TKey, TValue}"/>.
    /// </summary>
    public IDictionary<string, object?> Properties { get; } = new Dictionary<string, object?>();

    /// <summary>
    /// Gets or sets the messaging system unique key.
    /// </summary>
    /// <remarks>This is intended to provide a unique key related to the actual underlying messaging system receive/consume. For example, a log-based messaging system, such as Kafka, this may 
    /// be the composition of the topic, partition and offset. And for a AMPQ-based messaging system, such as Azure Service Bus, this may be the composition of the topic (or subscription) and sequence number.
    /// <para>This provides <i>uniqueness</i> beyond the likes of the <see cref="EventData.Id"/> which has no messaging system uniqueness guarantees.</para></remarks>
    public string? MessageUniqueKey { get; set => field = field is null ? value : throw new InvalidOperationException($"The {nameof(MessageUniqueKey)} is immutable."); }

    /// <summary>
    /// Gets the in-process attempt count for the delivery.
    /// </summary>
    /// <remarks>A value of zero indicates the first execution; it is incremented before each in-process retry using the same arguments, regardless of whether behaviors are registered.
    /// Nested receives using the same arguments do not count as retries. Use fresh arguments for each broker delivery; this is not the broker delivery count.</remarks>
    public int AttemptCount { get; internal set; }

    /// <summary>
    /// Gets the corresponding subscribed <see cref="CloudEvent"/> (where applicable).
    /// </summary>
    public CloudEvent? CloudEvent { get; internal set; }

    /// <summary>
    /// Gets the decoded <see cref="EventData"/> for the current attempt; <see langword="null"/> for native messages.
    /// </summary>
    public EventData? Event { get; internal set; }

    /// <summary>
    /// Indicates whether the current attempt is processing a native (non-CloudEvent) message.
    /// </summary>
    public bool IsNative { get; internal set; }

    /// <summary>
    /// Gets the resulting <see cref="Exception"/> where there was an error processing the event.
    /// </summary>
    public Exception? ResultingException { get; internal set; }

    /// <summary>
    /// Gets the resulting <see cref="ErrorHandling"/> where there was a <see cref="ResultingException"/>.
    /// </summary>
    public ErrorHandling? ResultingErrorHandling { get; internal set; }

    /// <summary>
    /// Indicates whether the <see cref="SubscribedManager"/> is being used.
    /// </summary>
    public bool UsesSubscribedManager { get; internal set; }

    /// <summary>
    /// Gets the matched <see cref="SubscribedBase"/> instance where the <see cref="SubscribedManager"/> is being used.
    /// </summary>
    /// <remarks>Where the <see cref="SubscribedManager"/> is not being used then this will always be <see langword="null"/>. Where the <see cref="UsesSubscribedManager"/> is <see langword="true"/>, this will
    /// be the matched <see cref="SubscribedBase"/> instance; and in this case where <see langword="null"/> this indicates that no matching subscriber was found.</remarks>
    public SubscribedBase? Subscriber { get; internal set; }

    /// <summary>
    /// Ensures that the current message is being processed within an active tracked operation.
    /// </summary>
    /// <remarks>Call at the start of a tracked-only handler, before performing business work. Messages without tracked-operation metadata are dead-lettered; messages with tracking metadata but no active operation are requested for broker redelivery.</remarks>
    /// <exception cref="EventSubscriberDeadLetterException">The message is not a tracked operation.</exception>
    /// <exception cref="EventSubscriberRedeliveryException">The message has tracked-operation metadata, but no active operation was established. Ensure <c>DatabaseOperationSubscriberBehavior</c> is configured in the subscriber's behavior pipeline.</exception>
    public void EnsureTrackedOperation()
    {
        if (_operationProgress is not null)
            return;

        if ((Event is not null && OperationMessageMetadata.HasAny(Event)) || (CloudEvent is not null && OperationMessageMetadata.HasAny(CloudEvent)))
            throw new EventSubscriberRedeliveryException("Tracked operation metadata is present, but no active tracked operation was established. Ensure DatabaseOperationSubscriberBehavior is configured in the subscriber's behavior pipeline.");

        throw new EventSubscriberDeadLetterException("This subscriber requires a tracked operation; untracked messages are not accepted.");
    }

    /// <summary>
    /// Sets the application-owned result link for the current tracked operation.
    /// </summary>
    /// <param name="resultLocation">The optional result link.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the final handler statement; it confirms the link was captured for this attempt, not that the operation has completed.</returns>
    /// <remarks>The link is persisted only when the current operation completes successfully; it is discarded on failure, cancellation and retry. It cannot be combined with inline result data. Invalid use is always thrown, never returned as a failed <see cref="Result"/>, so it cannot be silently discarded when the return value is ignored.</remarks>
    /// <exception cref="InvalidOperationException">There is no active claimed operation or a result data value is already set. When no operation is active, call <see cref="EnsureTrackedOperation"/> before business work and configure <c>DatabaseOperationSubscriberBehavior</c> in the subscriber's behavior pipeline.</exception>
    public Result SetOperationResultLocation(string? resultLocation)
    {
        EnsureOperationActive();

        if (resultLocation is not null && _operationResultData is not null)
            throw new InvalidOperationException("A result location and inline result data cannot both be set.");

        _operationResultLocation = OperationCompletion.Succeeded(resultLocation).ResultLocation;
        return Result.Success;
    }

    /// <summary>
    /// Sets the bounded JSON result returned by the generic result endpoint for the current tracked operation.
    /// </summary>
    /// <typeparam name="T">The result value type.</typeparam>
    /// <param name="value">The result value, serialized using the current CoreEx JSON options.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the final handler statement; it confirms the result was captured for this attempt, not that the operation has completed.</returns>
    /// <remarks>The result is persisted only when the current operation completes successfully; it is discarded on failure, cancellation and retry. It cannot be combined with an application-owned result link. Invalid use is always thrown, never returned as a failed <see cref="Result"/>, so it cannot be silently discarded when the return value is ignored.</remarks>
    /// <exception cref="InvalidOperationException">There is no active claimed operation, or a result location has already been set. When no operation is active, call <see cref="EnsureTrackedOperation"/> before business work and configure <c>DatabaseOperationSubscriberBehavior</c> in the subscriber's behavior pipeline.</exception>
    /// <exception cref="ArgumentException">The serialized JSON is invalid or exceeds <see cref="OperationLimits.MaxResultDataLength"/> characters.</exception>
    public Result SetOperationResultData<T>(T? value)
    {
        EnsureOperationActive();

        if (_operationResultLocation is not null)
            throw new InvalidOperationException("A result location and inline result data cannot both be set.");

        _operationResultData = OperationCompletion.Succeeded(resultData: JsonSerializer.Serialize(value, JsonDefaults.SerializerOptions)).ResultData;
        return Result.Success;
    }

    /// <summary>
    /// Updates the user-safe progress text for the current tracked operation.
    /// </summary>
    /// <param name="progress">The optional user-safe progress text; <see langword="null"/> leaves it unchanged.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">There is no active claimed operation. Call <see cref="EnsureTrackedOperation"/> before business work and configure <c>DatabaseOperationSubscriberBehavior</c> in the subscriber's behavior pipeline.</exception>
    public Task SetOperationProgressAsync(string? progress, CancellationToken cancellationToken = default)
        => (_operationProgress ?? throw MissingOperationException())(progress, cancellationToken);

    /// <summary>
    /// Gets the result link captured for the active attempt.
    /// </summary>
    internal string? OperationResultLocation => _operationResultLocation;

    /// <summary>
    /// Gets the JSON result data captured for the active attempt.
    /// </summary>
    internal string? OperationResultData => _operationResultData;

    /// <summary>
    /// Starts an active claimed operation and clears any prior attempt's result link.
    /// </summary>
    internal void BeginOperation(Func<string?, CancellationToken, Task> progress)
    {
        if (_operationProgress is not null)
            throw new InvalidOperationException("An operation is already active for this delivery.");

        _operationResultLocation = null;
        _operationResultData = null;
        _operationProgress = progress.ThrowIfNull();
    }

    /// <summary>
    /// Ends the current operation attempt and discards its result link.
    /// </summary>
    internal void EndOperation()
    {
        _operationProgress = null;
        _operationResultLocation = null;
        _operationResultData = null;
    }

    /// <summary>
    /// Ensures that an operation claim is active before recording operation-scoped state.
    /// </summary>
    private void EnsureOperationActive()
    {
        if (_operationProgress is null)
            throw MissingOperationException();
    }

    /// <summary>
    /// Creates an error that points callers to the tracked-operation guard and behavior configuration.
    /// </summary>
    private static InvalidOperationException MissingOperationException()
        => new("An active tracked operation is required. Call args.EnsureTrackedOperation() before business work and configure DatabaseOperationSubscriberBehavior in the subscriber's behavior pipeline.");

    /// <summary>
    /// Gets or sets the behavior instances resolved for the delivery.
    /// </summary>
    internal ISubscriberBehavior[]? Behaviors { get; set; }

    /// <summary>
    /// Gets or sets the number of behaviors (outermost-first) that participated in the delivery.
    /// </summary>
    internal int ParticipatedCount { get; set; }

    /// <summary>
    /// Indicates whether an attempt has been entered at least once for the delivery.
    /// </summary>
    internal bool AttemptEntered { get; set; }

    /// <summary>
    /// Indicates whether a receive attempt is currently active.
    /// </summary>
    internal bool AttemptActive { get; set; }

    /// <summary>
    /// Indicates whether the behavior pipeline is currently active.
    /// </summary>
    internal bool BehaviorActive { get; set; }

    /// <summary>
    /// Indicates whether the disposition has been notified.
    /// </summary>
    internal bool DispositionNotified { get; set; }
}
