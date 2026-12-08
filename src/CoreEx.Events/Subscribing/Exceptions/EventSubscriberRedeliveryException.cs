namespace CoreEx.Events.Subscribing.Exceptions;

/// <summary>
/// Represents a retry outcome that should be left to the transport's redelivery mechanism instead of retried in-process.
/// </summary>
/// <param name="message">The error message.</param>
/// <param name="innerException">The optional inner exception.</param>
/// <remarks>The default Service Bus message retry policy retries <see cref="EventSubscriberRetryException"/> only. A custom transport retry policy may choose to handle this exception differently.</remarks>
public sealed class EventSubscriberRedeliveryException(string? message = null, Exception? innerException = null)
    : Exception(message ?? "The event subscriber requests transport redelivery.", innerException), IEventSubscriberException
{
    /// <inheritdoc/>
    public ErrorHandling ErrorHandling => ErrorHandling.Retry;
}
