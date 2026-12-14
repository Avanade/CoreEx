namespace CoreEx.DurableTask.Test.Unit.Tasks;

public sealed class TestEntryPoint
{
    public void ConfigureServices(IServiceCollection services) => TestTasks.AddServices(services);
}

public static class TestTasks
{
    public static void AddServices(IServiceCollection services) => services.AddExecutionContext().AddSingleton<RequestRecorder>();

    public static void Register(DurableTaskRegistry registry)
    {
        registry.AddOrchestrator<ContextOrchestrator>();
        registry.AddOrchestrator<ChildOrchestrator>();
        registry.AddOrchestrator<ReplyOrchestrator>();
        registry.AddActivity<ProbeActivity>();
        registry.AddActivity<SendRequestActivity>();
    }
}

public sealed record Probe(string? CorrelationId, string? TenantId, string? UserName, string? Value);

public sealed record SentRequest(string Key, string RequestId);

public sealed record ReplyFlowInput(string[] Keys, TimeSpan Timeout);

public sealed class RequestRecorder
{
    public ConcurrentQueue<(string InstanceId, SentRequest Request)> Requests { get; } = new();
}

[DurableTask(nameof(ContextOrchestrator))]
public sealed class ContextOrchestrator : CoreExTaskOrchestrator<string, Probe[]>
{
    protected override async Task<Probe[]> OnRunAsync(TaskOrchestrationContext context, string input)
    {
        var probe = await CallActivityAsync<string, Probe>(context, nameof(ProbeActivity), input);
        var child = await CallSubOrchestratorAsync<string, Probe>(context, nameof(ChildOrchestrator), input + "-child");
        return [probe, child];
    }
}

[DurableTask(nameof(ChildOrchestrator))]
public sealed class ChildOrchestrator : CoreExTaskOrchestrator<string, Probe>
{
    protected override Task<Probe> OnRunAsync(TaskOrchestrationContext context, string input) => CallActivityAsync<string, Probe>(context, nameof(ProbeActivity), input);
}

[DurableTask(nameof(ProbeActivity))]
public sealed class ProbeActivity(ExecutionContext executionContext) : CoreExTaskActivity<string, Probe>(executionContext)
{
    protected override Task<Probe> OnRunAsync(TaskActivityContext context, string input)
    {
        var current = CoreEx.ExecutionContext.Current;
        return Task.FromResult(new Probe(current.CorrelationId, current.TenantId, current.User.UserName, input));
    }
}

[DurableTask(nameof(ReplyOrchestrator))]
public sealed class ReplyOrchestrator : CoreExTaskOrchestrator<ReplyFlowInput, string[]>
{
    protected override async Task<string[]> OnRunAsync(TaskOrchestrationContext context, ReplyFlowInput input)
    {
        var requestIds = input.Keys.Select(_ => NewRequestId(context)).ToArray();
        Logger.LogInformation("Sending {Count} requests.", requestIds.Length);
        for (var i = 0; i < input.Keys.Length; i++)
        {
            await CallActivityAsync(context, nameof(SendRequestActivity), new SentRequest(input.Keys[i], requestIds[i]));
        }

        context.SetCustomStatus("waiting");
        var replies = await Task.WhenAll(requestIds.Select(id => WaitForReplyAsync(context, id, input.Timeout)));
        return [.. replies.Select(r => r is null ? "timeout" : r.IsSucceeded ? r.GetValue<string>()! : r.GetProblemDetails()?.ErrorCode ?? r.ErrorCode!)];
    }
}

[DurableTask(nameof(SendRequestActivity))]
public sealed class SendRequestActivity(ExecutionContext executionContext, RequestRecorder recorder) : CoreExTaskActivity<SentRequest, bool>(executionContext)
{
    protected override Task<bool> OnRunAsync(TaskActivityContext context, SentRequest input)
    {
        recorder.Requests.Enqueue((context.InstanceId, input));
        return Task.FromResult(true);
    }
}

[Subscribe("**.reply.*")]
public sealed class TestReplySubscriber(DurableTaskClient client) : DurableReplySubscriber(client);
