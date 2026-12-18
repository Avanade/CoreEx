namespace CoreEx.DurableTask;

/// <summary>
/// Provides the base for a CoreEx orchestration whose input carries the <see cref="CoreEx.DurableTask.DurableContext"/> envelope (see <see cref="DurableInput{T}"/>).
/// </summary>
/// <typeparam name="TInput">The business input <see cref="Type"/>.</typeparam>
/// <typeparam name="TOutput">The output <see cref="Type"/>.</typeparam>
/// <remarks>Implement <see cref="OnRunAsync(TaskOrchestrationContext, TInput)"/>; use the protected helpers (which delegate to <see cref="TaskOrchestrationContextExtensions"/>) to call activities and sub-orchestrations so the envelope flows automatically. Orchestrator code must remain deterministic: do not access
/// the <see cref="ExecutionContext"/>, services, the clock, or I/O, and do not use <c>ConfigureAwait(false)</c>; perform that work within activities (see <see cref="CoreExTaskActivity{TInput, TOutput}"/>). Log using the replay-safe <see cref="Logger"/>.
/// <para>A command sent by an activity that requests a reply is awaited using <see cref="WaitForReplyAsync(TaskOrchestrationContext, string, TimeSpan, CancellationToken)"/> with the request identifier created by
/// <see cref="NewRequestId(TaskOrchestrationContext)"/>.</para></remarks>
public abstract class CoreExTaskOrchestrator<TInput, TOutput> : TaskOrchestrator<DurableInput<TInput>, TOutput>
{
    // Execution state is async-local, not instance state: a host may reuse a single orchestrator instance across concurrent executions (for example, the Azure Functions source-generated trigger uses a singleton).
    private readonly AsyncLocal<ExecutionState?> _state = new();

    /// <summary>
    /// Gets the <see cref="CoreEx.DurableTask.DurableContext"/> envelope for the current execution.
    /// </summary>
    protected DurableContext DurableContext => _state.Value?.DurableContext ?? throw new InvalidOperationException("The DurableContext is only available during orchestration execution.");

    /// <summary>
    /// Gets the replay-safe <see cref="ILogger"/> (see <see cref="TaskOrchestrationContext.CreateReplaySafeLogger(Type)"/>) for the current execution; writes only when the orchestration is not replaying.
    /// </summary>
    /// <remarks>Always log from orchestrator code using this logger; an injected <see cref="ILogger"/> would write again on every replay.</remarks>
    protected ILogger Logger => _state.Value?.Logger ?? throw new InvalidOperationException("The Logger is only available during orchestration execution.");

    /// <inheritdoc/>
    public sealed override async Task<TOutput> RunAsync(TaskOrchestrationContext context, DurableInput<TInput> input)
    {
        // Setting the async-local within this async method scopes it to this execution's flow; ConfigureAwait(false) is intentionally not used.
        _state.Value = new ExecutionState { DurableContext = input.ThrowIfNull().Context, Logger = context.ThrowIfNull().CreateReplaySafeLogger(GetType()) };
        return await OnRunAsync(context, input.Value);
    }

    /// <summary>
    /// Executes the orchestration logic.
    /// </summary>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="input">The business input.</param>
    /// <returns>The output.</returns>
    protected abstract Task<TOutput> OnRunAsync(TaskOrchestrationContext context, TInput input);

    /// <summary>
    /// Calls the named activity, wrapping the <paramref name="value"/> with the <see cref="DurableContext"/> envelope.
    /// </summary>
    /// <typeparam name="TValue">The activity business input <see cref="Type"/>.</typeparam>
    /// <typeparam name="TResult">The activity result <see cref="Type"/>.</typeparam>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="name">The activity name.</param>
    /// <param name="value">The activity business input.</param>
    /// <param name="options">The optional <see cref="TaskOptions"/>; for example, the retry policy.</param>
    /// <returns>The activity result.</returns>
    protected Task<TResult> CallActivityAsync<TValue, TResult>(TaskOrchestrationContext context, TaskName name, TValue value, TaskOptions? options = null)
        => context.CallDurableActivityAsync<TValue, TResult>(name, DurableContext, value, options);

