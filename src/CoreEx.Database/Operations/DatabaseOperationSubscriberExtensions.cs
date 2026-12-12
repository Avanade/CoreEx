namespace CoreEx.Database.Operations;

/// <summary>
/// Provides tracked-operation extensions for <see cref="EventSubscriberArgs"/>.
/// </summary>
/// <remarks>Per-attempt state is stored in <see cref="EventSubscriberArgs.Properties"/> so database operation support extends the subscriber without adding operation-specific state to the Events package.</remarks>
public static class DatabaseOperationSubscriberExtensions
{
    private const string StatePropertyName = "CoreEx.Database.Operations.DatabaseOperationSubscriberState";

    /// <summary>
    /// Ensures that the current message is being processed within an active tracked operation.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <remarks>Call at the start of a tracked-only handler, before performing business work. Messages without tracked-operation metadata are dead-lettered; messages with tracking metadata but no active operation
    /// are requested for broker redelivery.</remarks>
    /// <exception cref="EventSubscriberDeadLetterException">The message is not a tracked operation.</exception>
    /// <exception cref="EventSubscriberRedeliveryException">The message has tracked-operation metadata, but no active operation was established. Ensure
    /// <see cref="DatabaseOperationSubscriberBehavior"/> is configured in the subscriber's behavior pipeline.</exception>
    public static void EnsureTrackedOperation(this EventSubscriberArgs args)
    {
        var state = TryGetState(args);
        if (state?.Progress is not null)
            return;

        if ((args.Event is not null && OperationMessageMetadata.HasAny(args.Event)) || (args.CloudEvent is not null && OperationMessageMetadata.HasAny(args.CloudEvent)))
            throw new EventSubscriberRedeliveryException("Tracked operation metadata is present, but no active tracked operation was established. Ensure DatabaseOperationSubscriberBehavior is configured in the subscriber's behavior pipeline.");

        throw new EventSubscriberDeadLetterException("This subscriber requires a tracked operation; untracked messages are not accepted.");
    }

    /// <summary>
    /// Sets the application-owned result link for the current tracked operation.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="resultLocation">The optional result link; relative or absolute.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the handler's final statement; it confirms the link was captured for this attempt, not that the operation has completed.</returns>
    /// <remarks>The link is persisted only when the current operation completes successfully; it is discarded on failure, cancellation and retry. It cannot be combined with inline result data. Invalid use is always thrown, never returned as a failed
    /// <see cref="Result"/>, so it cannot be silently discarded when the return value is ignored.</remarks>
    /// <exception cref="InvalidOperationException">There is no active claimed operation or a result data value is already set. When no operation is active, call
    /// <see cref="EnsureTrackedOperation(EventSubscriberArgs)"/> before business work and configure <see cref="DatabaseOperationSubscriberBehavior"/> in the subscriber's behavior pipeline.</exception>
    /// <exception cref="ArgumentException">The link exceeds <see cref="OperationLimits.MaxResultLocationLength"/> characters.</exception>
    public static Result SetOperationResultLocation(this EventSubscriberArgs args, Uri? resultLocation)
    {
        var state = GetActiveState(args);
        if (resultLocation is not null && state.ResultData is not null)
            throw new InvalidOperationException("A result location and inline result data cannot both be set.");

        state.ResultLocation = OperationCompletion.Succeeded(resultLocation?.OriginalString).ResultLocation;
        return Result.Success;
    }

    /// <summary>
    /// Sets the bounded JSON result returned by the generic result endpoint for the current tracked operation.
    /// </summary>
    /// <typeparam name="T">The result value type.</typeparam>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="value">The result value, serialized using the current CoreEx JSON options.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the handler's final statement; it confirms the result was captured for this attempt, not that the operation has completed.</returns>
    /// <remarks>The result is persisted only when the current operation completes successfully; it is discarded on failure, cancellation and retry. It cannot be combined with an application-owned result link. Invalid use is always thrown, never returned as a failed
    /// <see cref="Result"/>, so it cannot be silently discarded when the return value is ignored.</remarks>
    /// <exception cref="InvalidOperationException">There is no active claimed operation, or a result location has already been set. When no operation is active, call
    /// <see cref="EnsureTrackedOperation(EventSubscriberArgs)"/> before business work and configure <see cref="DatabaseOperationSubscriberBehavior"/> in the subscriber's behavior pipeline.</exception>
    /// <exception cref="ArgumentException">The serialized JSON is invalid or exceeds <see cref="OperationLimits.MaxResultDataLength"/> characters.</exception>
    public static Result SetOperationResultData<T>(this EventSubscriberArgs args, T? value)
    {
        var state = GetActiveState(args);
        if (state.ResultLocation is not null)
            throw new InvalidOperationException("A result location and inline result data cannot both be set.");

        state.ResultData = OperationCompletion.Succeeded(resultData: JsonSerializer.Serialize(value, JsonDefaults.SerializerOptions)).ResultData;
        return Result.Success;
    }

