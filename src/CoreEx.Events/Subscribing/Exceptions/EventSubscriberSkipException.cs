namespace CoreEx.Events.Subscribing.Exceptions;

/// <summary>
/// Represents an intentional subscriber skip (see <see cref="SubscriberBehaviorResult.Skip"/>) that completes the message without the skip itself being a processing failure.
/// </summary>
/// <param name="message">The reason.</param>
/// <param name="errorHandling">The <c>CompleteAs*</c> <see cref="ErrorHandling"/>.</param>
/// <remarks>This is an internal exception that is classified identically to its <see cref="EventSubscriberReceiveException"/> base; its distinct type enables downstream behaviors (for example replies) to differentiate a skip from a failure.</remarks>
internal sealed class EventSubscriberSkipException(string message, ErrorHandling errorHandling) : EventSubscriberReceiveException(message, errorHandling);