    /// <summary>
    /// Calls the named activity without a result, wrapping the <paramref name="value"/> with the <see cref="DurableContext"/> envelope.
    /// </summary>
    /// <typeparam name="TValue">The activity business input <see cref="Type"/>.</typeparam>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="name">The activity name.</param>
    /// <param name="value">The activity business input.</param>
    /// <param name="options">The optional <see cref="TaskOptions"/>; for example, the retry policy.</param>
    /// <returns>The <see cref="Task"/>.</returns>
    protected Task CallActivityAsync<TValue>(TaskOrchestrationContext context, TaskName name, TValue value, TaskOptions? options = null)
        => context.CallDurableActivityAsync(name, DurableContext, value, options);

    /// <summary>
    /// Calls the named sub-orchestration, wrapping the <paramref name="value"/> with the <see cref="DurableContext"/> envelope.
    /// </summary>
    /// <typeparam name="TValue">The sub-orchestration business input <see cref="Type"/>.</typeparam>
    /// <typeparam name="TResult">The sub-orchestration result <see cref="Type"/>.</typeparam>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="name">The orchestrator name.</param>
    /// <param name="value">The sub-orchestration business input.</param>
    /// <param name="options">The optional <see cref="TaskOptions"/>; use <see cref="SubOrchestrationOptions"/> to specify the instance identifier.</param>
    /// <returns>The sub-orchestration result.</returns>
    protected Task<TResult> CallSubOrchestratorAsync<TValue, TResult>(TaskOrchestrationContext context, TaskName name, TValue value, TaskOptions? options = null)
        => context.CallDurableSubOrchestratorAsync<TValue, TResult>(name, DurableContext, value, options);

    /// <summary>
    /// Creates a new deterministic request identifier to use as the <see cref="EventData.Id"/> of a command that requests a reply.
    /// </summary>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <returns>The replay-safe request identifier.</returns>
    /// <remarks>Pass the identifier to the activity that publishes the command; the reply <see cref="EventData.CausationId"/> will equal it, and it is then awaited using
    /// <see cref="WaitForReplyAsync(TaskOrchestrationContext, string, TimeSpan, CancellationToken)"/>.</remarks>
    protected static string NewRequestId(TaskOrchestrationContext context) => context.NewRequestId();

    /// <summary>
    /// Waits for the reply to the specified request (see <see cref="DurableReply.GetWaitName(string)"/>).
    /// </summary>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <param name="requestId">The request identifier (see <see cref="NewRequestId(TaskOrchestrationContext)"/>).</param>
    /// <param name="timeout">The maximum time to wait; this is a durable timer.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/> to cancel the wait; for example, when racing another task.</param>
    /// <returns>The <see cref="DurableReply"/>; or <see langword="null"/> where the <paramref name="timeout"/> elapsed.</returns>
    /// <remarks>Each request has its own wait name, so multiple requests can be awaited concurrently (fan-out) and replies can arrive in any order. A reply raised after the wait has timed out is ignored.
    /// The requester must tolerate duplicate replies; only the first is consumed by the wait.
    /// <para>A received reply's trace context is added to the <see cref="DurableContext"/> (see <see cref="DurableContext.WithReplyLink(DurableReply?)"/>), so subsequently called activities are linked to the trace that produced it.</para></remarks>
    protected async Task<DurableReply?> WaitForReplyAsync(TaskOrchestrationContext context, string requestId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        // Orchestrator code must resume on the orchestration's synchronization context; ConfigureAwait(false) is intentionally not used.
        var reply = await context.WaitForReplyAsync(requestId, timeout, cancellationToken);
        var state = _state.Value ?? throw new InvalidOperationException("WaitForReplyAsync is only available during orchestration execution.");
        state.DurableContext = state.DurableContext.WithReplyLink(reply);
        return reply;
    }

    /// <summary>
    /// Represents the per-execution state.
    /// </summary>
    /// <remarks>Mutable rather than replaced, as an async-local value set within an awaited helper does not flow back to its caller.</remarks>
    private sealed class ExecutionState
    {
        /// <summary>
        /// Gets or sets the <see cref="CoreEx.DurableTask.DurableContext"/> envelope.
        /// </summary>
        public required DurableContext DurableContext { get; set; }

        /// <summary>
        /// Gets the replay-safe <see cref="ILogger"/>.
        /// </summary>
        public required ILogger Logger { get; init; }
    }
}
