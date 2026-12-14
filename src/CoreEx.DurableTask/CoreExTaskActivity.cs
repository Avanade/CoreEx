namespace CoreEx.DurableTask;

/// <summary>
/// Provides the base for a CoreEx activity that establishes the <see cref="ExecutionContext"/> from the <see cref="CoreEx.DurableTask.DurableContext"/> envelope (see <see cref="DurableInput{T}"/>) before executing.
/// </summary>
/// <typeparam name="TInput">The business input <see cref="Type"/>.</typeparam>
/// <typeparam name="TOutput">The output <see cref="Type"/>.</typeparam>
/// <param name="executionContext">The scoped <see cref="ExecutionContext"/> (see <c>AddExecutionContext</c>) for the activity invocation.</param>
/// <remarks>The Durable Task SDK has no worker middleware; the activity is created within its own DI scope, so the scoped <see cref="ExecutionContext"/> is injected and made <see cref="ExecutionContext.Current"/>. The envelope's correlation,
/// tenant and user are then applied, the correlation is added to the current trace span and logging scope, and <see cref="OnRunAsync(TaskActivityContext, TInput)"/> is invoked.
/// <para>Activities are the place for I/O: keep them thin, delegating to application services or adapters. An activity can be retried and can execute more than once, so its work must be idempotent.</para></remarks>
public abstract class CoreExTaskActivity<TInput, TOutput>(ExecutionContext executionContext) : TaskActivity<DurableInput<TInput>, TOutput>
{
    private readonly ExecutionContext _executionContext = executionContext.ThrowIfNull();
    private DurableContext? _durableContext;

    /// <summary>
    /// Gets the <see cref="CoreEx.DurableTask.DurableContext"/> envelope for the current invocation.
    /// </summary>
    protected DurableContext DurableContext => _durableContext ?? throw new InvalidOperationException("The DurableContext is only available during activity execution.");

    /// <summary>
    /// Gets the <see cref="ExecutionContext"/> for the current invocation.
    /// </summary>
    protected ExecutionContext ExecutionContext => _executionContext;

    /// <inheritdoc/>
    public sealed override async Task<TOutput> RunAsync(TaskActivityContext context, DurableInput<TInput> input)
    {
        context.ThrowIfNull();
        _durableContext = input.ThrowIfNull().Context;

        if (!CoreEx.ExecutionContext.TryGetCurrent(out var current) || !ReferenceEquals(current, _executionContext))
        {
            CoreEx.ExecutionContext.Reset();
            CoreEx.ExecutionContext.SetCurrent(_executionContext);
        }

        _durableContext.ApplyTo(_executionContext);

        var correlationEnabled = Correlation.IsEnabled();
        if (correlationEnabled)
            Activity.Current?.SetTag(Correlation.ActivityTagName, _executionContext.CorrelationId);

        using var scope = correlationEnabled ? Correlation.BeginScope(_executionContext.ServiceProvider?.GetService<ILoggerFactory>()?.CreateLogger(GetType())) : null;
        return await OnRunAsync(context, input.Value).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes the activity logic.
    /// </summary>
    /// <param name="context">The <see cref="TaskActivityContext"/>.</param>
    /// <param name="input">The business input.</param>
    /// <returns>The output.</returns>
    protected abstract Task<TOutput> OnRunAsync(TaskActivityContext context, TInput input);
}
