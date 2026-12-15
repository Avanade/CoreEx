namespace CoreEx.DurableTask;

/// <summary>
/// Provides CoreEx <see cref="TaskOrchestrationContext"/> extension methods that flow the <see cref="DurableContext"/> envelope and await command replies.
/// </summary>
/// <remarks>These are used by <see cref="CoreExTaskOrchestrator{TInput, TOutput}"/>, and are the equivalent for orchestrators that do not derive from it; for example, an Azure Functions <c>[OrchestrationTrigger]</c> method that reads
/// its <see cref="DurableInput{T}"/> using <see cref="TaskOrchestrationContext.GetInput{T}"/>. The <c>Durable</c> name prefix avoids overload ambiguity with the SDK's own <see cref="TaskOrchestrationContext"/> methods.</remarks>
public static class TaskOrchestrationContextExtensions
{
    /// <summary>
    /// Calls the named activity, wrapping the <paramref name="value"/> with the <paramref name="durableContext"/> envelope.
    /// </summary>
    /// <typeparam name="TValue">The activity business input <see cref="Type"/>.</typeparam>
    /// <typeparam name="TResult">The activity result <see cref="Type"/>.</typeparam>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="name">The activity name.</param>
    /// <param name="durableContext">The <see cref="DurableContext"/> envelope (from the orchestration input).</param>
    /// <param name="value">The activity business input.</param>
    /// <param name="options">The optional <see cref="TaskOptions"/>; for example, the retry policy.</param>
    /// <returns>The activity result.</returns>
    public static Task<TResult> CallDurableActivityAsync<TValue, TResult>(this TaskOrchestrationContext context, TaskName name, DurableContext durableContext, TValue value, TaskOptions? options = null)
        => context.ThrowIfNull().CallActivityAsync<TResult>(name, new DurableInput<TValue> { Context = durableContext, Value = value }, options);

    /// <summary>
    /// Calls the named activity without a result, wrapping the <paramref name="value"/> with the <paramref name="durableContext"/> envelope.
    /// </summary>
    /// <typeparam name="TValue">The activity business input <see cref="Type"/>.</typeparam>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="name">The activity name.</param>
    /// <param name="durableContext">The <see cref="DurableContext"/> envelope (from the orchestration input).</param>
    /// <param name="value">The activity business input.</param>
    /// <param name="options">The optional <see cref="TaskOptions"/>; for example, the retry policy.</param>
    /// <returns>The <see cref="Task"/>.</returns>
    public static Task CallDurableActivityAsync<TValue>(this TaskOrchestrationContext context, TaskName name, DurableContext durableContext, TValue value, TaskOptions? options = null)
        => context.ThrowIfNull().CallActivityAsync(name, new DurableInput<TValue> { Context = durableContext, Value = value }, options);

    /// <summary>
    /// Calls the named sub-orchestration, wrapping the <paramref name="value"/> with the <paramref name="durableContext"/> envelope.
    /// </summary>
    /// <typeparam name="TValue">The sub-orchestration business input <see cref="Type"/>.</typeparam>
    /// <typeparam name="TResult">The sub-orchestration result <see cref="Type"/>.</typeparam>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="name">The orchestrator name.</param>
    /// <param name="durableContext">The <see cref="DurableContext"/> envelope (from the orchestration input).</param>
    /// <param name="value">The sub-orchestration business input.</param>
    /// <param name="options">The optional <see cref="TaskOptions"/>; use <see cref="SubOrchestrationOptions"/> to specify the instance identifier.</param>
    /// <returns>The sub-orchestration result.</returns>
    public static Task<TResult> CallDurableSubOrchestratorAsync<TValue, TResult>(this TaskOrchestrationContext context, TaskName name, DurableContext durableContext, TValue value, TaskOptions? options = null)
        => context.ThrowIfNull().CallSubOrchestratorAsync<TResult>(name, new DurableInput<TValue> { Context = durableContext, Value = value }, options);

    /// <summary>
    /// Creates a new deterministic request identifier to use as the <see cref="EventData.Id"/> of a command that requests a reply.
    /// </summary>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <returns>The replay-safe request identifier.</returns>
    /// <remarks>Pass the identifier to the activity that publishes the command; the reply <see cref="EventData.CausationId"/> will equal it, and it is then awaited using
    /// <see cref="WaitForReplyAsync(TaskOrchestrationContext, string, TimeSpan, CancellationToken)"/>.</remarks>
    public static string NewRequestId(this TaskOrchestrationContext context) => context.ThrowIfNull().NewGuid().ToString();

    /// <summary>
    /// Waits for the reply to the specified request (see <see cref="DurableReply.GetWaitName(string)"/>).
    /// </summary>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="requestId">The request identifier (see <see cref="NewRequestId(TaskOrchestrationContext)"/>).</param>
    /// <param name="timeout">The maximum time to wait; this is a durable timer.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> to cancel the wait; for example, when racing another task.</param>
    /// <returns>The <see cref="DurableReply"/>; or <see langword="null"/> where the <paramref name="timeout"/> elapsed.</returns>
    /// <remarks>Each request has its own wait name, so multiple requests can be awaited concurrently (fan-out) and replies can arrive in any order. A reply raised after the wait has timed out is ignored.
    /// The requester must tolerate duplicate replies; only the first is consumed by the wait.</remarks>
    public static async Task<DurableReply?> WaitForReplyAsync(this TaskOrchestrationContext context, string requestId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try
        {
            // Orchestrator code must resume on the orchestration's synchronization context; ConfigureAwait(false) is intentionally not used.
            return await context.ThrowIfNull().WaitForExternalEvent<DurableReply>(DurableReply.GetWaitName(requestId), timeout, cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
