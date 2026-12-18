# CoreEx.DurableTask

> Propagates the CoreEx execution context through Durable Task orchestrations and integrates command replies with orchestration waits.

## Overview

`CoreEx.DurableTask` adds CoreEx conventions to the [Durable Task SDK](https://github.com/microsoft/durabletask-dotnet) (`Microsoft.DurableTask.*`) without owning the host. It references the SDK abstractions, client and worker plus `CoreEx.Events`; worker, client and backend registration (Durable Task Scheduler, Azure Functions) remain the host's responsibility.

For CoreEx-aware retries, call `services.AddDurableTaskExceptionPropertiesProvider()` in the worker services; it registers `CoreExExceptionPropertiesProvider` as the singleton `IExceptionPropertiesProvider` unless one is already registered. Durable Task Scheduler and the Azure Functions Durable extension then persist CoreEx error and transient flags in activity failure details.

For tracing, call `builder.WithCoreExDurableTaskTelemetry()` in worker hosts and in hosts using the `DurableTaskClient`; it adds the Durable Task SDK `Microsoft.DurableTask` source (orchestration, activity and client spans). The worker's `CompleteActivityTask` / `CompleteOrchestratorTask` calls to the Scheduler run outside any orchestration span, so the HTTP client instrumentation exports them as standalone root traces; this is expected SDK behavior and is not filtered, as the gRPC method is only known after the sampling decision. CoreEx does not add its own orchestration or activity spans: orchestrator spans would duplicate on every replay, and the work within an activity is traced by the CoreEx instrumentation it invokes.

The SDK has no worker middleware, and orchestration tags are not visible to activities, so CoreEx metadata (correlation, tenant, user and an optional deferred reply context) travels within a serializable input envelope. Base classes unwrap the envelope: the orchestrator forwards it to activities and sub-orchestrations, and the activity establishes the scoped `ExecutionContext` from it before executing.

## Motivation

- Keep correlation, tenant and user consistent from the request that starts an orchestration through every activity, including auditing (`ChangeLog`) and published events.
- Make orchestration starts idempotent for at-least-once handlers and retried requests.
- Let an orchestration own a command's deferred reply, and await replies to the commands it sends, without hand-rolled plumbing.

## Key capabilities

- 🧭 **Execution context propagation**: `DurableContext` captures and re-applies correlation, tenant and user; `CoreExTaskActivity` makes the scoped `ExecutionContext` current with correlation logging and trace tagging.
- 🔁 **Idempotent starts**: `StartIfAbsentAsync` uses the backend instance-id reuse policy, so an existing instance is never terminated or replaced.
- 📨 **Awaiting command replies**: `WaitForReplyAsync` waits on a per-request wait name (`Reply:{requestId}`; the Durable Task external event name, not a message title) with a durable timeout, supporting concurrent (fan-out) requests; `DurableReplySubscriber` raises received replies on the awaiting instance. The reply retains its event trace context; activities called after the reply is received (through the base orchestrator) automatically add a span link to the trace that produced it, without changing the orchestration parentage.
- ↩️ **Owning a deferred reply**: `DurableContext.Reply` carries the requester's `EventReplyContext` so the final activity creates the reply and publishes it through the transactional outbox with the completion state.

## Key types

| Type | Description |
|------|-------------|
| **[`DurableContext`](./DurableContext.cs)** | Serializable envelope: correlation, tenant, user and optional deferred `EventReplyContext`; creates replies. |
| **[`DurableInput<T>`](./DurableInput.cs)** | Orchestration/activity input combining the envelope and the business value. |
| **[`CoreExTaskOrchestrator<TInput, TOutput>`](./CoreExTaskOrchestrator.cs)** | Orchestrator base: envelope-forwarding activity/sub-orchestration calls, request identifiers, reply waits and a replay-safe `Logger`. |
| **[`CoreExTaskActivity<TInput, TOutput>`](./CoreExTaskActivity.cs)** | Activity base: establishes the scoped `ExecutionContext` from the envelope (`DurableContext.BeginActivityScope`). |
| **[`TaskOrchestrationContextExtensions`](./TaskOrchestrationContextExtensions.cs)** | `CallDurableActivityAsync`/`CallDurableSubOrchestratorAsync` (envelope-forwarding), `NewRequestId` and `WaitForReplyAsync`; used by the orchestrator base and by orchestrators that do not derive from it. |
| **[`CoreExExceptionPropertiesProvider`](./CoreExExceptionPropertiesProvider.cs)** | Adds CoreEx exception flags and error metadata to Durable Task failure details for retry classification. |
| **[`DurableRetry`](./DurableRetry.cs)** | Creates activity retry options that classify CoreEx and unclassified failures, with configurable fail-fast exception types. |
| **[`DurableTaskClientExtensions`](./DurableTaskClientExtensions.cs)** | `StartIfAbsentAsync`, and best-effort `TryRaiseEventAsync`/`TryRaiseReplyAsync`. |
| **[`DurableReply`](./DurableReply.cs)** | Command reply external-event payload (outcome, error code, data and trace context). |
| **[`DurableTraceLink`](./DurableTraceLink.cs)** | Received reply trace context carried in the `DurableContext` (`Link`); activities add it as a span link without reparenting. |
| **[`DurableReplySubscriber`](./DurableReplySubscriber.cs)** | Subscriber base (sealed receive) raising received replies on the awaiting orchestration instance; for custom processing, compose `DurableReply.TryCreate` and `TryRaiseReplyAsync` in your own subscriber. |

## Usage

Start an orchestration idempotently from an application service or adapter; the envelope is captured from the current `ExecutionContext`:

```csharp
var started = await client.StartIfAbsentAsync(nameof(OrderProcessingOrchestrator), orderId, new OrderProcessingRequest(orderId), cancellationToken: cancellationToken).ConfigureAwait(false);
```

Implement the orchestration deterministically, delegating all I/O to activities:

```csharp
[DurableTask(nameof(OrderProcessingOrchestrator))]
public sealed class OrderProcessingOrchestrator : CoreExTaskOrchestrator<OrderProcessingRequest, OrderStatus>
{
    protected override async Task<OrderStatus> OnRunAsync(TaskOrchestrationContext context, OrderProcessingRequest input)
    {
        var requestId = NewRequestId(context);
        await CallActivityAsync(context, nameof(SendAllocateActivity), new AllocateRequest(input.OrderId, requestId));

        var reply = await WaitForReplyAsync(context, requestId, TimeSpan.FromHours(24));
        var status = reply is { IsSucceeded: true } ? OrderStatus.Allocated : OrderStatus.AllocationFailed;
        return await CallActivityAsync<OrderStatusUpdate, OrderStatus>(context, nameof(UpdateOrderStatusActivity), new OrderStatusUpdate(input.OrderId, status));
    }
}
```

Activities inject the scoped `ExecutionContext` and stay thin:

```csharp
[DurableTask(nameof(SendAllocateActivity))]
public sealed class SendAllocateActivity(ExecutionContext executionContext, IOrderService service) : CoreExTaskActivity<AllocateRequest, bool>(executionContext)
{
    protected override async Task<bool> OnRunAsync(TaskActivityContext context, AllocateRequest input)
    {
        await service.RequestAllocationAsync(input.OrderId, input.RequestId).ConfigureAwait(false); // Publishes the command with Id = RequestId, Key = OrderId and ReplyTo = "orders" via the outbox.
        return true;
    }
}
```

Receive the replies in the requester's Subscribe host:

```csharp
[ScopedService, Subscribe("contoso.products.allocate.reply.*")]
public sealed class AllocateReplySubscriber(DurableTaskClient client) : DurableReplySubscriber(client);
```

Where the orchestration was started to fulfil a command whose reply it owns (see `DeferReply`), pass the `EventReplyContext` to `StartIfAbsentAsync` and create the reply within the final activity, adding it to the unit of work with the completion state:

```csharp
if (DurableContext.TryCreateReply() is { } reply)
    _unitOfWork.Events.Add(reply.WithValue(result));
```

## Activity Retries

Pass `DurableRetry.DefaultOptions` to activity calls to retry transient CoreEx exceptions and unclassified failures. Configured non-retriable types (`ArgumentException` and `InvalidOperationException` by default) fail fast anywhere in the exception chain, even if another failure is transient. Otherwise, a transient failure takes precedence over `IsError`. A persisted `IsTransient` flag overrides the `TransientException` type for that failure; `IsTransient = false` alone does not prevent a retry if `IsError` is also `false`. Without the registered provider, type-based fallbacks still retry `TransientException` and fail fast on other `ExtendedException` types, but cannot detect `.AsTransient()`.

The shared default allows three total attempts, with retry delays of 5 and 10 seconds. Use `DurableRetry.CreateOptions(...)` to customize the policy for an activity.

## Azure Functions

The package is host-neutral and works with Durable Functions (isolated worker, `Microsoft.Azure.Functions.Worker.Extensions.DurableTask`):

- **Class-based** `[DurableTask]` orchestrators and activities derived from the CoreEx bases are supported by the Durable Task source generator (`Microsoft.DurableTask.Generators`), which creates the trigger functions and resolves activities from the invocation services. The generated orchestrator trigger reuses a single orchestrator instance, so `CoreExTaskOrchestrator` keeps its per-execution state (`DurableContext`, `Logger`) async-local rather than in instance fields.
  - **Required:** the Functions worker's own metadata and executor source generators cannot see the triggers emitted by the Durable Task generator ([microsoft/durabletask-dotnet#247](https://github.com/microsoft/durabletask-dotnet/issues/247)), and the host then silently omits them (they are absent from `/admin/functions` and never run, with no error). Set `<FunctionsEnableWorkerIndexing>false</FunctionsEnableWorkerIndexing>` and `<FunctionsEnableExecutorSourceGen>false</FunctionsEnableExecutorSourceGen>` in the Functions project so the reflection-based indexing finds them. Function-based triggers are unaffected.
- **Function-based** `[OrchestrationTrigger]`/`[ActivityTrigger]` methods use the same primitives directly:

```csharp
[Function(OrchestratorName)]
public static Task<Result> RunOrchestratorAsync([OrchestrationTrigger] TaskOrchestrationContext context)
{
    var input = context.GetInput<DurableInput<string>>().ThrowIfNull();
    return context.CallDurableActivityAsync<string, Result>(ActivityName, input.Context, input.Value);
}

[Function(ActivityName)]
public async Task<Result> RunActivityAsync([ActivityTrigger] DurableInput<string> input)
{
    using var scope = input.Context.BeginActivityScope(_executionContext); // Injected scoped ExecutionContext.
    return await _service.ProcessAsync(input.Value);
}
```

The CoreEx Functions middleware (`UseCoreExExecutionContext`) also runs for Durable triggers, but it cannot see the envelope; the activity establishes correlation, tenant and user from it. The `[DurableClient]` binding's `DurableTaskClient` supports the client extensions; where the client is not registered in DI, receive replies by composing `DurableReply.TryCreate` and `TryRaiseReplyAsync` in the Service Bus trigger rather than deriving from `DurableReplySubscriber`.

## Testing

Use [`UnitTestEx.DurableTask`](https://www.nuget.org/packages/UnitTestEx.DurableTask) with the worker host's own tester to execute the real orchestrators and activities in an in-memory Durable Task host. `UseDurableTask()` removes only the host's own worker (for example, the Durable Task Scheduler worker) before the host is built, and `ConfigureRegistryFromHost()` replays the host's `AddTasks(...)` registrations:

```csharp
public class OrchestratorTests : WithApiTester<Program>
{
    protected override void OnConfiguration() => Test.UseDurableTask();

    [Test]
    public async Task Process()
    {
        await using var run = await Test.DurableTask().ConfigureRegistryFromHost()
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>("OrderProcessOrchestrator")
            .StartAsync(new DurableInput<OrderProcessRequest> { Context = new DurableContext { CorrelationId = Guid.NewGuid().ToString() }, Value = new OrderProcessRequest("ORD-1") });

        (await run.WaitForCompletionAsync()).AssertCompleted();
    }
}
```

The in-memory host does not prove Durable Task Scheduler runtime or serializer parity; the host's `DurableTaskClient` is not rerouted to it.

## Guarantees and limits

- **Deterministic orchestrators**: orchestrator code must not access the `ExecutionContext`, services, clock or I/O, and must not use `ConfigureAwait(false)`; the envelope is available as `DurableContext`, and logging must use the replay-safe `Logger` (an injected `ILogger` writes again on every replay).
- **Activities are at-least-once**: an activity can execute more than once; make its work idempotent (for example, publishing a command with the deterministic request identifier lets the requester deduplicate).
- **Reply waits**: a wait returns `null` on timeout. Each request has its own wait name, so a late reply to an abandoned request cannot satisfy another wait. Duplicate replies are tolerated; only the first is consumed.
- **Instance identity**: `DurableReplySubscriber` maps a reply to the instance using the reply `Key` (the request key) by default; send the command with the instance identifier as its key, or override `GetInstanceId`.
- **Serialization**: the envelope, input and reply are persisted in orchestration history with explicit JSON names; do not replace the worker `DataConverter` for in-flight instances.
- **Trust**: the envelope is created by the starting application; authorize at the start boundary. The user identity is recreated as an `AuthenticationUser` (type, id and user name); custom derived user types are not preserved.

## Related Namespaces

- **[`CoreEx.Events`](../CoreEx.Events/README.md)** - Command replies (`EventReplyContext`, `DeferReply`, `CreateReply`) and subscribers.
- **[`CoreEx`](../CoreEx/README.md)** - `ExecutionContext` and correlation.

## Additional Resources

- [Messaging guide](../../docs/messaging.md) - Commands, replies, outbox and orchestration guidance.
- [Orchestration guide](../../docs/orchestration.md) - Choreography vs orchestration and Durable Task usage.
- [Durable Task SDK](https://github.com/microsoft/durabletask-dotnet) - The underlying SDK.

## AI Usage Guide

An [`AGENTS.md`](./AGENTS.md) file is included with this package. AI coding assistants can use it for registration, usage patterns and safety boundaries.
