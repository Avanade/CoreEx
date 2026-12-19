namespace app-name.Orchestrator;

/// <summary>
/// Registers the example orchestration and activity.
/// </summary>
public static class ExampleTasks
{
    /// <summary>
    /// Adds the example Durable Task types to the registry.
    /// </summary>
    /// <param name="registry">The Durable Task registry.</param>
    public static void Register(DurableTaskRegistry registry)
    {
        registry.ThrowIfNull();
        registry.AddOrchestrator<EchoOrchestrator>();
        registry.AddActivity<EchoActivity>();
    }
}
