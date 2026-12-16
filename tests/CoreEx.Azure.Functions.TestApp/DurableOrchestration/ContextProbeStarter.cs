namespace CoreEx.Azure.Functions.TestApp.DurableOrchestration;

/// <summary>
/// Starts a Durable context probe orchestration from an HTTP request and returns what its activity observed, so the real Functions host can be verified end-to-end (HTTP middleware context, envelope serialization,
/// orchestration and activity trigger binding, and the activity <see cref="CoreEx.ExecutionContext"/>).
/// </summary>
/// <param name="executionContext">The scoped <see cref="CoreEx.ExecutionContext"/> established by the Functions middleware.</param>
public sealed class ContextProbeStarter(CoreEx.ExecutionContext executionContext)
{
    /// <summary>
    /// Gets the tenant identifier added to the envelope.
    /// </summary>
    public const string TenantId = "tenant-durable";

    /// <summary>
    /// Gets the user name added to the envelope.
    /// </summary>
    public const string UserName = "durable-user";

    private readonly CoreEx.ExecutionContext _executionContext = executionContext.ThrowIfNull();

    /// <summary>
    /// Starts the named orchestration (<see cref="ContextProbeOrchestrator.Name"/> or <see cref="ContextProbeFunctions.OrchestratorName"/>) with the request's <see cref="CoreEx.ExecutionContext"/> as the envelope, waits for completion and
    /// returns the resulting <see cref="ContextProbe"/>.
    /// </summary>
    /// <param name="request">The <see cref="HttpRequest"/>.</param>
    /// <param name="client">The <see cref="DurableTaskClient"/>.</param>
    /// <param name="orchestrator">The orchestrator name.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="ContextProbe"/>; or a bad request for an unknown orchestrator, or an unprocessable entity where the orchestration did not complete.</returns>
    [Function(nameof(StartContextProbe))]
    public async Task<IActionResult> StartContextProbe([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "durable/{orchestrator}")] HttpRequest request, [DurableClient] DurableTaskClient client, string orchestrator, CancellationToken cancellationToken)
    {
        if (orchestrator is not (ContextProbeOrchestrator.Name or ContextProbeFunctions.OrchestratorName))
            return new BadRequestObjectResult($"Unknown orchestrator '{orchestrator}'.");

        _executionContext.TenantId = TenantId;
        _executionContext.User = new Security.AuthenticationUser { Type = Security.AuthenticationType.AccountUser, Id = "u-durable", UserName = UserName };
        var input = new DurableInput<string> { Context = DurableContext.Create(_executionContext), Value = await new StreamReader(request.Body).ReadToEndAsync(cancellationToken).ConfigureAwait(false) };

        var instanceId = await client.ScheduleNewOrchestrationInstanceAsync(orchestrator, input, cancellationToken).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var metadata = await client.WaitForInstanceCompletionAsync(instanceId, getInputsAndOutputs: true, timeout.Token).ConfigureAwait(false);
        if (metadata.RuntimeStatus != OrchestrationRuntimeStatus.Completed)
            return new UnprocessableEntityObjectResult($"Orchestration '{instanceId}' finished as {metadata.RuntimeStatus}: {metadata.FailureDetails?.ErrorMessage}");

        return new OkObjectResult(metadata.ReadOutputAs<ContextProbe>());
    }
}
