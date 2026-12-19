namespace solution-name.Test.Orchestrator;

public class OrchestratorTests : WithApiTester<Program>
{
    /// <inheritdoc/>
    protected override void OnConfiguration() => Test.UseDurableTask();

    [Test]
    public async Task EchoOrchestrator_CallsRegisteredActivity()
    {
        var input = new DurableInput<string>
        {
            Context = new DurableContext { CorrelationId = Guid.NewGuid().ToString() },
            Value = "example"
        };

        await using var run = await Test.DurableTask()
            .ConfigureRegistryFromHost()
            .Orchestrator<DurableInput<string>, string>(nameof(EchoOrchestrator))
            .StartAsync(input);

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(input.Value);
    }
}