    /// <summary>
    /// Updates the user-safe progress text for the current tracked operation.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="progress">The optional user-safe progress text; <see langword="null"/> leaves it unchanged.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The asynchronous operation.</returns>
    /// <exception cref="InvalidOperationException">There is no active claimed operation. Call <see cref="EnsureTrackedOperation(EventSubscriberArgs)"/> before business work and configure
    /// <see cref="DatabaseOperationSubscriberBehavior"/> in the subscriber's behavior pipeline.</exception>
    public static Task SetOperationProgressAsync(this EventSubscriberArgs args, string? progress, CancellationToken cancellationToken = default)
        => (GetActiveState(args).Progress ?? throw MissingOperationException())(progress, cancellationToken);

    extension(EventSubscriberArgs args)
    {
        /// <summary>
        /// Indicates whether the current delivery attempt is being processed within an active tracked operation.
        /// </summary>
        /// <remarks>Use within handlers that support both tracked and untracked messages to determine whether the operation result and progress setters may be called; tracked-only handlers should instead call
        /// <see cref="EnsureTrackedOperation(EventSubscriberArgs)"/>. This mirrors the reply <c>IsReplyRequested</c> check, except that the operation setters throw rather than no-op where there is no active operation.</remarks>
        public bool IsTrackedOperation => TryGetState(args) is { Progress: not null };

        /// <summary>
        /// Gets the result link captured for the active attempt.
        /// </summary>
        internal string? OperationResultLocation => TryGetState(args)?.ResultLocation;

        /// <summary>
        /// Gets the JSON result data captured for the active attempt.
        /// </summary>
        internal string? OperationResultData => TryGetState(args)?.ResultData;
    }

    /// <summary>
    /// Starts an active claimed operation and clears any prior attempt's result link.
    /// </summary>
    internal static void BeginOperation(this EventSubscriberArgs args, Func<string?, CancellationToken, Task> progress)
    {
        var state = TryGetState(args);
        if (state?.Progress is not null)
            throw new InvalidOperationException("An operation is already active for this delivery.");

        state ??= new OperationState();
        state.ResultLocation = null;
        state.ResultData = null;
        state.Progress = progress.ThrowIfNull();
        args.Properties[StatePropertyName] = state;
    }

    /// <summary>
    /// Ends the current operation attempt and discards its result link.
    /// </summary>
    internal static void EndOperation(this EventSubscriberArgs args) => args.ThrowIfNull().Properties.Remove(StatePropertyName);

    /// <summary>
    /// Gets state from the argument bag when a tracked operation has been activated.
    /// </summary>
    private static OperationState? TryGetState(EventSubscriberArgs args)
    {
        args.ThrowIfNull();
        if (!args.Properties.TryGetValue(StatePropertyName, out var value))
            return null;

        return value as OperationState
            ?? throw new InvalidOperationException($"The subscriber properties entry '{StatePropertyName}' is reserved for tracked operation state.");
    }

    /// <summary>
    /// Gets state and verifies that a tracked operation is active.
    /// </summary>
    private static OperationState GetActiveState(EventSubscriberArgs args)
        => TryGetState(args) is { Progress: not null } state ? state : throw MissingOperationException();

    /// <summary>
    /// Creates an error that points callers to the tracked-operation guard and behavior configuration.
    /// </summary>
    private static InvalidOperationException MissingOperationException()
        => new("An active tracked operation is required. Call args.EnsureTrackedOperation() before business work and configure DatabaseOperationSubscriberBehavior in the subscriber's behavior pipeline.");

    /// <summary>
    /// Holds the database operation state for one subscriber delivery attempt.
    /// </summary>
    private sealed class OperationState
    {
        /// <summary>
        /// Gets or sets the progress callback while an operation is active.
        /// </summary>
        public Func<string?, CancellationToken, Task>? Progress { get; set; }

        /// <summary>
        /// Gets or sets the result location captured for this attempt.
        /// </summary>
        public string? ResultLocation { get; set; }

        /// <summary>
        /// Gets or sets the result data captured for this attempt.
        /// </summary>
        public string? ResultData { get; set; }
    }
}
