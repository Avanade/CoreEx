# CoreEx.DurableTask — AI Usage Guide

Adds CoreEx execution-context propagation, idempotent starts and command-reply integration to the Durable Task SDK (`Microsoft.DurableTask.*`). The package references the SDK abstractions and client plus `CoreEx.Events`; it does not register a worker, client or backend.

## Registration

The host owns Durable Task registration (for example, `AddDurableTaskWorker(...).UseDurableTaskScheduler(...)` and `AddDurableTaskClient(...)` for the Durable Task Scheduler, or the Azure Functions Durable extension). Register the CoreEx execution context so activities can inject it:

```csharp
builder.Services.AddExecutionContext();
```

Do not replace the worker `DataConverter` for in-flight instances; the envelope, inputs and replies are persisted with explicit JSON names.

## Usage in Application Code

- Derive orchestrators from `CoreExTaskOrchestrator<TInput, TOutput>` and implement `OnRunAsync`. Call activities and sub-orchestrations through the protected `CallActivityAsync` / `CallSubOrchestratorAsync` helpers so the `DurableContext` envelope flows.
- Derive activities from `CoreExTaskActivity<TInput, TOutput>` and pass the injected scoped `ExecutionContext` to the base constructor; implement `OnRunAsync`. Keep activities thin: delegate to application services or adapters.
- Start orchestrations with `client.StartIfAbsentAsync(name, instanceId, value, reply)`; use the business key (for example, the order id) as the instance id. It returns `false` where any instance with that id exists; it never terminates or replaces one.
- To send a command and await its reply: create the request id with `NewRequestId(context)` in the orchestrator, pass it to the activity that publishes the command (`Id = requestId`, `Key = instanceId`, `ReplyTo = <this domain>`, via the outbox), then `await WaitForReplyAsync(context, requestId, timeout)`; `null` means timed out. Concurrent waits (fan-out) are supported because each request has its own wait name, `Reply:{requestId}` (`DurableReply.GetWaitName`); this is the orchestration-internal external event name, not a message title, so never subscribe to or publish it.
- Receive replies with a derived `DurableReplySubscriber` and a `[Subscribe("<request-title>.reply.*")]` attribute in the requester's Subscribe host. The instance id defaults to the reply `Key`; override `GetInstanceId` otherwise. Its receive is sealed: where extra processing is needed (for example, updating local state), write a custom `SubscribedBase` composing `DurableReply.TryCreate` (dead-letter on `false`) and `client.TryRaiseReplyAsync`.
- Where the orchestration owns a deferred reply (the handler called `args.DeferReply()`), pass the `EventReplyContext` to `StartIfAbsentAsync`; in the final activity, `DurableContext.TryCreateReply()` / `TryCreateFailedReply(...)` and add the reply to `IUnitOfWork.Events` in the same transaction as the completion state. Handle failures within the orchestration and reply accordingly.

## Do Not

- Do not access the `ExecutionContext`, services, `DateTime.UtcNow`, `Guid.NewGuid()` or I/O in orchestrator code, and do not use `ConfigureAwait(false)` there; use `context.CurrentUtcDateTime`, `NewRequestId` and activities. Log only via the protected replay-safe `Logger`; never inject an `ILogger` into an orchestrator.
- Do not construct `EventData` in orchestrator code (its id and timestamp are non-deterministic); create it within activities.
- Do not publish commands or replies directly to the broker from activities where they accompany a state change; use the transactional outbox.
- Do not assume an activity executes exactly once; make its work idempotent.
- Do not use a fixed event name for replies or reuse a request id across requests.
- Do not rely on orchestration tags for context; they are not visible to activities.

## Further Reading

- [README](./README.md) - capabilities, examples, guarantees and limits.
- [Command replies](../CoreEx.Events/Subscribing/Replies/README.md) - `EventReplyContext`, `DeferReply` and reply factories.
- [Messaging guide](../../docs/messaging.md) and [orchestration guide](../../docs/orchestration.md).
