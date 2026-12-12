namespace CoreEx.Events.Subscribing.Replies;

/// <summary>
/// Publishes replies through the registered keyed <see cref="IEventPublisher"/> within a fresh <see cref="ExecutionContext"/> scope.
/// </summary>
/// <param name="serviceProvider">The root <see cref="IServiceProvider"/> from which to create each reply scope.</param>
/// <param name="serviceKey">The keyed <see cref="IEventPublisher"/> service key; this should identify a broker publisher rather than a transactional outbox publisher.</param>
/// <remarks>Each reply is published using <see cref="ExecutionContext.RunScopedInheritedAsync(IServiceProvider, Func{ExecutionContext, CancellationToken, Task}, Action{ExecutionContext?, ExecutionContext}?, CancellationToken)"/>, so approved metadata from the ambient
/// <see cref="ExecutionContext"/>, including tenant, is inherited; tenant consistency is enforced at the subscriber boundary (see <c>EventSubscriberBase.TenantIdMismatchHandling</c>). A valid reply correlation overrides the inherited value; invalid legacy correlation remains on the reply envelope but clears the child context value. The caller's context is restored afterwards.
/// <para>Requires the <see cref="ExecutionContext"/> to be registered (see <c>AddExecutionContext</c>).</para></remarks>
public sealed class EventReplyPublisher(IServiceProvider serviceProvider, string serviceKey) : IEventReplyPublisher
{
    private readonly IServiceProvider _serviceProvider = serviceProvider.ThrowIfNull();
    private readonly string _serviceKey = serviceKey.ThrowIfNullOrEmpty();

    /// <summary>
    /// Gets the keyed <see cref="IEventPublisher"/> service key.
    /// </summary>
    public string ServiceKey => _serviceKey;

    /// <inheritdoc/>
    public Task PublishAsync(EventData reply, CancellationToken cancellationToken = default)
    {
        reply.ThrowIfNull();
        return ExecutionContext.RunScopedInheritedAsync(_serviceProvider, async (context, ct) =>
        {
            var publisher = context.ServiceProvider.ThrowIfNull().GetRequiredKeyedService<IEventPublisher>(_serviceKey);
            publisher.Add(reply);
            await publisher.PublishAsync(ct).ConfigureAwait(false);
        }, (_, context) => context.CorrelationId = Correlation.IsValid(reply.CorrelationId) ? reply.CorrelationId : null, cancellationToken);
    }
}
