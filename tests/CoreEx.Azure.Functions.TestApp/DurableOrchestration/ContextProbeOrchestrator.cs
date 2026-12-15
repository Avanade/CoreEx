namespace CoreEx.Azure.Functions.TestApp.DurableOrchestration;

/// <summary>
/// Demonstrates a class-based CoreEx orchestration hosted by Azure Functions; the Durable Task source generator creates the orchestration trigger function.
/// </summary>
[DurableTask(Name)]
public sealed class ContextProbeOrchestrator : CoreExTaskOrchestrator<string, ContextProbe>
{
    /// <summary>
    /// Gets the orchestrator name.
    /// </summary>
    public const string Name = "ContextProbeOrchestrator";

    /// <inheritdoc/>
    protected override Task<ContextProbe> OnRunAsync(TaskOrchestrationContext context, string input) => CallActivityAsync<string, ContextProbe>(context, ContextProbeActivity.Name, input);
}
