namespace CoreEx.DurableTask.Test.Unit;

/// <summary>
/// Verifies Durable Task retry classification with CoreEx exception flags and fallback exception types.
/// </summary>
[TestFixture]
public class DurableRetryTests
{
    [Test]
    public async Task InMemoryHost_ClassifiesCoreExAndUnclassifiedFailures()
    {
        using var tester = GenericTester.Create<TestEntryPoint>();
        await using var host = await tester.StartDurableTaskTestHostAsync(
            registry =>
            {
                registry.AddOrchestrator<RetryProbeOrchestrator>();
                registry.AddActivity<RetryProbeActivity>();
            },
            services => services.AddDurableTaskExceptionPropertiesProvider());

        await AssertScenarioAsync(host.Client, "validation", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "transient", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync(host.Client, "non-transient", succeedOnAttempt: 2, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "as-transient", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync(host.Client, "invalid-operation", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "argument", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "consistency", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync(host.Client, "unknown", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
    }

    [Test]
    public async Task InMemoryHost_FallsBackToExceptionTypesWithoutProvider()
    {
        using var tester = GenericTester.Create<TestEntryPoint>();
        await using var host = await tester.StartDurableTaskTestHostAsync(registry =>
        {
            registry.AddOrchestrator<RetryProbeOrchestrator>();
            registry.AddActivity<RetryProbeActivity>();
        });

        await AssertScenarioAsync(host.Client, "transient", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync(host.Client, "as-transient", succeedOnAttempt: 2, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "wrapped-transient", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync(host.Client, "non-retriable-wrapped-transient", succeedOnAttempt: 2, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "wrapped-argument", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync(host.Client, "wrapped-validation", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
    }

    /// <summary>
    /// Runs one retry classification case and verifies its outcome and activity attempt count.
    /// </summary>
    private static async Task AssertScenarioAsync(DurableTaskClient client, string failureType, int succeedOnAttempt, int expectedAttempts, bool succeeded)
    {
        var testId = Guid.NewGuid().ToString();
        RetryAttemptRecorder.Clear(testId);
        var input = new DurableInput<RetryProbeInput> { Context = new DurableContext(), Value = new RetryProbeInput(testId, failureType, succeedOnAttempt) };
        var instanceId = await client.ScheduleNewOrchestrationInstanceAsync(nameof(RetryProbeOrchestrator), input);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var metadata = await client.WaitForInstanceCompletionAsync(instanceId, true, cts.Token);

        RetryAttemptRecorder.GetCount(testId).Should().Be(expectedAttempts);
        metadata.RuntimeStatus.Should().Be(succeeded ? OrchestrationRuntimeStatus.Completed : OrchestrationRuntimeStatus.Failed);
        if (succeeded)
            metadata.ReadOutputAs<int>().Should().Be(expectedAttempts);
        else
            metadata.FailureDetails.Should().NotBeNull();
    }
}
