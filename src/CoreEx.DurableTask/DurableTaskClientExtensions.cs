namespace CoreEx.DurableTask;

/// <summary>
/// Provides CoreEx <see cref="DurableTaskClient"/> extension methods.
/// </summary>
public static class DurableTaskClientExtensions
{
    /// <summary>
    /// Gets the orchestration runtime statuses that prevent <see cref="StartIfAbsentAsync{TInput}(DurableTaskClient, TaskName, string, TInput, EventReplyContext?, CancellationToken)"/> from starting a new instance; i.e. every status.
    /// </summary>
    public static IReadOnlyList<OrchestrationRuntimeStatus> AbsentDedupeStatuses { get; } = [.. StartOrchestrationOptionsExtensions.ValidDedupeStatuses];

    /// <summary>
    /// Starts the orchestration with the specified <paramref name="instanceId"/> where an instance with that identifier does not already exist; the input is wrapped with the <see cref="DurableContext"/> envelope created from the
    /// <see cref="ExecutionContext.Current"/>.
    /// </summary>
    /// <typeparam name="TInput">The business input <see cref="Type"/>.</typeparam>
    /// <param name="client">The <see cref="DurableTaskClient"/>.</param>
    /// <param name="orchestratorName">The orchestrator name.</param>
    /// <param name="instanceId">The instance identifier; typically the business key (for example, the order identifier) so that starts are idempotent.</param>
    /// <param name="value">The business input.</param>
    /// <param name="reply">The optional deferred command <see cref="EventReplyContext"/> where the orchestration owns the reply.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where started; otherwise, <see langword="false"/> where an instance (in any status) already exists.</returns>
    /// <remarks>Uses the backend instance-id reuse policy (see <see cref="AbsentDedupeStatuses"/>), so an existing instance is never terminated or replaced. Safe to call from an at-least-once message handler or a retried request.</remarks>
    public static async Task<bool> StartIfAbsentAsync<TInput>(this DurableTaskClient client, TaskName orchestratorName, string instanceId, TInput value, EventReplyContext? reply = null, CancellationToken cancellationToken = default)
    {
        client.ThrowIfNull();
        var input = new DurableInput<TInput> { Context = DurableContext.Create(null, reply), Value = value };
        var options = new StartOrchestrationOptions(instanceId.ThrowIfNullOrEmpty()).WithDedupeStatuses([.. AbsentDedupeStatuses]);

        try
        {
            await client.ScheduleNewOrchestrationInstanceAsync(orchestratorName, input, options, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OrchestrationAlreadyExistsException)
        {
            return false;
        }
    }

    /// <summary>
    /// Raises the external event where the orchestration instance exists and is not in a terminal status.
    /// </summary>
    /// <param name="client">The <see cref="DurableTaskClient"/>.</param>
    /// <param name="instanceId">The instance identifier.</param>
    /// <param name="eventName">The external event name.</param>
    /// <param name="eventPayload">The optional serializable event payload.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where the event was raised; otherwise, <see langword="false"/> where the instance does not exist or has completed, failed or been terminated.</returns>
    /// <remarks>This is best effort: the instance can still reach a terminal status between the status check and the raise, in which case the event is discarded by the backend.</remarks>
    public static async Task<bool> TryRaiseEventAsync(this DurableTaskClient client, string instanceId, string eventName, object? eventPayload = null, CancellationToken cancellationToken = default)
    {
        client.ThrowIfNull();
        var metadata = await client.GetInstanceAsync(instanceId.ThrowIfNullOrEmpty(), false, cancellationToken).ConfigureAwait(false);
        if (metadata is null || metadata.IsCompleted)
            return false;

        await client.RaiseEventAsync(instanceId, eventName.ThrowIfNullOrEmpty(), eventPayload, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Raises the <paramref name="reply"/> on its per-request wait (see <see cref="DurableReply.GetWaitName(string)"/>) where the orchestration instance exists and is not in a terminal status.
    /// </summary>
    /// <param name="client">The <see cref="DurableTaskClient"/>.</param>
    /// <param name="instanceId">The awaiting orchestration instance identifier.</param>
    /// <param name="reply">The <see cref="DurableReply"/>; see <see cref="DurableReply.TryCreate(EventData, out DurableReply?)"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns><see langword="true"/> where the reply was raised; otherwise, <see langword="false"/> where the instance does not exist or has finished (for example, a late duplicate).</returns>
    /// <remarks>This is the composable core of <see cref="DurableReplySubscriber"/>; use it directly from a custom subscriber that needs additional processing. See <see cref="TryRaiseEventAsync"/> for the best-effort semantics.</remarks>
    public static Task<bool> TryRaiseReplyAsync(this DurableTaskClient client, string instanceId, DurableReply reply, CancellationToken cancellationToken = default)
        => client.TryRaiseEventAsync(instanceId, DurableReply.GetWaitName(reply.ThrowIfNull().CausationId), reply, cancellationToken);
}
