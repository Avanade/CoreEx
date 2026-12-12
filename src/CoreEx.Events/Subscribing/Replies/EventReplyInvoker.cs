namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Provides the <see cref="ReplyToSubscriberBehavior"/> invoker; establishes the tracing boundary for each reply publication.
/// </summary>
[InvokerName("CoreEx.Events.Subscribing.Replies.EventReply")]
public sealed class EventReplyInvoker : InvokerBase<ReplyToSubscriberBehavior>
{
    private static EventReplyInvoker? _default;

    /// <summary>
    /// Gets the default <see cref="EventReplyInvoker"/> instance.
    /// </summary>
    public static EventReplyInvoker Default => ExecutionContext.GetService<EventReplyInvoker>() ?? (_default ??= new EventReplyInvoker());
}
