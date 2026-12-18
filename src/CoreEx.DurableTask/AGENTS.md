# CoreEx.DurableTask — AI Usage Guide

Adds CoreEx execution-context propagation, idempotent starts and command-reply integration to the Durable Task SDK (`Microsoft.DurableTask.*`). The package references the SDK abstractions and client plus `CoreEx.Events`; it does not register a worker, client or backend.

Use it when one workflow needs to own process state, retries, waits or compensation. Do not introduce a worker solely to react to independently published events or to expose progress for a single in-domain command. See the [messaging decision guide](https://github.com/Avanade/CoreEx/blob/main/docs/messaging.md#choosing-the-mechanism) and [Orders sample](https://github.com/Avanade/CoreEx/blob/main/docs/orchestration.md#project-layout).

## Registration

The host owns Durable Task registration (for example, `AddDurableTaskWorker(...).UseDurableTaskScheduler(...)` and `AddDurableTaskClient(...)` for the Durable Task Scheduler, or the Azure Functions Durable extension). Register the CoreEx execution context so activities can inject it:

```csharp
builder.Services.AddExecutionContext();
```

For CoreEx-aware activity retry classification, also call `services.AddDurableTaskExceptionPropertiesProvider()` (a `TryAddSingleton` of `CoreExExceptionPropertiesProvider` as `IExceptionPropertiesProvider`). Pass `DurableRetry.DefaultOptions` for the shared bounded retry policy or use `DurableRetry.CreateOptions(...)` to customize it. Configured non-retriable types (`ArgumentException` and `InvalidOperationException` by default) fail fast anywhere in the exception chain. Otherwise, a transient failure takes precedence over known-error flags. A persisted `IsTransient` flag overrides the `TransientException` type fallback for that failure. Without the provider, type-based fallback classification cannot detect exceptions marked transient with `.AsTransient()`.

For tracing, call `builder.WithCoreExDurableTaskTelemetry()` (adds the SDK's `Microsoft.DurableTask` source) rather than adding it directly. Root `CompleteActivityTask` / `CompleteOrchestratorTask` Scheduler spans are expected; do not try to suppress them with a sampler — the gRPC method tag is set after sampling. A received `DurableReply` keeps the reply event's trace context; the base orchestrator's `WaitForReplyAsync` adds it to the `DurableContext` (`WithReplyLink`) and `BeginActivityScope` links subsequent activities to it without changing their parent. Function-based orchestrators call `durableContext.WithReplyLink(reply)` and pass the result to later activity calls. Do not add custom spans or invokers around orchestrators; replay would duplicate them.

Do not replace the worker `DataConverter` for in-flight instances; the envelope, inputs and replies are persisted with explicit JSON names.

## Usage in Application Code

- Derive orchestrators from `CoreExTaskOrchestrator<TInput, TOutput>` and implement `OnRunAsync`. Call activities and sub-orchestrations through the protected `CallActivityAsync` / `CallSubOrchestratorAsync` helpers so the `DurableContext` envelope flows.
- Derive activities from `CoreExTaskActivity<TInput, TOutput>` and pass the injected scoped `ExecutionContext` to the base constructor; implement `OnRunAsync`. Keep activities thin: delegate to application services or adapters.
- Start orchestrations with `client.StartIfAbsentAsync(name, instanceId, value, reply)`; use the business key (for example, the order id) as the instance id. It returns `false` where any instance with that id exists; it never terminates or replaces one. If the start depends on a local write, commit a self-addressed start command with the write and start the workflow from its subscriber.
- To send a command and await its reply: create the request id with `NewRequestId(context)` in the orchestrator, pass it to the activity that publishes the command (`Id = requestId`, `Key = instanceId`, `ReplyTo = <this domain>`, via the outbox), then `await WaitForReplyAsync(context, requestId, timeout)`; `null` means timed out. Concurrent waits (fan-out) are supported because each request has its own wait name, `Reply:{requestId}` (`DurableReply.GetWaitName`); this is the orchestration-internal external event name, not a message title, so never subscribe to or publish it.
- Receive replies with a derived `DurableReplySubscriber` and a `[Subscribe("<request-title>.reply.*")]` attribute in the requester's Subscribe host. The instance id defaults to the reply `Key`; override `GetInstanceId` otherwise. Its receive is sealed: where extra processing is needed (for example, updating local state), write a custom `SubscribedBase` composing `DurableReply.TryCreate` (dead-letter on `false`) and `client.TryRaiseReplyAsync`.
- Where the orchestration owns a deferred reply (the handler called `args.DeferReply()`), pass the `EventReplyContext` to `StartIfAbsentAsync`; in the final activity, `DurableContext.TryCreateReply()` / `TryCreateFailedReply(...)` and add the reply to `IUnitOfWork.Events` in the same transaction as the completion state. Handle failures within the orchestration and reply accordingly.

## Testing

- Test orchestrators and activities with `UnitTestEx.DurableTask` on the worker host's own tester: call `Test.UseDurableTask()` in `OnConfiguration()` (removes only the host's real worker before the host is built), then `Test.DurableTask().ConfigureRegistryFromHost().Orchestrator<DurableInput<T>, TOutput>(name).StartAsync(input)` and `WaitForCompletionAsync()`. Never remove workers with `RemoveAll<IHostedService>()`.
- Pass the input as a `DurableInput<T>` with a `DurableContext`; the in-memory host does not prove Durable Task Scheduler runtime or serializer parity, and the host's `DurableTaskClient` is not rerouted to it.
- Without the bases (for example, Azure Functions function-based `[OrchestrationTrigger]`/`[ActivityTrigger]` methods), read the `DurableInput<T>` and use `context.CallDurableActivityAsync`/`CallDurableSubOrchestratorAsync`, `context.NewRequestId()`/`WaitForReplyAsync`, and in activities `using var scope = input.Context.BeginActivityScope(executionContext);` with the injected scoped `ExecutionContext`. Class-based tasks work in Functions via the Durable Task source generator, but only with `<FunctionsEnableWorkerIndexing>false</FunctionsEnableWorkerIndexing>` and `<FunctionsEnableExecutorSourceGen>false</FunctionsEnableExecutorSourceGen>` in the Functions project; otherwise the host silently omits the generated triggers (microsoft/durabletask-dotnet#247). Verify registration with the host's function list, not only the in-memory host, which discovers the classes directly.

## Do Not

- Do not access the `ExecutionContext`, services, `DateTime.UtcNow`, `Guid.NewGuid()` or I/O in orchestrator code, and do not use `ConfigureAwait(false)` there; use `context.CurrentUtcDateTime`, `NewRequestId` and activities. Log only via the protected replay-safe `Logger`; never inject an `ILogger` into an orchestrator.
- Do not construct `EventData` in orchestrator code (its id and timestamp are non-deterministic); create it within activities.
- Do not publish commands or replies directly to the broker from activities where they accompany a state change; use the transactional outbox.
- Do not assume an activity executes exactly once; make its work idempotent.
- Do not use a fixed event name for replies or reuse a request id across requests.
- Do not rely on orchestration tags for context; they are not visible to activities.
- Do not keep per-execution state in orchestrator instance fields; a host can reuse one orchestrator instance across concurrent executions (the Functions source-generated trigger does).

## Further Reading

- [README](./README.md) - capabilities, examples, guarantees and limits.
- [Command replies](../CoreEx.Events/Subscribing/Replies/README.md) - `EventReplyContext`, `DeferReply` and reply factories.
- [Messaging guide](../../docs/messaging.md) and [orchestration guide](../../docs/orchestration.md).
