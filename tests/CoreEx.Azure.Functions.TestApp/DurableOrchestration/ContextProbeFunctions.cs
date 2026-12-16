namespace CoreEx.Azure.Functions.TestApp.DurableOrchestration;

/// <summary>
/// Demonstrates function-based Durable orchestration and activity triggers that flow the CoreEx <see cref="DurableContext"/> envelope without deriving from the CoreEx base classes.
/// </summary>
/// <param name="executionContext">The scoped <see cref="CoreEx.ExecutionContext"/>.</param>
public sealed class ContextProbeFunctions(CoreEx.ExecutionContext executionContext)
{
    /// <summary>
    /// Gets the orchestrator function name.
    /// </summary>
    public const string OrchestratorName = "ContextProbeFunctionOrchestrator";

    /// <summary>
    /// Gets the activity function name.
    /// </summary>
    public const string ActivityName = "ContextProbeFunctionActivity";

    private readonly CoreEx.ExecutionContext _executionContext = executionContext.ThrowIfNull();

    /// <summary>
    /// Calls the activity, forwarding the envelope from the orchestration input.
    /// </summary>
    /// <param name="context">The <see cref="TaskOrchestrationContext"/>.</param>
    /// <returns>The <see cref="ContextProbe"/>.</returns>
    [Function(OrchestratorName)]
    public static Task<ContextProbe> RunOrchestratorAsync([OrchestrationTrigger] TaskOrchestrationContext context)
    {
        var input = context.ThrowIfNull().GetInput<DurableInput<string>>().ThrowIfNull();
        return context.CallDurableActivityAsync<string, ContextProbe>(ActivityName, input.Context, input.Value);
    }

    /// <summary>
    /// Establishes the <see cref="CoreEx.ExecutionContext"/> from the envelope and returns what the activity observes.
    /// </summary>
    /// <param name="input">The <see cref="DurableInput{T}"/>.</param>
    /// <returns>The <see cref="ContextProbe"/>.</returns>
    [Function(ActivityName)]
    public ContextProbe RunActivity([ActivityTrigger] DurableInput<string> input)
    {
        using var scope = input.ThrowIfNull().Context.BeginActivityScope(_executionContext);
        return ContextProbe.Create(_executionContext, input.Value);
    }
}
