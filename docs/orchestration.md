# Orchestration with the Durable Task SDK

This document explains when and how to incorporate workflow orchestration into a CoreEx-based application landscape. It draws on the Orders sample (`Contoso.Orders.*`), where Shopping's `basket.checkedout` event places an order and durably hands off its post-checkout payment and warehouse-fulfilment saga to the `Contoso.Orders.Orchestrator` host backed by Durable Task Scheduler (DTS). See the [messaging guide](./messaging.md#orchestration-guidance) for choosing between events, command replies, tracked operations and orchestration.

## Table of Contents

- [When to Use Orchestration](#when-to-use-orchestration)
- [Durable Task SDK with DTS vs Durable Functions](#durable-task-sdk-with-dts-vs-durable-functions)
- [Long-Running Workflows](#long-running-workflows)
- [Business-Critical Orchestration](#business-critical-orchestration)
- [Compensation and Retries](#compensation-and-retries)
- [Deterministic Execution](#deterministic-execution)
- [Fan-Out / Fan-In](#fan-out--fan-in)
- [Batch Processing](#batch-processing)
- [External Events and Human Approval](#external-events-and-human-approval)
- [Auditability and Replay](#auditability-and-replay)
- [DTS Dashboard for Observability and Management](#dts-dashboard-for-observability-and-management)
- [CoreEx Integration (CoreEx.DurableTask)](#coreex-integration-coreexdurabletask)
- [Project Layout](#project-layout)
- [Worker Host Setup](#worker-host-setup)
- [Client Registration](#client-registration)
- [Testing](#testing)
- [Running Locally](#running-locally)

---

## When to Use Orchestration

Standard request/response services, backed by application services, repositories, and outbox-relay messaging, cover the majority of business operations. Workflow orchestration solves a different class of problems where those patterns alone are insufficient.

| Scenario | Request/response + outbox sufficient? | Orchestration adds value? |
|---|---|---|
| CRUD operations with side-effect events | Yes | No |
| Simple pub/sub fan-out (fire-and-forget, no aggregated result) | Yes | No |
| Fan-out with aggregated result or partial-failure handling | No | Yes |
| Batch processing of a variable-size work list | No | Yes |
| Throttled parallel work with a concurrency cap | No | Yes |
| External-event wait (human approval, webhook callback) | No | Yes |
| Multi-step process spanning seconds to days | No | Yes |
| Process requiring compensation on failure | No | Yes |
| Steps that must run in strict order with branching | No | Yes |
| Audit trail of every execution step required | No | Yes |
| Step must retry independently from the whole workflow | No | Yes |

Choose orchestration when at least one of those characteristics is central to the business process.

---

## Durable Task SDK with DTS vs Durable Functions

The Durable Task SDK and Durable Functions share the same core orchestration concepts: orchestrators, activities, deterministic replay, durable timers, and external events. Both can use Durable Task Scheduler (DTS) as the durable backend. The primary difference is runtime hosting preference rather than orchestration semantics.

### What is different

Durable Functions is a Functions-hosted programming model. It is designed around Azure Functions triggers, bindings, and the Functions runtime lifecycle. That model is productive when the application is already centered on Functions and event-triggered serverless hosting.

The Durable Task SDK with DTS is a general-purpose .NET library and backend combination. Instead of writing against the Azure Functions host, you write orchestrators and activities and then host them inside any .NET process that can register a worker and a client. In this repository, the workflow is hosted in a normal ASP.NET Core process:

```csharp
builder.Services.AddDurableTaskWorker()
    .AddTasks(OrderTasks.Register)
    .UseDurableTaskScheduler(connectionString);
```

And any host can schedule or query workflow instances through a normal client registration:

```csharp
services.AddDurableTaskClient(durableTaskBuilder =>
{
    durableTaskBuilder.UseDurableTaskScheduler(connectionString);
});
```

### Why that matters in practice

| Concern | Durable Functions | Durable Task SDK with DTS |
|---|---|---|
| Primary hosting model | Azure Functions runtime | Any .NET host |
| Programming surface | Triggers and bindings | Explicit worker and client APIs |
| DTS backend support | Yes | Yes |
| Best fit | Serverless Functions applications | Existing APIs, workers, services, and containerized apps |
| Runtime dependency | Functions host | No Functions host required |
| Local backend story | Can run locally with emulator tooling | DTS emulator can be started directly as infrastructure |
| Container hosting | Possible, but still centered on the Functions runtime model | Natural fit for regular ASP.NET Core or worker containers |

The difference is slight at the orchestration-code level, but important at the application-hosting level. If the goal is to use durable workflows inside an existing service landscape rather than build a Functions application, the Durable Task SDK with DTS is often the more direct fit. If the solution is already Functions-centric, Durable Functions with DTS can provide the same durable backend while preserving Functions triggers and bindings.

### Local emulator benefit

One of the practical advantages of DTS is that the backend can be run locally as infrastructure, without switching the application into a Functions-hosting model. This repository already includes the emulator in [docker-compose.yml](../docker-compose.yml):

```yaml
dts-emulator:
  image: mcr.microsoft.com/dts/dts-emulator:latest
  environment:
    DTS_TASK_HUB_NAMES: "default,orders"
  ports:
    - "8080:8080"
    - "8082:8082"
```

That means developers can run the orchestration backend locally, start the workflow worker, and test orchestration behavior end-to-end without needing Azure-hosted infrastructure. The sample hosts read a standard `ConnectionStrings:DurableTaskScheduler` connection string; locally this is `Endpoint=http://localhost:8080;TaskHub=orders;Authentication=None`, whereas a managed scheduler uses its endpoint with `Authentication=DefaultAzure` (or `ManagedIdentity`):

```csharp
var durableTaskScheduler = builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler");
builder.Services.AddDurableTaskWorker().AddTasks(OrderTasks.Register).UseDurableTaskScheduler(durableTaskScheduler);
```

This gives a clean local-development loop:

1. Start the DTS emulator with container infrastructure.
2. Run the worker host locally.
3. Run an API, console app, or test that schedules orchestration instances.
4. Observe orchestration status and traces without changing the application architecture.

### Container-hosting benefit

Because the Durable Task SDK is hosted inside ordinary .NET applications, it fits naturally into containerized environments. A workflow worker can be packaged exactly like any other ASP.NET Core or background-service container, and the DTS backend can run either as the local emulator or as a managed service.

That is useful when the broader application landscape already uses:

- Containerized APIs and background workers.
- Kubernetes, Container Apps, or Docker Compose for local and deployed environments.
- Shared OpenTelemetry, health checks, and common ASP.NET Core hosting patterns.

In this sample, the worker is just another host process with logging, OpenTelemetry, and health checks, not a special Functions runtime host. That reduces the amount of platform-specific infrastructure needed when orchestration is only one capability inside a larger service estate.

### Guidance

Prefer Durable Functions when the solution is intentionally Functions-centric and benefits from trigger-and-binding composition.

Prefer the Durable Task SDK with DTS when:

- The application is already an API, worker, or service-host landscape.
- You want orchestration without adopting the Azure Functions runtime.
- You want to run the backend locally through the DTS emulator.
- You want workflow workers to be packaged and deployed like ordinary containers.

---

## Long-Running Workflows

Durable orchestrations persist their state between steps. A workflow can be suspended while waiting for an external event, a timer, or a slow downstream system, and then resume without holding a thread or blocking an HTTP request.

**Apply this when:**
- A business process spans minutes, hours, or days, for example order fulfilment, approval chains, or scheduled reminders.
- Steps involve human interaction, third-party callbacks, or polling.
- The initiating HTTP request cannot or should not block until the process finishes.

**Pattern in the sample:**

Shopping owns basket checkout and reserves stock at that point. On successful checkout it publishes `basket.checkedout` through its outbox. Orders.Subscribe validates that event and places the order idempotently using the basket ID as the order ID; the order, a `placed` event and a self-addressed `order.process` command are committed together through the Orders outbox. Orders.Subscribe consumes that command and starts the saga through `IOrderProcessAdapter`, using the order ID as the orchestration instance ID so redeliveries cannot start a second instance. Orders' API is read-only: it provides order queries, not create, submit or mutation endpoints.

```csharp
public Task<bool> StartAsync(string orderId, CancellationToken ct = default)
    => _client.StartIfAbsentAsync(OrchestratorName, orderId, new OrderProcessRequest(orderId), cancellationToken: ct);
```

The outbox-backed hand-off means a failed start (for example, when the scheduler is unavailable) is retried by the messaging pipeline rather than lost, and neither Shopping nor its HTTP checkout request depends on the scheduler being available. The orchestration is a durable process manager; it performs no direct I/O, and each side effect runs in an activity that delegates to an application service or adapter:

```csharp
[DurableTask(OrderProcessAdapter.OrchestratorName)]
public sealed class OrderProcessOrchestrator : CoreExTaskOrchestrator<OrderProcessRequest, string?>
{
    protected override async Task<string?> OnRunAsync(TaskOrchestrationContext context, OrderProcessRequest input)
    {
        var status = await CallActivityAsync<string, string?>(context, nameof(AuthorizePaymentActivity), input.OrderId, DurableRetry.DefaultOptions);
        if (status != OrderStatus.Authorized)
            return status;

        var requestId = NewRequestId(context);
        await CallActivityAsync(context, nameof(RequestDispatchActivity), new DispatchRequest(input.OrderId, requestId), DurableRetry.DefaultOptions);

        DurableReply? reply;
        while ((reply = await WaitForReplyAsync(context, requestId, input.DispatchOverdueAfter)) is null)
            await CallActivityAsync(context, nameof(DispatchOverdueActivity), input.OrderId, DurableRetry.DefaultOptions);

        if (!reply.IsSucceeded)
        {
            await CallActivityAsync(context, nameof(CancelOrderActivity), new OrderCancellation(input.OrderId, "Shipment cancelled by the warehouse"), DurableRetry.DefaultOptions);
            return OrderStatus.Cancelled;
        }

        await CallActivityAsync(context, nameof(CompleteDispatchActivity), new DispatchCompletion(input.OrderId, reply.GetValue<DispatchedShipment>()?.TrackingNumber), DurableRetry.DefaultOptions);
        try
        {
            await CallActivityAsync(context, nameof(CapturePaymentActivity), input.OrderId, DurableRetry.DefaultOptions);
        }
        catch (TaskFailedException ex)
        {
            await CallActivityAsync(context, nameof(PaymentCaptureFailedActivity), new PaymentCaptureFailure(input.OrderId, ex.FailureDetails.ErrorMessage), DurableRetry.DefaultOptions);
        }

        return OrderStatus.Dispatched;
    }
}
```

Each activity call and wait is recorded. If the worker restarts, the orchestration replays deterministically from its durable history without repeating completed activities. In the complete sample, a payment decline cancels the order and requests an idempotent stock return; a warehouse cancellation produces a failed deferred reply, after which Orders voids the payment authorisation and cancels the order. A dispatch timeout publishes a `dispatchoverdue` event and continues waiting for the same reply. Once the warehouse dispatches, Orders records the tracking number and captures payment; a capture failure cannot undo the shipment, so it leaves the order dispatched and emits a `paymentcapturefailed` alert for manual intervention.

---

## Business-Critical Orchestration

Durable Task records orchestration history and retries failures according to the configured activity retry policy, allowing work to resume after process restarts. It does not by itself guarantee that a business process reaches a terminal state: an external reply may never arrive, and non-transient failures may leave an instance failed for investigation. Define timeout, compensation, escalation and operator-recovery behavior explicitly.

**Apply this when:**
- Partial execution of a process would leave the system in an inconsistent or unacceptable state.
- A process coordinates writes across multiple services or systems that do not share a transaction boundary.
- Regulatory or commercial requirements demand that every step and outcome is traceable.

**Guidance:**
- Model each external call or side-effecting operation as a discrete `TaskActivity`.
- Keep orchestrator code free of direct I/O.
- Keep contracts serializable and explicit.
- Name activities and orchestrations clearly because those names become part of operations and diagnostics.

**Sample activity pattern:**

```csharp
[DurableTask(nameof(AuthorizePaymentActivity))]
public sealed class AuthorizePaymentActivity(ExecutionContext executionContext, IOrderFulfilmentService service) : CoreExTaskActivity<string, string?>(executionContext)
{
    private readonly IOrderFulfilmentService _service = service.ThrowIfNull();

    protected override async Task<string?> OnRunAsync(TaskActivityContext context, string input)
    {
        return await _service.AuthorizePaymentAsync(input).ConfigureAwait(false);
    }
}
```

Activities are thin and retry-safe: they delegate to the application service, which owns state changes, the unit of work and outbox events, or to an application adapter for payment/warehouse integration. Application operations and downstream requests are idempotent because Durable Task can execute an activity more than once. Keep activity inputs and outputs as plain serializable values or records.

---

## Compensation and Retries

An orchestrated saga coordinates a sequence of local transactions. If a step fails before the pivot (the point of no return), compensating transactions counteract the effects of earlier committed steps; they do not roll back those transactions. See [choreography vs orchestration](./messaging.md#choreography-vs-orchestration) for how the two saga approaches differ.

**Apply this when:**
- Earlier steps have already committed side effects, for example inventory reservation or payment authorization.
- There is no distributed rollback mechanism.
- The compensating action itself must be durable and observable.

**Pattern:**

```csharp
public override async Task<OrderWorkflowResult> RunAsync(
    TaskOrchestrationContext context, OrderWorkflowRequest input)
{
    var reservationId = await context.CallActivityAsync<string>(
        nameof(ReserveInventoryActivity), input);

    try
    {
        return await context.CallActivityAsync<OrderWorkflowResult>(
            nameof(ChargePaymentActivity), input);
    }
    catch (TaskFailedException)
    {
        await context.CallActivityAsync(
            nameof(ReleaseInventoryActivity), reservationId);

        return new OrderWorkflowResult(
            input.OrderId,
            false,
            "Payment failed; reservation released.",
            context.CurrentUtcDateTime);
    }
}
```

**Retry policies:**

Configure retries on the activity call rather than burying retry logic inside the activity:

```csharp
var retryOptions = new TaskOptions(new RetryPolicy(
    maxNumberOfAttempts: 3,
    firstRetryInterval: TimeSpan.FromSeconds(5),
    backoffCoefficient: 2.0));

await context.CallActivityAsync<OrderWorkflowResult>(
    nameof(SubmitOrderActivity),
    input,
    retryOptions);
```

Retries re-execute the failed activity, not activities that already completed. Keep activity side effects idempotent.

`CoreExExceptionPropertiesProvider` makes CoreEx's `IsTransient` and `IsError` flags available to Durable Task's retry handler; register it in the worker services with `services.AddDurableTaskExceptionPropertiesProvider()` (the Durable Task Scheduler worker and Azure Functions Durable extension both consume it). Pass `DurableRetry.DefaultOptions` to use the shared policy: transient wins over error, known CoreEx errors fail fast, and unclassified failures receive bounded retries. The default programmer-error exceptions `ArgumentException` and `InvalidOperationException` fail fast. Without the provider, the policy falls back to exception types, so `.AsTransient()` cannot be recognized.

```csharp
await context.CallActivityAsync<OrderWorkflowResult>(
    nameof(SubmitOrderActivity),
    input,
    DurableRetry.DefaultOptions);
```

The default policy permits three total attempts, with retry delays of 5 and 10 seconds. `TransientException` and any `ExtendedException` marked with `.AsTransient()` retry even though `IsError` is also true. A non-transient CoreEx error such as `BusinessException` or `ValidationException` fails fast; a CoreEx exception with `IsError == false` and an unclassified failure are retried. Use `DurableRetry.CreateOptions(...)` to customize `maxNumberOfAttempts`, `firstRetryInterval`, `backoffCoefficient` or `nonRetriableExceptionTypes` for the activity's needs. Activities must be idempotent.

---

## Deterministic Execution

Orchestrators are replayed whenever the worker resumes. Every line of orchestrator code may run multiple times during replay. Non-deterministic logic inside the orchestrator will corrupt the execution history.

**Rules:**
- Do not read `DateTime.UtcNow` or `DateTimeOffset.UtcNow` directly inside an orchestrator. Use `context.CurrentUtcDateTime`.
- Do not generate random values or GUIDs inside an orchestrator.
- Do not perform I/O inside an orchestrator.
- Do not use `Task.Delay`; use `context.CreateTimer`.
- Do not read environment variables or configuration directly inside the orchestrator.

**Correct:**

```csharp
var processedAt = context.CurrentUtcDateTime;
```

The sample follows that rule by keeping business work inside activities and using `context.CurrentUtcDateTime` for durable timestamps.

---

## Fan-Out / Fan-In

Fan-out/fan-in describes a pattern where one orchestrator dispatches many parallel work items, waits for them all to complete, and then aggregates the results.

**Apply this when:**
- One business action must trigger work against a dynamic list of targets.
- The caller needs an aggregated result before proceeding.
- Individual branches may fail and need independent retries.
- The work list is not fixed at design time.

**Pattern:**

```csharp
[DurableTask]
public sealed class NotifyRecipientsOrchestration
    : TaskOrchestrator<NotifyRecipientsRequest, NotifyRecipientsResult>
{
    public override async Task<NotifyRecipientsResult> RunAsync(
        TaskOrchestrationContext context, NotifyRecipientsRequest input)
    {
        var tasks = input.RecipientIds.Select(id =>
            context.CallActivityAsync<NotificationOutcome>(
                nameof(SendNotificationActivity),
                new SendNotificationInput(id, input.MessageTemplate)));

        var outcomes = await Task.WhenAll(tasks);

        var failed = outcomes.Where(x => !x.Delivered).Select(x => x.RecipientId).ToList();
        return new NotifyRecipientsResult(outcomes.Length, outcomes.Count(x => x.Delivered), failed);
    }
}
```

`Task.WhenAll` is safe here because the inner tasks are durable activity calls, not raw background work.

---

## Batch Processing

Batch processing involves iterating over a variable-size list of work items and executing durable work for each item. Orchestration adds per-item checkpointing, independent retries, and controllable parallelism.

**Apply this when:**
- A scheduled job, import file, or upstream event delivers a list of items.
- The batch must survive worker restarts.
- Some items may fail without invalidating the whole batch.
- Throughput must be capped to protect downstream systems.

**Pattern:**

```csharp
[DurableTask]
public sealed class OrderBatchOrchestration
    : TaskOrchestrator<OrderBatchRequest, OrderBatchResult>
{
    private const int MaxConcurrency = 10;

    public override async Task<OrderBatchResult> RunAsync(
        TaskOrchestrationContext context, OrderBatchRequest input)
    {
        var results = new List<OrderWorkflowResult>();
        var queue = new Queue<string>(input.OrderIds);

        while (queue.Count > 0)
        {
            var window = Enumerable.Range(0, Math.Min(MaxConcurrency, queue.Count))
                .Select(_ => queue.Dequeue())
                .ToList();

            var tasks = window.Select(orderId =>
                context.CallActivityAsync<OrderWorkflowResult>(
                    nameof(ProcessSingleOrderActivity),
                    new ProcessSingleOrderInput(orderId)));

            results.AddRange(await Task.WhenAll(tasks));
        }

        return new OrderBatchResult(
            results.Count,
            results.Count(x => x.Accepted),
            results.Count(x => !x.Accepted));
    }
}
```

For very large batches, use sub-orchestrations to shard the work and keep orchestration histories compact.

---

## External Events and Human Approval

An orchestration can pause and wait for an event raised by an external system or a human actor, then resume with the event payload.

**Apply this when:**
- A step requires human approval.
- A third-party system responds asynchronously.
- A timeout should trigger a compensating or fallback path.

**Pattern:**

```csharp
[DurableTask]
public sealed class OrderApprovalOrchestration
    : TaskOrchestrator<OrderWorkflowRequest, OrderWorkflowResult>
{
    public override async Task<OrderWorkflowResult> RunAsync(
        TaskOrchestrationContext context, OrderWorkflowRequest input)
    {
        await context.CallActivityAsync(nameof(NotifyApproverActivity), input);

        using var timeoutCts = new CancellationTokenSource();
        var approvalTask = context.WaitForExternalEvent<bool>("ApprovalDecision", timeoutCts.Token);
        var timeoutTask = context.CreateTimer(context.CurrentUtcDateTime.AddHours(48), timeoutCts.Token);

        var winner = await Task.WhenAny(approvalTask, timeoutTask);
        timeoutCts.Cancel();

        if (winner == timeoutTask || !approvalTask.Result)
        {
            await context.CallActivityAsync(nameof(CancelOrderActivity), input.OrderId);
            return new OrderWorkflowResult(
                input.OrderId,
                false,
                "Approval not received within deadline.",
                context.CurrentUtcDateTime);
        }

        return await context.CallActivityAsync<OrderWorkflowResult>(
            nameof(SubmitOrderActivity),
            new SubmitOrderActivityInput(input.OrderId, input.Amount, input.Currency, input.RequestedBy));
    }
}
```

An external caller raises the event with `DurableTaskClient.RaiseEventAsync`.

---

## Auditability and Replay

The Durable Task runtime stores execution history for every orchestration instance: inputs, outputs, activity timing, and status transitions. That gives a built-in audit trail and a basis for replay-aware diagnostics.

**Querying instance status:**

```csharp
var metadata = await client.GetInstanceAsync(orderId, getInputsAndOutputs: true);
```

`OrchestrationMetadata` provides runtime status, timestamps, inputs, outputs, and failure details.

Use a caller-supplied or business-key-derived instance ID when idempotent scheduling matters. That ties the durable history directly to the business entity and prevents duplicate scheduling.

---

## DTS Dashboard for Observability and Management

The DTS dashboard provides a unified operational view of orchestrations, activities, and entities. It is useful for both day-to-day observability and active management actions.

### What it provides

- Instance-level visibility: runtime status, duration, input and output payloads, and failure details.
- Execution flow insight: orchestration timelines including fan-out and fan-in activity branches.
- Operational controls: pause, terminate, and restart operations for orchestration instances.
- Query and filtering: locate instances by status, age, name, or identifier patterns.
- Troubleshooting support: correlate orchestration history with application logs and traces.

### Why it matters locally

The same dashboard experience is available when using the local emulator. That means developers can test workflows and inspect execution behavior on their workstation without deploying to Azure.

In this repository, the emulator dashboard is exposed on `http://localhost:8082`.

Typical local workflow:

1. Start the emulator and run the worker host.
2. Schedule or trigger orchestration instances.
3. Open `http://localhost:8082` and select the task hub.
4. Inspect timelines, activity outcomes, and instance metadata to verify behavior.
5. Use management actions as needed during testing and debugging.

### Relationship to OpenTelemetry

The dashboard and OpenTelemetry traces are complementary:

- DTS dashboard is orchestration-centric and state-history centric.
- OpenTelemetry is distributed-call centric across services and infrastructure.

Using both gives complete coverage: orchestration state transitions plus end-to-end dependency traces.

---

## CoreEx Integration (CoreEx.DurableTask)

The [`CoreEx.DurableTask`](../src/CoreEx.DurableTask/README.md) package adds CoreEx conventions to the Durable Task SDK without owning the host; worker, client and backend registration remain as shown below.

| Concern | Use |
|---|---|
| Correlation, tenant and user in activities | Derive orchestrators from `CoreExTaskOrchestrator<TInput, TOutput>` and activities from `CoreExTaskActivity<TInput, TOutput>`; the `DurableContext` envelope travels in the input (`DurableInput<T>`) and establishes the scoped `ExecutionContext` per activity. |
| Idempotent starts | `DurableTaskClient.StartIfAbsentAsync(name, instanceId, value)`, using the business key as the instance ID; an existing instance is never terminated or replaced. |
| Awaiting a command's reply | `NewRequestId(context)` for the command `Id`, then `WaitForReplyAsync(context, requestId, timeout)` (`null` on timeout); a derived `DurableReplySubscriber` in the requester's Subscribe host raises each reply on the per-request wait name `Reply:{requestId}` (an orchestration-internal external event name, not a message title), so concurrent requests are supported. |
| Owning a deferred reply | Pass the `EventReplyContext` from `DeferReply()` to `StartIfAbsentAsync`; the final activity calls `DurableContext.TryCreateReply()` / `TryCreateFailedReply(...)` and adds the reply to the unit of work with the completion state. |

The SDK has no worker middleware and orchestration tags are not visible to activities, which is why the context travels in the input. See [messaging orchestration practices](./messaging.md#orchestration-practices) for when to use replies, events and timeouts.

---

## Project Layout

The Orders sample keeps the orchestration in its own host and the business logic in the usual layers. Shopping's synchronous Products reservation remains a checkout concern; the Orders saga coordinates payment and the later physical shipment, rather than reserving inventory a second time:

| Project | Responsibility |
|---|---|
| `Contoso.Orders.Application` | Places orders from the Shopping basket event, exposes read and fulfilment services, and defines payment, warehouse and orchestration adapter interfaces; no Durable Task dependency. |
| `Contoso.Orders.Infrastructure` | Implements the adapters and typed HTTP clients; starts the orchestration through `DurableTaskClient.StartIfAbsentAsync`. |
| `Contoso.Orders.Api` | Read-only order GET/query endpoints; checkout and order placement are event-driven, not API mutations. |
| `Contoso.Orders.Relay` | Relays orders' outbox messages to Service Bus: events to `contoso`, the start command to `contoso-orders`, and warehouse commands to `contoso-products`. The Products relay sends the shipment reply to `contoso-orders`. |
| `Contoso.Orders.Subscribe` | Consumes `basket.checkedout` from the `orders` topic subscription, places the order and writes `order.process`; consumes that command to start the saga and consumes deferred shipment replies to raise orchestration external events. |
| `Contoso.Orders.Orchestrator` | Durable Task worker host; orchestrators and activities (`OrderTasks.Register`) run the payment-and-dispatch saga. |
| `Contoso.Products` | Owns warehouse stock and shipment state. The `shipment.request` command persists a pending shipment and its reply context; later dispatch/cancel atomically publishes the reply and shipment event via the Products outbox. |

```mermaid
sequenceDiagram
    participant Shopping as Shopping checkout
    participant SRelay as Shopping.Relay
    participant SB as Service Bus
    participant OSub as Orders.Subscribe
    participant ODB as Orders DB (outbox)
    participant ORelay as Orders.Relay
    participant DTS as Durable Task Scheduler
    participant Orc as Orders.Orchestrator
    participant Products as Products warehouse
    participant PDB as Products DB (outbox)
    participant PRelay as Products.Relay
    Shopping->>SRelay: basket.checkedout (outbox, stock already reserved at checkout)
    SRelay->>SB: Publish to contoso topic
    SB->>OSub: basket.checkedout
    OSub->>ODB: Place order (id = basket id) + placed event + order.process command
    ODB-->>ORelay: Read committed outbox messages
    ORelay->>SB: Publish order.process to contoso-orders queue
    SB->>OSub: order.process
    OSub->>DTS: StartIfAbsentAsync(instanceId = order id)
    DTS->>Orc: Run order workflow
    Orc->>Orc: Authorize payment via activity
    Orc->>ODB: Request shipment activity enqueues shipment.request with ReplyTo=orders
    Orc->>Orc: Wait for reply by request ID
    ODB-->>ORelay: Read committed shipment request
    ORelay->>SB: Publish to contoso-products queue
    SB->>Products: shipment.request
    Products->>PDB: Persist pending shipment + reply context
    Note over Products,PDB: Reply is deferred while warehouse processes the shipment
    Products->>PDB: Dispatch: status + shipment event + succeeded reply (one transaction)
    PDB-->>PRelay: Read committed reply
    PRelay->>SB: Publish reply to contoso-orders queue
    SB->>OSub: Deferred shipment reply
    OSub->>DTS: Raise external event for order instance
    DTS->>Orc: Resume on shipment reply
    Orc->>ODB: Record dispatch activity commits state + event
    Orc->>Orc: Capture payment using an activity
```

Every host that dynamically registers the Infrastructure services registers a `DurableTaskClient` (the adapter's dependency), consistent with how the hosts register every typed HTTP client used by Infrastructure adapters.

---

## Worker Host Setup

For a new worker in an existing layered CoreEx solution, run `dotnet new coreex-orchestrator -n Company.Product.Domain.Orchestrator` from the solution root. Add `src/Company.Product.Domain.Orchestrator` and `tests/Company.Product.Domain.Test.Orchestrator` to the solution. The template uses the solution's central package versions and emits an echo workflow/activity and in-memory tests, not a database, start endpoint, broker, or saga. Use a matching CoreEx template release and add any missing Durable Task package versions to the existing policy rather than replacing the root files.

With the AI assets installed, use `/coreex-scaffold` to add the worker, `/coreex-orchestration` to implement or change its workflows, and `/coreex-orchestration-e2e` to add a new process including its start boundary and tests.

The `Contoso.Orders.Orchestrator` host follows the standard CoreEx host shape (execution context, reference data, caching, SQL Server unit of work and outbox publisher) as its activities invoke the application services, and adds the worker:

```csharp
var durableTaskScheduler = builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler");
builder.Services.AddDurableTaskWorker().AddTasks(OrderTasks.Register).UseDurableTaskScheduler(durableTaskScheduler);
builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(durableTaskScheduler));

builder.WithCoreExTelemetry()
    .WithCoreExSqlServerTelemetry()
    .WithCoreExDurableTaskTelemetry()
    .UseOtlpExporter();
```

The tests replay the host's registration (`ConfigureRegistryFromHost()`), so the in-memory test host executes exactly the registered orchestrators and activities.

---

## Client Registration

Any host that needs to schedule or query orchestrations registers the standard client:

```csharp
builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler")));
```

Application code does not use the client directly; it depends on an adapter (`IOrderProcessAdapter`) whose Infrastructure implementation uses the client.

---

## Testing

`Contoso.Orders.Test.Orchestrator` uses `UnitTestEx.DurableTask` with the host's own `ApiTester`: the real orchestrator and activities execute in the in-memory Durable Task host, using the host's application services against the real database and mocked payment/warehouse boundaries. `UseDurableTask()` removes only the host's Durable Task Scheduler worker before the host is built (other hosted services keep running), and `ConfigureRegistryFromHost()` replays the host's own `AddTasks(...)` registrations:

```csharp
protected override void OnConfiguration() => Test.UseDurableTask();

await using var run = await Test.DurableTask().ConfigureRegistryFromHost()
    .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
    .StartAsync(input);

var result = await run.WaitForCompletionAsync();
result.AssertCompleted();
```

`Contoso.Orders.Test.Subscribe` verifies basket-event order placement, command-to-orchestration start and deferred-reply delivery against the DTS emulator; no worker runs, so started instances remain pending and are purged. `Contoso.Test.Aspire` exercises the real cross-domain flow: successful dispatch and capture, payment decline and inventory release, warehouse cancellation and payment void, and capture failure after dispatch with an alert and no order cancellation.

---

## Running Locally

The `coreex-orchestrator` template does not edit the root `docker-compose.yml`; merge the `dts-emulator` service shown in the generated worker's `AGENTS.md` into it, keeping `DTS_TASK_HUB_NAMES` aligned with the connection string's `TaskHub` (`default`). Start the scheduler separately. For standalone local runs, select Development explicitly: `dotnet run --project src/Company.Product.Domain.Orchestrator --environment DOTNET_ENVIRONMENT=Development`. For a new Aspire AppHost, opt in with `--has-orchestrator true` after the worker exists. The AppHost supplies the worker's HTTP endpoint, passes along its environment so the worker loads the matching settings, and passes `ConnectionStrings:DurableTaskScheduler` through an external resource. Worker readiness is not a scheduler or workflow execution test.

This repository includes the DTS emulator in [docker-compose.yml](../docker-compose.yml) (task hubs `default` and `orders`). Start the sample infrastructure:

```bash
podman compose -f docker-compose.yml up -d
```

For an interactive run, follow the sample's [database setup and Aspire startup guide](https://github.com/Avanade/CoreEx/blob/main/samples/docs/aspire.md). The AppHost wires the real Shopping, Orders and Products hosts plus the local payment-gateway mock:

```bash
dotnet run --project samples/aspire/Contoso.Aspire
```

For automated coverage, run the Orders tests with the service containers already running but without starting a separate AppHost. The fixture starts its own AppHost and resets its test infrastructure:

```bash
dotnet test samples/aspire/Contoso.Test.Aspire --framework net10.0 --filter "FullyQualifiedName~Orders_Checkout"
```

The Orders hosts connect to `http://localhost:8080`, task hub `orders`, with `Authentication=None`; the Durable Task dashboard is at `http://localhost:8082`. An existing emulator container must be recreated when its task hub configuration changes. The payment gateway is a WireMock stub in Aspire; it does not call an external payment service.
