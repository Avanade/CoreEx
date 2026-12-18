# Messaging with CoreEx

This guide explains how CoreEx messaging fits together: events and commands, the transactional outbox, receiving and settlement, duplicates, command replies, tracked operations, and when to reach for orchestration. It is a conceptual guide; each section links to the package documentation that owns the detail.

## Table of Contents

- [At a glance](#at-a-glance)
- [Transport model and terminology](#transport-model-and-terminology)
- [The message envelope: EventData and CloudEvents](#the-message-envelope-eventdata-and-cloudevents)
- [Events vs commands](#events-vs-commands)
- [Publishing: transactional outbox and relay](#publishing-transactional-outbox-and-relay)
- [Receiving: settlement and error handling](#receiving-settlement-and-error-handling)
- [Duplicates and the inbox](#duplicates-and-the-inbox)
- [Unmatched messages](#unmatched-messages)
- [Command replies](#command-replies)
- [Tracked operations](#tracked-operations)
- [Orchestration guidance](#orchestration-guidance)
- [Related documentation](#related-documentation)

## At a glance

| Need | Use | Delivery |
|---|---|---|
| Tell anyone interested that something happened | Domain event (`MessageType.Event`) on the shared broadcast destination | At least once, via the outbox |
| Ask exactly one domain to do something | Command (`MessageType.Command`) on the owning domain's command destination | At least once, via the outbox |
| Learn the outcome of a command you sent | Command reply (`EventData.ReplyTo`) | Automatic: best effort. Deferred: durable via the replier's outbox |
| Let an HTTP client poll a long-running in-domain request | Tracked operation (`/operations/{id}`) | Durable state in the operation store |
| Coordinate several steps, waits, timeouts and compensation | Orchestration (Durable Task) | Durable, replayed workflow state |

Every CoreEx message delivery is at least once. Handlers must be idempotent, and anything that matters must be persisted in the same transaction as the messages it causes.

## Transport model and terminology

CoreEx messaging is described in broker-neutral terms: a **destination** (resolved by `IDestinationProvider`), a **partition key** (ordering scope), and a **settlement** outcome (complete, retry, dead-letter). A transport maps these onto its own primitives. CoreEx ships an Azure Service Bus transport (`CoreEx.Azure.Messaging.ServiceBus`); the samples, and the diagrams in this guide, use it. Terms such as *queue*, *topic*, *subscription* and *session* in this guide refer to that Service Bus topology unless stated otherwise.

Brokers fall into two broad models, and the difference matters more than the names:

- **Queue-based brokers** (Azure Service Bus, RabbitMQ) track each message individually. A message is locked to one competing consumer and then completed, abandoned (redelivered) or dead-lettered on its own, regardless of the messages around it.
- **Log-based brokers** (Apache Kafka, Azure Event Hubs) append messages to partitioned, retained logs. A consumer group reads each partition in order and records how far it has got (its offset); there is no per-message settlement, lock or dead-letter.

The mapping below is analogous, not equivalent; CoreEx does not provide a Kafka transport, and a log-based transport would need to supply the mechanisms marked as application-built.

| CoreEx concept | Azure Service Bus (queue-based) | Kafka (log-based) |
|---|---|---|
| Broadcast destination (events) | Topic, with a subscription per consuming domain | Topic, with a consumer group per consuming domain |
| Command destination (one owning domain) | Queue | Topic consumed only by the owning domain's consumer group |
| Partition key (ordering scope) | Session: ordered and locked per key, unbounded keys | Partition: keys hashed onto a fixed number of partitions, so unrelated keys share an order |
| Scale-out | Competing consumers per entity, or per session | At most one consumer per partition within a group |
| Settle success | Complete the message | Commit the offset |
| Retry | Abandon (or lock expiry) for redelivery, up to the max delivery count | Application-built: retry in place (blocks the partition) or forward to a retry topic (breaks per-key order) |
| Dead-letter | Built-in dead-letter sub-queue | Application-built dead-letter topic |
| Redelivery after failure | Lock lost or abandoned | Re-read from the last committed offset after a restart or rebalance |

The consequences for handler design are the same either way: delivery is at least once, so handlers are idempotent; ordering holds only within a partition key; and a failing message must end up retried or parked somewhere deliberate. On a log, advancing the offset past a failure without forwarding the message loses it, and blocking on it stalls every other key in the partition, so retry and dead-letter choices are an explicit trade-off between per-key order and throughput rather than broker defaults.

## The message envelope: EventData and CloudEvents

`EventData` is the in-process model that application code creates and subscribers receive; a [CloudEvent](https://github.com/cloudevents/spec) is the wire contract that other domains depend on. `IEventFormatter` (default `EventFormatter`) converts between them in both directions: on publish it formats the `EventData` (title, partition key, tenant, trace context) and maps it to a CloudEvent; on receipt it maps the CloudEvent back to `EventData` before subscriber dispatch. Outboxes persist the formatted CloudEvent, so what the relay publishes is exactly what was formatted inside the producing transaction. The `Native` representation is the exception: only the payload is sent (see [Native publishing](../src/CoreEx.Events/README.md#native-publishing)).

The mapping is what enables most CoreEx messaging capabilities, so treat it as part of the contract:

| `EventData` | CloudEvent attribute | Enables |
|---|---|---|
| `Id` | `id` | Message identity; the usual inbox deduplication key; becomes a reply's `CausationId` |
| `Title` (default `[prefix.]{domain}.{entity}.{action}[.v{major}]`, lowercase) | `type` | Routing: `[Subscribe]` title patterns, broker subscription filters, and major schema version in the name |
| `Source` | `source` | Origin; optional `[Subscribe]` source pattern |
| `Key` | `subject` | Entity identity; copied to a reply's `Key` (for example, to locate an orchestration instance) |
| `Timestamp` | `time` | When the event occurred |
| `PartitionKey` (defaults to `Key`) | `partitionkey` ([partitioning](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/partitioning.md)) | Ordering scope; Service Bus session |
| `TenantId` | `tenantid` | Tenant consistency: checked against the subscriber's `ExecutionContext` (`TenantIdMismatchHandling`) |
| `UserType` / `UserId` | `authtype` / `authid` ([auth context](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/authcontext.md)) | Originating identity available to consumers |
| `CorrelationId` / `CausationId` | `correlationid` / `causationid` | End-to-end correlation; reply matching |
| `MessageType` | `messagetype` (omitted for events) | Event vs command handling; reply eligibility |
| `ReplyTo` / `ReplyPartitionKey` | `replyto` / `replypartitionkey` | Reply destination and ordering |
| `TraceParent` / `TraceState` / `TraceBaggage` | `traceparent` / `tracestate` / `baggage` ([distributed tracing](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/distributed-tracing.md)) | Traces across asynchronous hops, including outbox relay links |
| `DataSchema` / `DataSchemaVersion` | `dataschema` / `dataschemaversion` | Payload schema versioning |
| `Data` / `DataRef` | `data`, `datacontenttype` / `dataref` ([dataref](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/dataref.md)) | Payload; claim-check |
| `Attributes` | extension attributes | Extensions such as `replyoutcome`/`replyerrorcode`; names prefixed with `_` stay in-process and are never published |

Rules that follow from this:

- **The title is a stable routing identifier.** It identifies what kind of message this is and is what consumers subscribe to; never put per-instance data in it. Instance data belongs in `Key`, `PartitionKey`, `CorrelationId`/`CausationId` or attributes.
- **Attributes carry small metadata, not business state.** They are visible to every consumer and to broker filtering; the payload belongs in `Data` (or `DataRef`).
- **Attribute names are a shared wire contract.** `EventFormatter` lets them be renamed, but every producing and consuming domain must agree; renaming one is a breaking change.
- **Version payloads deliberately.** A breaking payload change gets a new major version (and therefore a new title); additive changes keep the title.

See [`CoreEx.Events`](../src/CoreEx.Events/README.md) for formatter options, claim-check behaviour and Service Bus structured/binary modes.

## Events vs commands

An **event** states a fact in the past tense (`contoso.products.product.created`). The publisher does not know or care who listens; any number of domains subscribe. A **command** is an instruction addressed to one domain (`contoso.products.allocation.allocate`), and only that domain consumes it; a command is never subscribed to by another domain.

`NamedDestinationProvider` (the default for new solutions) encodes the difference in routing: events go to the shared broadcast destination, commands to the owning domain's `{destination}-{domain}` command destination, and replies to the requester's own command destination. The sample's Service Bus topology realises these as a topic, queues and the requester's queue respectively:

```mermaid
flowchart LR
    subgraph Products
        PP[Publisher]
    end
    PP -- "event: product.created" --> T[(topic: contoso)]
    T --> SO[Orders subscription]
    T --> SS[Shopping subscription]
    O[Orders] -- "command: allocation.allocate" --> Q[(queue: contoso-products)]
    Q --> PS[Products.Subscribe]
    PS -- "reply" --> QO[(queue: contoso-orders)]
    QO --> OS[Orders.Subscribe]
```

Commands create coupling: the sender knows the receiver and its contract. Prefer events between domains, and use a command when the sender genuinely needs a specific domain to act (and possibly to learn the outcome). See [event vs command destination routing](./capabilities.md#event-vs-command-destination-routing) and [`CoreEx.Events`](../src/CoreEx.Events/README.md).

## Publishing: transactional outbox and relay

Application services add `EventData` to `IUnitOfWork.Events` inside `TransactionAsync`. With an outbox configured, the events are written to an outbox table (or the Cosmos container) in the same transaction as the business change, so either both commit or neither does. A separate Relay host later forwards them to the broker in order per partition key.

```mermaid
sequenceDiagram
    participant Svc as Application service
    participant DB as Database (business + outbox)
    participant Relay as Relay host
    participant SB as Broker (e.g. Service Bus)
    Svc->>DB: BEGIN
    Svc->>DB: write business state
    Svc->>DB: write outbox event(s)
    Svc->>DB: COMMIT
    loop Poll / change feed
        Relay->>DB: claim batch (lease)
        Relay->>SB: send
        Relay->>DB: mark dispatched
    end
```

The relay can send a batch more than once (for example, after a crash between send and mark), so the outbox gives *no lost messages*, not *exactly once*. Publishing directly to the broker skips the outbox; use it only where there is no local state to keep consistent (for example, a database-free forwarding flow), and tolerate duplicates. The destination is resolved when the event is added, so a routing error fails the unit of work rather than the relay. See [Unit-of-work with integrated outbox](./capabilities.md#unit-of-work-with-integrated-outbox) and [Outbox relay](./capabilities.md#outbox-relay-with-partitioning).

## Receiving: settlement and error handling

A receiver (for Service Bus, a queue or subscription receiver, or an Azure Functions trigger) hands each message to a subscriber; `SubscribedManager` dispatches it to the matching `SubscribedBase` handler, and subscriber behaviors wrap the handler. The handler's outcome is classified by `ErrorHandling`, which determines how the message is settled (the table uses Service Bus settlement; a log-based transport would map these onto offset commits and its own retry and dead-letter destinations):

| Classification | Typical cause | Settlement |
|---|---|---|
| (success) | Handler succeeded | Completed |
| `CompleteAsSilent` / `CompleteAsInformation` / `CompleteAsWarning` / `CompleteAsError` | Expected terminal outcome (for example, not found) | Completed, logged at the given level |
| `Retry` | Transient failure (`IExtendedException.IsTransient` with `AutoTransientHandling`) | Retried in-process (`MessageResiliency`), then abandoned for broker redelivery, or converted as per the receiver's `RetryErrorHandling` |
| `DeadLetter` | Poison or invalid message | Dead-lettered |
| `None` | Unhandled exception | Handled as per the receiver's `UnhandledErrorHandling` (for example, retried or dead-lettered) |
| `Catastrophic` | The receiver cannot safely continue | Bubbles to the host as `EventSubscriberCatastrophicException` |

Service Bus also dead-letters by itself when a message exceeds its maximum delivery count or TTL; CoreEx never observes those outcomes. Set the receiver's `MaxDeliveryCount` (or `FunctionServiceBusOptions.MaxDeliveryCount`) to the entity's maximum delivery count so the final retrying delivery is settled by CoreEx as per `MaxDeliveryErrorHandling` (default `DeadLetter`) instead, which produces a terminal outcome (and a failure reply where one is requested). See [`CoreEx.Events.Subscribing`](../src/CoreEx.Events/Subscribing/README.md) and [`CoreEx.Azure.Messaging.ServiceBus`](../src/CoreEx.Azure.Messaging.ServiceBus/README.md).

## Duplicates and the inbox

At-least-once delivery means a handler can see the same message twice: relay resend, broker redelivery after an abandoned or lost lock, or a requester retry. Prefer handlers that are naturally idempotent (upsert by key, conditional state transitions, ETags). Where that is impractical, an application-provided `IEventSubscriberInbox` (`SubscribedManager.RequiresInbox(...)` or `SubscribedBase.RequiresInboxCheck`) checks the message before the handler runs; a duplicate is classified as a skip using `InboxFailureHandling` and receives no reply. An inbox record must be written in the same transaction as the handler's effects to be reliable.

## Unmatched messages

A message that no subscriber matches is settled using `SubscribedManager.NotSubscribedHandling` without running behaviors. A behavior can opt in with `ISubscriberBehavior.IncludeUnmatched`, in which case the message is decoded and only the opted-in behaviors run with `args.IsUnmatched` set. `ReplyToSubscriberBehavior` opts in by default so a command with no handler (for example, an unsupported version) receives a `Failed` reply with the `NotSubscribed` error code; disable that on receivers that also see other domains' messages. Unmatched events on the shared broadcast destination are normal: every domain sees every event and subscribes to a few.

## Command replies

A requester sets `EventData.ReplyTo` to its own domain (and optionally `ReplyPartitionKey`) on a command. Replies are titled `{request-title}.reply.succeeded` or `.reply.failed`, carry the `replyoutcome` and `replyerrorcode` attributes, and use the request ID as their `CausationId`. Requesters must time out and deduplicate by `CausationId` either way. See [best-effort command replies](../src/CoreEx.Events/README.md#best-effort-command-replies) and [deferred command replies](../src/CoreEx.Events/README.md#deferred-command-replies).

### Automatic replies

`ReplyToSubscriberBehavior` replies after the command settles: `Succeeded` for a completed success, `Failed` for a terminal `CompleteAs*` failure or a dead-letter. The handler needs no reply code, but can attach a result with `args.SetReplyResultData(...)`. The reply is published directly to the broker after settlement, independently of the handler's outbox, so it is **best effort**: a crash between settlement and send loses it.

```mermaid
sequenceDiagram
    participant R as Requester
    participant Q as Target command destination
    participant H as Target handler
    participant B as ReplyToSubscriberBehavior
    participant RQ as Requester command destination
    R->>Q: command (ReplyTo = requester)
    Q->>H: deliver
    H-->>Q: success / terminal failure
    Q-->>B: settled
    B->>RQ: reply (best effort)
    RQ->>R: reply.succeeded / reply.failed
```

### Deferred replies

Where the command starts work that completes later (for example, an allocation back-ordered until stock arrives), the automatic reply would only acknowledge receipt. The handler takes ownership instead: `args.DeferReply()` returns a serializable `EventReplyContext` and stops the automatic success reply. The handler persists the context with its state and commits; later, the code that completes the work adds `EventData.CreateReply(context)` (or `CreateFailedReply(...)`) to the outbox in the same transaction as the completion state, so the reply is **durable**.

```mermaid
sequenceDiagram
    participant R as Requester
    participant H as Target handler
    participant DB as Target database
    participant W as Later work (e.g. restock)
    participant RQ as Requester command destination
    R->>H: command (ReplyTo = requester)
    H->>H: context = args.DeferReply()
    H->>DB: COMMIT pending state + context (final action)
    Note over H: success: automatic reply suppressed
    W->>DB: BEGIN, complete work
    W->>DB: outbox: CreateReply(context)
    W->>DB: COMMIT
    DB-->>RQ: relay sends reply
    RQ->>R: reply.succeeded
```

Rules that keep deferral safe:

- **A deferral stands only if the attempt succeeds.** If the deferring attempt fails terminally, the automatic `Failed` reply is still sent, because the context was never persisted and nobody else would reply. Committing the context must therefore be the handler's last action.
- **Redelivery is normal.** On a redelivered command, call `DeferReply()` again and keep the stored context, or reply straight away where the work has meanwhile completed.
- **Invalid requesters are rejected up front.** `DeferReply()` validates the reply destination, so a bad `ReplyTo` dead-letters the command instead of breaking the later transaction that publishes the reply.
- **Context attributes are metadata, not state.** `EventReplyContext.Attributes` carry small correlation values copied onto the reply, added by the handler or an extension with `WithAttribute`; requesters correlate replies by `CausationId` and `Key`, not by echoed request attributes. Business state belongs in the handler's own tables.
- **Formatting is shared.** Register one `EventReplyOptions` so automatic and deferred replies use the same title and failure formatting.
- **Not within tracked operations.** Completing a tracked operation would misreport deferred work as finished, so `DatabaseOperationSubscriberBehavior` rejects a deferral.

There is no interim "accepted" reply: if a caller needs progress, expose it as a tracked operation or domain events.

## Tracked operations

A tracked operation gives an HTTP client a durable handle on asynchronous in-domain work: the API creates an operation row and a self-addressed command in one transaction and returns `202 Accepted` with `/operations/{id}`; the domain's subscriber (wrapped by `DatabaseOperationSubscriberBehavior`) claims the operation, runs the handler, and completes the operation atomically with the business effects. The client polls status, fetches the result, or requests cancellation. Tracked operations suit single-command work owned by one domain; they are not a workflow engine. See [async operations design](./design/async-operations-design.md) and [tracked relational subscribers](../src/CoreEx.Database/README.md#tracked-relational-subscribers).

## Orchestration guidance

### Choosing the mechanism

| Question | Prefer |
|---|---|
| Does another domain need to know something happened, without the publisher caring who? | Domain event |
| Does the sender need one specific domain to act, and to know the result? | Command with reply (automatic when a best-effort outcome at settlement is enough, deferred when the outcome must be sent durably) |
| Does an external client need to poll the progress and result of one domain's asynchronous work? | Tracked operation |
| Are there several steps, waits, timeouts or compensations whose state must survive restarts? | Orchestration |

### Choreography vs orchestration

A [saga](https://learn.microsoft.com/en-us/azure/architecture/patterns/saga) coordinates a business transaction as a sequence of local transactions across services. Each participant commits locally; there is no distributed rollback. If a step fails before the **pivot** (the point of no return), **compensating transactions** counteract earlier **compensable transactions**. After the pivot, **retryable transactions** should be idempotent and drive the workflow forward. Choreography and orchestration are two ways to coordinate a saga; not every event-driven flow or orchestration is a saga.

In [choreography](https://learn.microsoft.com/en-us/azure/architecture/patterns/choreography), each participating service decides what to do in response to messages and publishes its own outcomes. There is no central orchestrator. This works well for a small number of loosely coupled reactions, but tracing overall progress and coordinating dependencies, timeouts or compensation gets harder as the workflow grows.

In **orchestration**, a central orchestrator owns the process state and decides what happens next. Participants still own their business rules and local transactions. In CoreEx, a Durable Task orchestration can send commands through activities, wait for replies or events, apply timeouts and coordinate compensation. Use it when the workflow benefits from an explicit owner for these decisions. See [orchestration with the Durable Task SDK](./orchestration.md) for hosting and implementation guidance.

### Orchestration practices

In Contoso, Shopping publishes `basket.checkedout` without directing what consumers do with it. Orders reacts to that event, then explicitly orchestrates its post-checkout fulfilment saga. Before dispatch, compensation can release or reverse the checkout reservation and void an existing payment authorization. A dispatch timeout means the outcome is unknown: Orders emits `dispatchoverdue` and keeps waiting rather than cancelling. Physical dispatch is the pivot: the goods have gone out, so Orders records dispatch and retries payment capture rather than cancelling the shipment. If capture still fails, Orders leaves the order dispatched and publishes `paymentcapturefailed` for manual intervention.

```mermaid
sequenceDiagram
    participant Shopping as Shopping checkout
    participant SRelay as Shopping.Relay
    participant Topic as contoso topic
    participant OSub as Orders.Subscribe
    participant ORelay as Orders.Relay
    participant Queue as contoso-orders queue
    participant Orch as Orders orchestration
    participant Products as Products warehouse
    participant PRelay as Products.Relay
    Shopping->>SRelay: basket.checkedout (outbox, stock reserved at checkout)
    SRelay->>Topic: Publish event
    Topic->>OSub: basket.checkedout
    OSub->>ORelay: Order + placed event + order.process (outbox)
    ORelay->>Queue: order.process command
    Queue->>OSub: order.process
    OSub->>Orch: StartIfAbsentAsync(instanceId = order id)
    Orch->>Orch: Authorize payment
    Orch->>ORelay: shipment.request (outbox, ReplyTo = orders)
    ORelay->>Products: shipment.request
    Products->>Products: Persist shipment + deferred reply context
    Note over Products: No immediate reply (warehouse dispatches later)
    Products->>PRelay: Shipment state + reply (one outbox transaction)
    PRelay->>Queue: Reply with CausationId = request Id
    Queue->>OSub: Deferred reply
    OSub->>Orch: Raise per-request external event
    Orch->>Orch: Record dispatch, then capture payment
```

- **Start through the outbox.** Saving business state and then calling the orchestration client is a dual write: the start can fail after the commit. Instead, write the state and a self-addressed "process" command in one outbox transaction; the subscriber starts the orchestration with a deterministic instance ID (for example, the order ID) and treats "already exists" as success (`CoreEx.DurableTask` `StartIfAbsentAsync`).
- **Keep orchestrations deterministic and activities thin.** Orchestrator code replays, so it performs no I/O; activities call application services or adapters, which own business rules and transactions.
- **Send commands from activities via the outbox.** An activity that changes local state and sends a command writes both in one unit of work. Activities can be retried, so the command and its handler must tolerate duplicates.
- **Wait on replies, not broadcast events,** when the orchestration is waiting for a specific command's outcome: a reply goes only to the requester's command destination and its `Key` (set to the instance ID on the command) identifies the instance to raise the event on. Waiting on another domain's broadcast events couples the process to that domain's event model. With `CoreEx.DurableTask`, the command `Id` is a deterministic `NewRequestId`, a `DurableReplySubscriber` raises the reply on the per-request event and `WaitForReplyAsync` awaits it, so concurrent requests each receive their own reply.
- **Pair every wait with an explicit timeout policy.** Use a durable timer and make clear whether expiry terminates the process, triggers compensation, or escalates while continuing to wait. Supply durations as orchestration input so tests can shorten them. In the Orders sample, a dispatch timeout publishes a `dispatchoverdue` event and keeps waiting for the same shipment reply; it does not cancel the shipment.
- **When a timeout is terminal, make cancellation final.** The orchestration sends an idempotent cancel command, and the receiving domain treats cancellation as terminal whichever arrives first, so a late success is undone rather than resurrecting the process. Do not send a terminal cancel for an escalation-only timeout.
- **Expect late and duplicate replies.** A reply raised on a finished instance is discarded, and duplicates arrive by `CausationId`; the subscriber that raises events must tolerate both (`DurableReplySubscriber` ignores replies for missing or finished instances).
- **When the orchestration owns a reply,** carry the `EventReplyContext` from `DeferReply()` in the orchestration input (`DurableContext.Reply`), and make starting the orchestration the deferring handler's final action. The orchestration's final activity creates the reply with `CreateReply`/`CreateFailedReply`, writing it through the outbox with the final state; handled failures reply `Failed` after compensation. A terminated instance sends nothing, so the requester still needs its own timeout.
- **Establish the execution context in activities.** Activities run outside a CoreEx request or subscriber scope; propagate correlation and tenant through the orchestration input and establish an `ExecutionContext` per activity before calling services that publish or persist; `CoreEx.DurableTask` does this with the `DurableContext` envelope and `CoreExTaskActivity`.

## Related documentation

- [`CoreEx.Events`](../src/CoreEx.Events/README.md): `EventData`, formatting, publishing, subscribing, behaviors and replies.
- [`CoreEx.Azure.Messaging.ServiceBus`](../src/CoreEx.Azure.Messaging.ServiceBus/README.md): the shipped transport; Service Bus publishing, receivers, sessions and settlement.
- [`CoreEx.Database`](../src/CoreEx.Database/README.md): relational outbox relay and tracked subscribers.
- [`CoreEx.Cosmos`](../src/CoreEx.Cosmos/README.md): Cosmos transactional outbox and change-feed relay.
- [Async operations design](./design/async-operations-design.md): tracked operations end to end.
- [Orchestration with the Durable Task SDK](./orchestration.md): Durable Task hosting and patterns.
- [`CoreEx.DurableTask`](../src/CoreEx.DurableTask/README.md): execution context propagation, idempotent starts and reply waits for orchestrations.
- [Capabilities](./capabilities.md): the wider CoreEx capability catalog.
