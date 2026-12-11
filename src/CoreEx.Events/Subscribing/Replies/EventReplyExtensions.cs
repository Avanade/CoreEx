namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Provides reply extension methods for <see cref="EventData"/> (reply attributes) and <see cref="EventSubscriberArgs"/> (handler reply results).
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
    /// Sets the reply outcome attribute.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <param name="outcome">The <see cref="EventReplyOutcome"/>.</param>
    /// <returns>The <see cref="EventData"/> to support fluent-style method-chaining.</returns>
    public static EventData SetReplyOutcome(this EventData @event, EventReplyOutcome outcome) => @event.ThrowIfNull().SetAttribute(OutcomeAttributeName, outcome.ToString().ToLowerInvariant());

    /// <summary>
    /// Gets the reply outcome from the attribute.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <returns>The <see cref="EventReplyOutcome"/> where present and valid; otherwise, <see langword="null"/>.</returns>
    public static EventReplyOutcome? GetReplyOutcome(this EventData @event)
        => @event.ThrowIfNull().Attributes.TryGetValue(OutcomeAttributeName, out var value) && Enum.TryParse<EventReplyOutcome>(value?.ToString(), true, out var outcome) && Enum.IsDefined(outcome) ? outcome : null;

    /// <summary>
    /// Sets the reply error code attribute.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <param name="errorCode">The error code.</param>
    /// <returns>The <see cref="EventData"/> to support fluent-style method-chaining.</returns>
    public static EventData SetReplyErrorCode(this EventData @event, string errorCode) => @event.ThrowIfNull().SetAttribute(ErrorCodeAttributeName, errorCode.ThrowIfNullOrEmpty());

    /// <summary>
    /// Gets the reply error code from the attribute.
    /// </summary>
    /// <param name="event">The reply <see cref="EventData"/>.</param>
    /// <returns>The error code where present; otherwise, <see langword="null"/>.</returns>
    public static string? GetReplyErrorCode(this EventData @event) => @event.ThrowIfNull().Attributes.TryGetValue(ErrorCodeAttributeName, out var value) ? value?.ToString() : null;

    /// <summary>
    /// Sets the result location (published as the reply <see cref="EventData.DataRef"/>) included in a successful reply when the current command requests one.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    /// <param name="resultLocation">The safe result location; <see langword="null"/> clears a previously set location.</param>
    /// <param name="contentType">The optional media type of the referenced result.</param>
    /// <returns><see cref="Result.Success"/> so the call can be returned as the final handler statement.</returns>
    /// <exception cref="InvalidOperationException">A result data value has already been set.</exception>
    public static Result SetReplyResultLocation(this EventSubscriberArgs args, Uri? resultLocation, string? contentType = null)
    {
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
    /// <exception cref="InvalidOperationException">A result location has already been set.</exception>
    public static Result SetReplyResultData<T>(this EventSubscriberArgs args, T? value)
    {
        var state = GetOrCreateReplyState(args);
        if (state.Result?.DataRef is not null)
            throw new InvalidOperationException("A reply result location and inline result data cannot both be set.");

        state.Result = new EventData().WithValue(value);
        return Result.Success;
    }

    /// <summary>
    /// Suppresses the automatic reply for the current command.
    /// </summary>
    /// <param name="args">The <see cref="EventSubscriberArgs"/>.</param>
    public static void SuppressReply(this EventSubscriberArgs args) => GetOrCreateReplyState(args).IsSuppressed = true;

    extension(EventSubscriberArgs args)
    {
        /// <summary>
        /// Indicates whether the current command's automatic reply is suppressed.
        /// </summary>
        internal bool IsReplySuppressed => TryGetReplyState(args)?.IsSuppressed ?? false;

        /// <summary>
        /// Gets the reply result captured for the current attempt; only the data, data schema, and data reference properties are meaningful.
        /// </summary>
        internal EventData? ReplyResult => TryGetReplyState(args)?.Result;
    }

    /// <summary>
    /// Clears reply state before processing a new attempt.
    /// </summary>
    internal static void ResetReplyState(this EventSubscriberArgs args) => args.ThrowIfNull().Properties.Remove(ReplyStatePropertyName);

    /// <summary>
    /// Gets the existing reply state, if any.
    /// </summary>
    private static ReplyState? TryGetReplyState(EventSubscriberArgs args) => args.ThrowIfNull().Properties.TryGetValue(ReplyStatePropertyName, out var value) ? value as ReplyState : null;

    /// <summary>
    /// Gets the existing reply state or creates and stores a new one.
    /// </summary>
    private static ReplyState GetOrCreateReplyState(EventSubscriberArgs args)
    {
        if (TryGetReplyState(args) is { } state)
            return state;

        state = new ReplyState();
        args.Properties[ReplyStatePropertyName] = state;
        return state;
    }

    /// <summary>
    /// Represents the per-delivery reply state.
    /// </summary>
    private sealed class ReplyState
    {
        /// <summary>
        /// Gets or sets the captured reply result.
        /// </summary>
        public EventData? Result { get; set; }

        /// <summary>
        /// Gets or sets whether the reply is suppressed.
        /// </summary>
        public bool IsSuppressed { get; set; }
    }
}
