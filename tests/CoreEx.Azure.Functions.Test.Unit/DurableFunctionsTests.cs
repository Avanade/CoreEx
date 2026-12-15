namespace CoreEx.Azure.Functions.Test.Unit;

/// <summary>
/// Verifies that the CoreEx <see cref="DurableContext"/> envelope establishes the activity <see cref="CoreEx.ExecutionContext"/> for both class-based (source-generated) and function-based Durable Functions orchestrations.
/// </summary>
/// <remarks>The in-memory SDK host does not run the Functions middleware; the activity establishes the context itself from the envelope.</remarks>
[TestFixture]
public class DurableFunctionsTests
{
    private static DurableInput<string> CreateInput() => new() { Context = new DurableContext { CorrelationId = "corr-df", TenantId = "tenant-df", UserType = Security.AuthenticationType.AccountUser, UserId = "u1", UserName = "dana" }, Value = "x" };

    [TestCase(ContextProbeOrchestrator.Name)]
    [TestCase(ContextProbeFunctions.OrchestratorName)]
    public async Task Envelope_Establishes_Activity_ExecutionContext(string orchestratorName)
    {
        using var test = FunctionTester.Create<ContextProbeFunctions>();
        await using var run = await test.DurableTask().WithSelfDiscovery()
            .Orchestrator<DurableInput<string>, ContextProbe>(orchestratorName)
            .StartAsync(CreateInput());

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(new ContextProbe("x", "corr-df", "tenant-df", "dana", true));
    }
}
