namespace app-name.Orchestrator;

/// <summary>
/// Calls an activity and returns its result.
/// </summary>
[DurableTask(nameof(EchoOrchestrator))]
public sealed class EchoOrchestrator : CoreExTaskOrchestrator<string, string>
{
    /// <inheritdoc/>
    protected override Task<string> OnRunAsync(TaskOrchestrationContext context, string input)
        => CallActivityAsync<string, string>(context, nameof(EchoActivity), input, DurableRetry.DefaultOptions);
}
