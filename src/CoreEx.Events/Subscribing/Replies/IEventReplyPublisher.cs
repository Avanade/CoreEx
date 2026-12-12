namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Publishes a reply using a transport publisher that is independent of the current handler's publisher.
/// </summary>
public interface IEventReplyPublisher
{
    /// <summary>
    /// Publishes the specified reply.
    /// </summary>
    /// <param name="reply">The reply message.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The asynchronous operation.</returns>
    Task PublishAsync(EventData reply, CancellationToken cancellationToken = default);
}
