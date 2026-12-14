namespace CoreEx.DurableTask.Test.Unit;

[TestFixture]
public class DurableInMemoryTests
{
    private static readonly DurableContext _context = new() { CorrelationId = "corr-1", TenantId = "tenant-1", UserType = AuthenticationType.AccountUser, UserId = "u1", UserName = "bob" };

    [Test]
    public async Task Context_Flows_To_Activities_And_SubOrchestrations()
    {
        using var tester = GenericTester.Create<TestEntryPoint>();
        await using var run = await tester.DurableTask().ConfigureRegistry(TestTasks.Register)
            .Orchestrator<DurableInput<string>, Probe[]>(nameof(ContextOrchestrator))
            .StartAsync(new DurableInput<string> { Context = _context, Value = "x" });

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().BeEquivalentTo([new Probe("corr-1", "tenant-1", "bob", "x"), new Probe("corr-1", "tenant-1", "bob", "x-child")]);
    }

    [Test]
    public async Task Concurrent_Reply_Waits_Receive_Out_Of_Order_Replies()
    {
        using var tester = GenericTester.Create<TestEntryPoint>();
        await using var run = await tester.DurableTask().ConfigureRegistry(TestTasks.Register)
            .Orchestrator<DurableInput<ReplyFlowInput>, string[]>(nameof(ReplyOrchestrator))
            .StartAsync(new DurableInput<ReplyFlowInput> { Context = _context, Value = new ReplyFlowInput(["a", "b", "c"], TimeSpan.FromSeconds(30)) });

        await run.WaitForCustomStatusAsync(m => m.ReadCustomStatusAs<string>() == "waiting");
        var requests = tester.Services.GetRequiredService<RequestRecorder>().Requests.ToArray();
        requests.Should().HaveCount(3);
        requests.Select(r => r.Request.RequestId).Should().OnlyHaveUniqueItems();

        // Raise in reverse order, including a duplicate and a reply to an unknown request; each wait must receive only its own reply.
        var subscriber = new TestReplySubscriber(run.Host.Client);
        await subscriber.ReceiveAsync(CreateReply(run.InstanceId, "unknown-request", "z"), new EventSubscriberArgs());
        foreach (var (_, request) in requests.Reverse())
        {
            (await subscriber.ReceiveAsync(CreateReply(run.InstanceId, request.RequestId, request.Key + "-reply"), new EventSubscriberArgs())).IsSuccess.Should().BeTrue();
        }

        await subscriber.ReceiveAsync(CreateReply(run.InstanceId, requests[0].Request.RequestId, "duplicate"), new EventSubscriberArgs());

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Equal("a-reply", "b-reply", "c-reply");
    }

    [Test]
    public async Task Reply_Wait_Times_Out_And_Failed_Reply_Is_Reported()
    {
        using var tester = GenericTester.Create<TestEntryPoint>();
        await using var run = await tester.DurableTask().ConfigureRegistry(TestTasks.Register)
            .Orchestrator<DurableInput<ReplyFlowInput>, string[]>(nameof(ReplyOrchestrator))
            .StartAsync(new DurableInput<ReplyFlowInput> { Context = _context, Value = new ReplyFlowInput(["a", "b"], TimeSpan.FromSeconds(2)) });

        await run.WaitForCustomStatusAsync(m => m.ReadCustomStatusAs<string>() == "waiting");
        var request = tester.Services.GetRequiredService<RequestRecorder>().Requests.First().Request;
        var failed = EventData.CreateFailedReply(CreateReplyContext(run.InstanceId, request.RequestId), new ProblemDetails { Title = "Out of stock.", ErrorCode = "out-of-stock" });
        await new TestReplySubscriber(run.Host.Client).ReceiveAsync(failed, new EventSubscriberArgs());

        var result = await run.WaitForCompletionAsync(TimeSpan.FromSeconds(10));
        result.AssertCompleted();
        result.Output.Should().Equal("out-of-stock", "timeout");
    }

    internal static EventReplyContext CreateReplyContext(string instanceId, string requestId) => new() { ReplyTo = "test", RequestId = requestId, RequestTitle = "test.thing.request", RequestKey = instanceId };

    internal static EventData CreateReply(string instanceId, string requestId, string value) => EventData.CreateReply(CreateReplyContext(instanceId, requestId)).WithValue(value);
}
