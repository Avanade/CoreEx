namespace CoreEx.DurableTask.Test.Unit;

/// <summary>
/// Verifies behavior that the in-memory host cannot prove: the Durable Task Scheduler (emulator) instance-id reuse policy, raise-event semantics and gRPC wire serialization.
/// </summary>
/// <remarks>Requires the docker-compose <c>dts-emulator</c>; override the connection using the <c>CoreEx_DurableTaskScheduler</c> environment variable.</remarks>
[TestFixture, NonParallelizable]
public class DurableEmulatorTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private IHost _host = null!;

    private DurableTaskClient Client => _host.Services.GetRequiredService<DurableTaskClient>();

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var connectionString = Environment.GetEnvironmentVariable("CoreEx_DurableTaskScheduler") ?? "Endpoint=http://localhost:8080;TaskHub=default;Authentication=None";
        var builder = Host.CreateApplicationBuilder();
        TestTasks.AddServices(builder.Services);
        builder.Services.AddDurableTaskExceptionPropertiesProvider();
        builder.Services.AddDurableTaskWorker().AddTasks(TestTasks.Register).UseDurableTaskScheduler(connectionString);
        builder.Services.AddDurableTaskClient().UseDurableTaskScheduler(connectionString);
        _host = builder.Build();
        await _host.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        await _host.StopAsync();
        _host.Dispose();
    }

    [TearDown]
    public void TearDown() => ExecutionContext.Reset();

    [Test]
    public async Task StartIfAbsent_Is_Idempotent_And_Propagates_Context()
    {
        ExecutionContext.Reset();
        ExecutionContext.SetCurrent(new ExecutionContext { CorrelationId = "corr-emulator", TenantId = "tenant-1", User = new AuthenticationUser { Type = AuthenticationType.AccountUser, UserName = "bob" } });
        var instanceId = Guid.NewGuid().ToString();

        (await Client.StartIfAbsentAsync(nameof(ContextOrchestrator), instanceId, "x")).Should().BeTrue();
        (await Client.StartIfAbsentAsync(nameof(ContextOrchestrator), instanceId, "y")).Should().BeFalse();

        var metadata = await WaitForCompletionAsync(instanceId);
        metadata.ReadOutputAs<Probe[]>().Should().BeEquivalentTo([new Probe("corr-emulator", "tenant-1", "bob", "x"), new Probe("corr-emulator", "tenant-1", "bob", "x-child")]);

        (await Client.StartIfAbsentAsync(nameof(ContextOrchestrator), instanceId, "z")).Should().BeFalse();
    }

    [Test]
    public async Task TryRaiseEvent_Returns_False_For_Missing_And_Completed_Instances()
    {
        (await Client.TryRaiseEventAsync(Guid.NewGuid().ToString(), "any")).Should().BeFalse();

        var instanceId = Guid.NewGuid().ToString();
        await Client.StartIfAbsentAsync(nameof(ContextOrchestrator), instanceId, "x");
        await WaitForCompletionAsync(instanceId);
        (await Client.TryRaiseEventAsync(instanceId, "any")).Should().BeFalse();
    }

    [Test]
    public async Task Replies_Are_Raised_On_The_Awaiting_Instance_Out_Of_Order()
    {
        var instanceId = Guid.NewGuid().ToString();
        await Client.StartIfAbsentAsync(nameof(ReplyOrchestrator), instanceId, new ReplyFlowInput(["a", "b"], _timeout));

        using var cts = new CancellationTokenSource(_timeout);
        while ((await Client.GetInstanceAsync(instanceId, true, cts.Token))?.SerializedCustomStatus?.Contains("waiting") != true)
        {
            await Task.Delay(100, cts.Token);
        }

        var requests = _host.Services.GetRequiredService<RequestRecorder>().Requests.Where(r => r.InstanceId == instanceId).Select(r => r.Request).ToArray();
        requests.Should().HaveCount(2);

        var subscriber = new TestReplySubscriber(Client);
        foreach (var request in Enumerable.Reverse(requests))
        {
            await subscriber.ReceiveAsync(DurableInMemoryTests.CreateReply(instanceId, request.RequestId, request.Key + "-reply"), new EventSubscriberArgs());
        }

        var metadata = await WaitForCompletionAsync(instanceId);
        metadata.ReadOutputAs<string[]>().Should().Equal("a-reply", "b-reply");
    }

    [Test]
    public async Task RetriesAndFailsFast_UsingCoreExExceptionFlags()
    {
        await AssertScenarioAsync("as-transient", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync("validation", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
        await AssertScenarioAsync("consistency", succeedOnAttempt: 2, expectedAttempts: 2, succeeded: true);
        await AssertScenarioAsync("invalid-operation", succeedOnAttempt: 3, expectedAttempts: 1, succeeded: false);
    }

    /// <summary>
    /// Runs one retry classification case against the Durable Task Scheduler emulator.
    /// </summary>
    private async Task AssertScenarioAsync(string failureType, int succeedOnAttempt, int expectedAttempts, bool succeeded)
    {
        var testId = Guid.NewGuid().ToString();
        RetryAttemptRecorder.Clear(testId);
        var input = new DurableInput<RetryProbeInput> { Context = new DurableContext(), Value = new RetryProbeInput(testId, failureType, succeedOnAttempt) };
        var instanceId = await Client.ScheduleNewOrchestrationInstanceAsync(nameof(RetryProbeOrchestrator), input);
        using var cts = new CancellationTokenSource(_timeout);
        var metadata = await Client.WaitForInstanceCompletionAsync(instanceId, true, cts.Token);

        RetryAttemptRecorder.GetCount(testId).Should().Be(expectedAttempts);
        metadata.RuntimeStatus.Should().Be(succeeded ? OrchestrationRuntimeStatus.Completed : OrchestrationRuntimeStatus.Failed);
        if (succeeded)
            metadata.ReadOutputAs<int>().Should().Be(expectedAttempts);
        else
            metadata.FailureDetails.Should().NotBeNull();
    }

    /// <summary>
    /// Waits for an orchestration to complete successfully.
    /// </summary>
    private async Task<OrchestrationMetadata> WaitForCompletionAsync(string instanceId)
    {
        using var cts = new CancellationTokenSource(_timeout);
        var metadata = await Client.WaitForInstanceCompletionAsync(instanceId, true, cts.Token);
        metadata.RuntimeStatus.Should().Be(OrchestrationRuntimeStatus.Completed, metadata.FailureDetails?.ErrorMessage);
        return metadata;
    }
}
