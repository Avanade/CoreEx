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
        registry.AddOrchestrator<RetryProbeOrchestrator>();
        registry.AddOrchestrator<LinkedReplyOrchestrator>();
        registry.AddActivity<ProbeActivity>();
        registry.AddActivity<SendRequestActivity>();
        registry.AddActivity<RetryProbeActivity>();
        registry.AddActivity<LinkProbeActivity>();
    }
}

public sealed record Probe(string? CorrelationId, string? TenantId, string? UserName, string? Value);

public sealed record SentRequest(string Key, string RequestId);

public sealed record ReplyFlowInput(string[] Keys, TimeSpan Timeout);

public sealed class RequestRecorder
{
    public ConcurrentQueue<(string InstanceId, SentRequest Request)> Requests { get; } = new();
}

/// <summary>
/// Defines a retry-classification test case.
/// </summary>
public sealed record RetryProbeInput(string TestId, string FailureType, int SucceedOnAttempt);

/// <summary>
/// Records activity attempts by test case identifier.
/// </summary>
public static class RetryAttemptRecorder
{
    private static readonly ConcurrentDictionary<string, int> _attempts = new();

    /// <summary>
    /// Records and returns the current attempt number.
    /// </summary>
    public static int Record(string testId) => _attempts.AddOrUpdate(testId, 1, (_, count) => count + 1);

    /// <summary>
    /// Gets the number of attempts recorded for the specified test case.
    /// </summary>
    public static int GetCount(string testId) => _attempts.GetValueOrDefault(testId);

    /// <summary>
    /// Clears the attempt count for the specified test case.
    /// </summary>
    public static void Clear(string testId) => _attempts.TryRemove(testId, out _);
}

/// <summary>
/// Calls the retry-probe activity with the shared CoreEx retry policy.
/// </summary>
[DurableTask(nameof(RetryProbeOrchestrator))]
public sealed class RetryProbeOrchestrator : CoreExTaskOrchestrator<RetryProbeInput, int>
{
    private static readonly TaskOptions _options = DurableRetry.CreateOptions(firstRetryInterval: TimeSpan.FromMilliseconds(10), backoffCoefficient: 1);

    /// <inheritdoc/>
    protected override Task<int> OnRunAsync(TaskOrchestrationContext context, RetryProbeInput input) => CallActivityAsync<RetryProbeInput, int>(context, nameof(RetryProbeActivity), input, _options);
}

/// <summary>
/// Throws a selected exception until the configured activity attempt is reached.
/// </summary>
public sealed class RetryProbeActivity : TaskActivity<DurableInput<RetryProbeInput>, int>
{
    /// <inheritdoc/>
    public override Task<int> RunAsync(TaskActivityContext context, DurableInput<RetryProbeInput> input)
    {
        var value = input.Value;
        var attempt = RetryAttemptRecorder.Record(value.TestId);
        if (attempt < value.SucceedOnAttempt)
            throw CreateFailure(value.FailureType);

        return Task.FromResult(attempt);
    }

    /// <summary>
    /// Creates the selected test exception.
    /// </summary>
    private static Exception CreateFailure(string failureType) => failureType switch
    {
        "validation" => new ValidationException("invalid"),
        "transient" => new TransientException("temporary"),
        "non-transient" => new TransientException("permanent") { IsTransient = false },
        "as-transient" => new BusinessException("temporary").AsTransient(),
        "invalid-operation" => new InvalidOperationException("invalid state"),
        "argument" => new ArgumentException("invalid argument"),
        "consistency" => new DataConsistencyException("inconsistent"),
        "wrapped-transient" => new IOException("outer", new TransientException("temporary")),
        "non-retriable-wrapped-transient" => new InvalidOperationException("invalid state", new TransientException("temporary")),
        "wrapped-argument" => new IOException("outer", new ArgumentException("invalid argument")),
        "wrapped-validation" => new IOException("outer", new ValidationException("invalid")),
        _ => new IOException("unexpected")
    };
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

/// <summary>
/// Widens the window between the execution state being established and read, so that concurrent executions sharing a single instance (as with the Azure Functions source-generated singleton) would interleave.
/// </summary>
public sealed class SharedOrchestrator : CoreExTaskOrchestrator<string, Probe>
{
    protected override Task<Probe> OnRunAsync(TaskOrchestrationContext context, string input)
    {
        Thread.Sleep(25);
        return CallActivityAsync<string, Probe>(context, nameof(ProbeActivity), input);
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

[DurableTask(nameof(LinkedReplyOrchestrator))]
public sealed class LinkedReplyOrchestrator : CoreExTaskOrchestrator<string, string?[]>
{
    protected override async Task<string?[]> OnRunAsync(TaskOrchestrationContext context, string input)
    {
        var before = await CallActivityAsync<string, string?>(context, nameof(LinkProbeActivity), input);
        var requestId = NewRequestId(context);
        await CallActivityAsync(context, nameof(SendRequestActivity), new SentRequest(input, requestId));
        context.SetCustomStatus("waiting");
        await WaitForReplyAsync(context, requestId, TimeSpan.FromSeconds(30));
        var after = await CallActivityAsync<string, string?>(context, nameof(LinkProbeActivity), input);
        return [before, after];
    }
}

[DurableTask(nameof(LinkProbeActivity))]
public sealed class LinkProbeActivity(ExecutionContext executionContext) : CoreExTaskActivity<string, string?>(executionContext)
{
    protected override Task<string?> OnRunAsync(TaskActivityContext context, string input) => Task.FromResult(DurableContext.Link?.TraceParent);
}
