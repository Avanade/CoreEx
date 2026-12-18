namespace app-name.Orchestrator;

/// <summary>
/// Example activity boundary for I/O and business operations.
/// </summary>
[DurableTask(nameof(EchoActivity))]
public sealed class EchoActivity(ExecutionContext executionContext) : CoreExTaskActivity<string, string>(executionContext)
{
    /// <inheritdoc/>
    protected override Task<string> OnRunAsync(TaskActivityContext context, string input)
        => Task.FromResult(input);
}
