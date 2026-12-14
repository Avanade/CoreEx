# CoreEx.DurableTask

> Propagates the CoreEx execution context through Durable Task orchestrations and integrates command replies with orchestration waits.

## Overview

`CoreEx.DurableTask` adds CoreEx conventions to the [Durable Task SDK](https://github.com/microsoft/durabletask-dotnet) (`Microsoft.DurableTask.*`) without owning the host. It references only the SDK abstractions and client plus `CoreEx.Events`; worker, client and backend registration (Durable Task Scheduler, Azure Functions) remain the host's responsibility.

The SDK has no worker middleware, and orchestration tags are not visible to activities, so CoreEx metadata (correlation, tenant, user and an optional deferred reply context) travels within a serializable input envelope. Base classes unwrap the envelope: the orchestrator forwards it to activities and sub-orchestrations, and the activity establishes the scoped `ExecutionContext` from it before executing.

## Motivation

- Keep correlation, tenant and user consistent from the request that starts an orchestration through every activity, including auditing (`ChangeLog`) and published events.
- Make orchestration starts idempotent for at-least-once handlers and retried requests.
- Let an orchestration own a command's deferred reply, and await replies to the commands it sends, without hand-rolled plumbing.

## Key capabilities

- 🧭 **Execution context propagation**: `DurableContext` captures and re-applies correlation, tenant and user; `CoreExTaskActivity` makes the scoped `ExecutionContext` current with correlation logging and trace tagging.
- 🔁 **Idempotent starts**: `StartIfAbsentAsync` uses the backend instance-id reuse policy, so an existing instance is never terminated or replaced.
- 📨 **Awaiting command replies**: `WaitForReplyAsync` waits on a per-request wait name (`Reply:{requestId}`; the Durable Task external event name, not a message title) with a durable timeout, supporting concurrent (fan-out) requests; `DurableReplySubscriber` raises received replies on the awaiting instance.
- ↩️ **Owning a deferred reply**: `DurableContext.Reply` carries the requester's `EventReplyContext` so the final activity creates the reply and publishes it through the transactional outbox with the completion state.

## Key types

| Type | Description |
|------|-------------|
| **[`DurableContext`](./DurableContext.cs)** | Serializable envelope: correlation, tenant, user and optional deferred `EventReplyContext`; creates replies. |
| **[`DurableInput<T>`](./DurableInput.cs)** | Orchestration/activity input combining the envelope and the business value. |
| **[`CoreExTaskOrchestrator<TInput, TOutput>`](./CoreExTaskOrchestrator.cs)** | Orchestrator base: envelope-forwarding activity/sub-orchestration calls, request identifiers, reply waits and a replay-safe `Logger`. |
| **[`CoreExTaskActivity<TInput, TOutput>`](./CoreExTaskActivity.cs)** | Activity base: establishes the scoped `ExecutionContext` from the envelope. |
| **[`DurableTaskClientExtensions`](./DurableTaskClientExtensions.cs)** | `StartIfAbsentAsync`, and best-effort `TryRaiseEventAsync`/`TryRaiseReplyAsync`. |
| **[`DurableReply`](./DurableReply.cs)** | Command reply external-event payload (outcome, error code, data). |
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
