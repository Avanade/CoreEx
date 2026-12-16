namespace CoreEx.DurableTask;

/// <summary>
/// Provides the base for a subscriber that receives command replies and raises each as a <see cref="DurableReply"/> external event on the awaiting orchestration instance.
/// </summary>
/// <param name="client">The <see cref="DurableTaskClient"/>.</param>
/// <remarks>Derive and add a <see cref="SubscribeAttribute"/> matching the reply titles; for example, <c>[Subscribe("contoso.products.allocate.reply.*")]</c>. The orchestration instance identifier defaults to the reply <see cref="EventData.Key"/>
/// (i.e. the request key), so send the command with the instance identifier as its key or override <see cref="GetInstanceId(EventData)"/>. The wait name is per request (see <see cref="DurableReply.GetWaitName(string)"/>).
/// <para>A reply for an instance that does not exist or has already finished is completed without error and logged; for example, a late duplicate. An event that is not a valid reply, or has no instance identifier, is dead-lettered.</para>
/// <para>Where additional processing is required, derive a custom <see cref="SubscribedBase"/> and compose <see cref="DurableReply.TryCreate(EventData, out DurableReply?)"/> and
/// <see cref="DurableTaskClientExtensions.TryRaiseReplyAsync(DurableTaskClient, string, DurableReply, CancellationToken)"/> instead.</para></remarks>
public abstract class DurableReplySubscriber(DurableTaskClient client) : SubscribedBase
{
    private readonly DurableTaskClient _client = client.ThrowIfNull();

    /// <inheritdoc/>
    protected sealed override async Task<Result> OnReceiveAsync(EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        if (!DurableReply.TryCreate(@event, out var reply))
            throw new EventSubscriberDeadLetterException("The event is not a valid command reply; a causation identifier and reply outcome are required.");

        var instanceId = GetInstanceId(@event);
        if (string.IsNullOrEmpty(instanceId))
            throw new EventSubscriberDeadLetterException("The command reply has no orchestration instance identifier.");

        if (!await _client.TryRaiseReplyAsync(instanceId, reply, cancellationToken).ConfigureAwait(false))
        {
            var logger = ExecutionContext.GetService<ILogger<DurableReplySubscriber>>();
            if (logger is not null && logger.IsEnabled(LogLevel.Information))
                logger.LogInformation("Command reply for request '{RequestId}' was ignored as orchestration instance '{InstanceId}' does not exist or has finished.", reply.CausationId, instanceId);
        }
        return Result.Success;
    }

    /// <summary>
    /// Gets the orchestration instance identifier for the <paramref name="reply"/>.
    /// </summary>
    /// <param name="reply">The reply <see cref="EventData"/>.</param>
    /// <returns>The instance identifier; defaults to the reply <see cref="EventData.Key"/>.</returns>
    protected virtual string? GetInstanceId(EventData reply) => reply.ThrowIfNull().Key;
}
