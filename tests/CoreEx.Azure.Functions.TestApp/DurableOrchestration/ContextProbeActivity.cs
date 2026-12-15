namespace CoreEx.Azure.Functions.TestApp.DurableOrchestration;

/// <summary>
/// Demonstrates a class-based CoreEx activity hosted by Azure Functions; the Durable Task source generator creates the activity trigger function and resolves the activity from the invocation services.
/// </summary>
/// <param name="executionContext">The scoped <see cref="CoreEx.ExecutionContext"/>.</param>
[DurableTask(Name)]
public sealed class ContextProbeActivity(CoreEx.ExecutionContext executionContext) : CoreExTaskActivity<string, ContextProbe>(executionContext)
{
    /// <summary>
    /// Gets the activity name.
    /// </summary>
    public const string Name = "ContextProbeActivity";

    /// <inheritdoc/>
    protected override Task<ContextProbe> OnRunAsync(TaskActivityContext context, string input) => Task.FromResult(ContextProbe.Create(ExecutionContext, input));
}
