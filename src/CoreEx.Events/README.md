# CoreEx.Events

> Provides the CoreEx event publishing and subscribing infrastructure: `EventData` ↔ CloudEvents formatting, a two-phase queue-then-publish pipeline, and configurable subscriber dispatch with structured error handling.

## Overview

`CoreEx.Events` is the messaging backbone of the CoreEx framework. It defines the contracts and base implementations used by every host that sends or receives integration events — whether those are Azure Service Bus messages, outbox-relayed events, or any other transport.

**Publishing** follows a two-phase pattern: application code buffers `EventData` (or `CloudEvent`) objects into a lightweight in-process queue, then `PublishAsync()` sends them to the underlying transport or persists them in an outbox. Only an enlisted transactional outbox provides database atomicity; direct transport publishing can partially succeed. An `IDestinationProvider` resolves topic/queue names from event metadata, and `IEventFormatter` converts between `EventData` and the CloudNative CloudEvents specification, attaching trace parent/state automatically; ambient baggage capture requires explicit opt-in.

**Subscribing** is built around `EventSubscriberBase`, which receives a `CloudEvent` from the host transport, converts it back to `EventData` via `IEventFormatter`, and dispatches to the matching `SubscribedBase` handler registered with a `SubscribedManager`. Every error path — transient retries, dead-letter, silent completion, catastrophic failure — is expressed as a configurable `ErrorHandling` enum value, keeping subscriber code free of try/catch scaffolding.

Typed payload cleanup is available through `EventSubscriberBase.AutoCleanValue` (default false) and a nullable per-handler `SubscribedBase.AutoCleanValue` override. Unlike WebApi request input, published events are generally expected to be canonical already, so consumer cleanup is typically redundant and can reinterpret producer-owned facts. Enable it deliberately where the receiving boundary owns normalization; see [cleanup behavior and overrides](./Subscribing/README.md#optional-payload-cleanup).

## Key capabilities

- 🔄 **`EventData` ↔ CloudEvents bridge**: `IEventFormatter` / `EventFormatter` convert between the CoreEx `EventData` envelope and the CloudNative CloudEvents spec, including automatic trace parent/state propagation and explicit baggage policies.
- 🔗 **Outbox relay trace-linking**: `CloudEventTracingExtensions.LinkTraceContext` reads a *previously-stored* event's `traceparent`/`tracestate` extension attributes back out and adds them as an `ActivityLink` on the current `Activity` - used by an outbox relay to connect its own publish span back to each original producer's trace (deliberately does not propagate `baggage`; see the XML doc remarks for why a batched, fan-in relay can't do that safely). Shared unchanged by `CoreEx.Database.Outbox` and `CoreEx.Cosmos.Outbox`'s relays.
- 🧹 **App-wide payload redaction**: `EventFormatter.DataExcludePaths` applies a `CoreEx.Json.JsonFilter` exclude (recursive descent, e.g. `$..etag`) to every event's `Data` during `Format()`, so a property can be stripped from all published events in one place rather than at every `EventData.WithValue()` call site. Defaults to excluding `$..etag` — an optimistic-concurrency token that has no meaning to a downstream consumer and cannot be reliably captured for events raised transactionally via an outbox against a NoSQL store; set to `null`/empty to opt out.
- 📤 **Queue-then-publish pipeline**: Events are buffered in-process and dispatched atomically via `PublishAsync()`; `Rollback(count)` and `Reset()` support outbox and retry patterns.
- 📍 **Destination resolution**: `IDestinationProvider` dynamically generates topic/queue names from an `EventData`, an explicit destination string, or from `MessageType` and domain name.
- 📥 **Structured subscriber dispatch**: `SubscribedManager` routes incoming events to `[Subscribe]`-decorated handlers, enforces inbox idempotency checks, and manages ambiguous- and not-subscribed outcomes.
- 🛡️ **Configurable error handling**: `ErrorHandling` enum values (`CompleteAsSilent`, `Retry`, `DeadLetter`, `Catastrophic`, and more) are mapped per exception type via a fluent `ErrorHandler` configurator — no boilerplate try/catch in subscriber code.
- 📊 **OpenTelemetry metrics**: `EventSubscriberMetrics` exposes a `messages.received` counter via `System.Diagnostics.Metrics`; `EventPublisherInvoker` and `SubscribedInvoker` wrap operations in activity spans.
- 🧩 **`MessageType` discrimination**: Distinguishes `Event`, `Command`, and `ReplyTo` semantics for destination-name generation. `EventData.CreateCommand(target, ...)` addresses another domain; `EventData.CreateSelfCommand(...)`/`CreateSelfCommandWith(...)` leave the domain unset so the command is self-addressed to the current host domain (`IHostSettings.DomainName`) when formatted and routed.
- 📦 **CloudEvents claim-check**: `EventData.DataRef` / `WithDataRef(Uri, contentType)` carry the standard [`dataref`](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/dataref.md) URI-reference and `datacontenttype` through CloudEvent formatting, Service Bus structured/binary modes, and outbox serialization. CoreEx does not upload, download, or validate the referenced payload. Consumers must resolve a reference-only event before typed deserialization; `EventSubscriberBase` rejects unresolved references, while untyped subscribers can resolve `DataRef` manually. `data` and `dataref` may coexist; an empty binary Service Bus body with `dataref` is treated as absent data, while empty bodies without `dataref` retain existing behavior. The CoreEx Native representation does not support `dataref`.

## Native publishing

`MessageType` describes intent (event, command, reply); `MessageRepresentation` describes the external envelope (`CloudEvent`, the default, or `Native`). They are independent. Native messages use the same `IEventPublisher`, destination resolution, partition requirements, outboxes and relays. The final Service Bus publisher emits only the payload, not a CloudEvent.

```csharp
var message = EventData.CreateNativeWith(new { OrderId = orderId, ETag = "external-token" })
    .WithKey(orderId)
    .WithTitle("partner.order.created");
message.CorrelationId = orderId;
message.SetAttribute("revision", "1");
// Inside the existing unit-of-work transaction:
unitOfWork.Events.Add("partner-orders", message);

// Keep command routing; change only the wire representation.
var command = EventData.CreateCommandWith("products", request, "reserve").AsNative().WithKey(orderId);
unitOfWork.Events.Add(command);

// Preserve these exact bytes, even though their media type is JSON.
var opaque = EventData.CreateNativeWithData(BinaryData.FromString("{ \"x\": 1 }\n", "application/json"))
    .WithKey(orderId);
```

`CreateNative()` creates a payload-free native event. `CreateNativeWith<T>` and `WithValue` serialize CLR values as JSON; a string becomes a JSON string, not a pre-serialized document. JSON guarantees content equivalence, not whitespace/byte identity. `CreateNativeWithData` and `WithData` copy opaque bytes and preserve them exactly; queueing then retains the owned byte memory without another payload-sized copy until encoding or transport requires one. `WithValue` resets opaque intent. Native messages bypass automatic `EventFormatter.DataExcludePaths` filtering, including default ETag removal; explicit call-site exclusions still apply. Use the payload methods rather than assigning `Data` when replacing the payload kind.

Native Service Bus Subject comes from the formatted `EventData.Title`, carried by CloudEvent `type`; there is no duplicate native Subject field or omission option. ReplyTo and CorrelationId remain on `EventData` and are stored as ordinary CloudEvent extensions.

Use the existing `Attributes` collection (`SetAttribute`) for custom metadata in either representation. Native output maps eligible custom CloudEvent extensions to unprefixed Service Bus application properties as canonical strings, not CLR-type-preserving values. Existing CloudEvent extension constraints apply: ordinary custom values are strings, not arbitrary objects/numeric primitives. Underscore-prefixed entries and null values are omitted. CloudEvents standard attributes, tracing, configured CoreEx-mapped names, and the reserved `coreex` extension namespace are not exported as custom headers; framework-added tenant/auth/source/schema metadata is not exported indiscriminately.

There is no second public dictionary or custom scalar type-tagging protocol. Receivers interpret strings according to their contract. If a broker filter or external protocol requires a numeric/typed property, set it in the final publisher's `ConfigureMessage` callback (on the relay for outbox delivery); receiver parsing cannot change broker-side filtering.

`DataRepresentation`, `IsDataOpaque` and `MessageType` are publishing instructions marked `[JsonIgnore]` for ordinary `EventData` JSON. CloudEvent messages persist `MessageType` in the `messagetype` extension so receivers can distinguish events, commands and replies; native messages do not preserve message intent. Converting an internal native CloudEvent back to `EventData` therefore does not restore the original `MessageType`, and neither representation guarantees an exact `EventData` round-trip. Ordinary `EventData` JSON is not a durable message format. Use formatter conversion and the CloudEvent encode/decode helpers for persistence. `MessageRepresentation` remains in `CoreEx.Events` because it describes both wire representations.

### Correlation and causation

`EventData.CorrelationId` groups messages in a business workflow; `CausationId` identifies the immediately triggering message (normally its Id). Both remain optional and are never inferred from trace IDs. Newly constructed events, commands and native messages snapshot `ExecutionContext.CorrelationId`, matching the existing tenant/user defaults; `WithCorrelationId(value)` or property assignment can replace it, and null explicitly clears it. Later context changes, formatters, publishers and outbox relays never refill or rewrite it. This changes new-message defaults when a correlated execution is active; clear deliberately when publishing an unrelated workflow.

CloudEvent conversion and EventData JSON reconstruction preserve the stored value, including absence, instead of inheriting the receiving execution's correlation. Durable native messages still require CloudEvent conversion rather than ordinary EventData JSON. Existing EventData setters retain legacy opaque metadata compatibility; importing unsupported values into validated execution context warns, clears context correlation and continues message processing.

They map to CloudEvent string extensions `correlationid` and `causationid` for both representations. Standard CloudEvents honor the configured `EventFormatter.CorrelationIdAttributeName` and `CausationIdAttributeName`; native internal envelopes use canonical names so relay formatter configuration cannot expose mapped metadata as custom headers. Direct CloudEvents use the existing generic `SetExtensionAttribute`/`TryGetExtensionAttribute` helpers; causation has no new automatic default.

Batch publishing spans omit `correlation.id`, including the invoker's ambient value: a publishing operation does not necessarily represent a single workflow. Stored message correlation is unchanged, and publishing does not reconstruct payloads for correlation diagnostics. No per-message spans, baggage propagation or correlation metric dimensions are added. Subscriber business processing imports authoritative envelope correlation, including custom formatter mappings; absence clears it for the receive boundary, and caller context is restored afterwards.

Service Bus broker mapping recognizes the standard `correlationid` name, just as tracing recognizes standard trace names. Keep the default for automatic broker CorrelationId mapping; a custom alias remains CE metadata and requires explicit `ConfigureMessage` mapping when broker CorrelationId is needed.

These names align with the upstream [Correlation extension document](https://github.com/cloudevents/spec/blob/main/cloudevents/extensions/correlation.md), not mandatory CloudEvents 1.0 core attributes. Correlation is mapped to Service Bus's broker CorrelationId for both representations, including when optional CE attributes are excluded. Causation stays CE metadata; explicitly export it using the final publisher's `ConfigureMessage` callback if a native external protocol requires it. Neither value changes tracing, routing or message identity.

`Add(EventData)` formats and queues the payload without making another payload-sized byte copy; `WithValue` serializes into an owned buffer, and `WithData` snapshots caller-owned bytes when assigned. If assigning `Data` directly, do not mutate or reuse its backing bytes after adding the event to a publisher queue and before publication completes. The queue captures the destination, formatted type and representation marker; subsequent changes to the `EventData` object do not rewrite those envelope fields. Custom formatters must preserve representation and durable metadata or enqueueing fails. Advanced callers supplying `CloudEvent`/`DestinationEvent` directly retain their existing object-ownership contract and must not mutate queued envelopes; the final transport still validates the native marker.

### Internal storage contract and rollout

Native messages retain an internal CloudEvent for queue/outbox compatibility. The only CoreEx-owned protocol extension is the Boolean `coreexisdatanative` marker; `type`, `replyto`, custom attributes and payload data remain in their normal CloudEvent fields/extensions. Framework-mapped metadata uses canonical extension names in native envelopes regardless of formatter aliases, allowing relays with different formatter configuration to suppress it safely rather than export tenant/authentication values as custom headers. Opaque payloads use CloudEvents `data_base64`, preserving their bytes without a separate opaque flag or JSON filtering. Message intent is not persisted: destination selection has already happened before the envelope enters the queue/outbox, and native reconstruction does not promise to restore the original `MessageType`. Do not populate the marker or any other `coreex`-prefixed extension through `EventData.Attributes`. Missing/false marker means ordinary CloudEvent output; malformed marker values fail explicitly. `CloudEventExtensionAttributes` owns the marker name (`NativeName`) and reserved attribute-name rules. The `EventsExtensions` methods `cloudEvent.GetMessageRepresentation()` and `cloudEvent.GetNativeAttributes()` validate the representation and read eligible native headers; standard/framework-owned, private and transport-reserved attributes are excluded. `EventFormatter` writes and restores the native marker. Applications should normally use the public factories and formatter configuration instead.

Ordinary JSON is stored in CE `data`; opaque data uses `data_base64`, decoded before sending. Complete media types, including parameters, survive reconstruction. JSON objects, arrays, scalars and explicit JSON `null` are retained; `WithValue(null)` means absent data instead. Absent and zero-length bodies both become empty Service Bus bodies. The formatter uses configured title/source conventions; standalone native messages use `urn:coreex:native` when no source is configured and `coreex.native` if the resulting title is blank. The normal partition-key requirement is unchanged.

**Upgrade every relay/final publisher before enabling native writes.** Older versions ignore the marker and can publish the internal CloudEvent externally. Do not roll back while native messages remain queued; drain or quarantine the backlog first. No outbox schema migration is needed. Native delivery does not change atomicity, at-least-once delivery, deduplication or session policies.

### CloudEvent payload compatibility changes

Structured decoding now retains JSON token bytes and complete content types, decodes non-JSON text without adding JSON quotes, and restores Base64 as `BinaryData`. Non-JSON `BinaryData` encodes using `data_base64`; JSON `BinaryData` uses validated `data`, including `+json` media types and content-type parameters. Explicit JSON `null` no longer collapses to absent data. `ConvertFromCloudEvent` still requires normalized `BinaryData`; normalize external envelopes with the decode helpers rather than supplying arbitrary CLR payloads. Binary encoding validates required CE attributes, just like structured encoding.

Structured inference recognizes `application/cloudevents+json` (case-insensitive, parameters allowed), not arbitrary media types sharing the `application/cloudevents` prefix. See [Service Bus compatibility changes](../CoreEx.Azure.Messaging.ServiceBus/README.md#cloudevent-binding-compatibility-changes) for required metadata, version and timestamp behavior.

## Baggage policy and 4.4 migration

**Behavior change for 4.4:** incoming CloudEvent baggage is no longer automatically imported into `Activity.Current`, and publishing no longer automatically captures ambient activity baggage. Trace parent/state capture and producer linking remain automatic; message processing, validation and settlement are unchanged.

Enable receive propagation on the owning `EventSubscriberBase` (including `ServiceBusSubscribedSubscriber` or `ServiceBusSubscriberBase<TValue>`) with `PropagateBaggage = true`. This single policy covers both CloudEvent envelopes and native Service Bus application properties. The shared `EventBaggage` parser/importer rejects encoded headers over 8192 UTF-8 bytes, considers at most 64 entries per import, bounds decoded imports by their encoded size, and preserves all existing activity baggage keys. Malformed/oversized tracing metadata does not reject otherwise-valid event data. Transport metadata is imported first, so it wins over duplicate envelope keys when enabled. Baggage propagation does not require a trace parent and never creates an activity or authenticated tenant/user context.

Enable ambient capture separately with `AddEventFormatter(formatter => formatter.CaptureBaggage = true)`. Explicit `EventData.TraceBaggage`, explicit `AddTracing(..., traceBaggage: ...)` arguments and baggage already present in a supplied CloudEvent remain intentional wire data, independent of ambient capture. Parsing an envelope retains bounded `EventData.TraceBaggage` even when activity import is disabled; the setting controls propagation, not removal of message metadata. Only opt in for trusted producers and approved baggage keys: baggage flows to downstream dependencies and can contain sensitive data.

Outbox relay batch activities continue to link originating traces without importing any event's baggage, avoiding cross-event leakage. Formatter-configured trace attribute names are honored by envelope conversion; Service Bus transport mirroring and relay extraction still recognize standard trace names, so use the defaults for end-to-end transport/relay tracing.

## Subscriber behaviors

`EventSubscriberBase.Behaviors` is an ordered, per-subscriber pipeline of `ISubscriberBehavior` implementations wrapping subscriber processing on each delivery attempt that reaches it. Configure it in the owning subscriber's constructor (`Behaviors.Add(new MyBehavior())`, or `Behaviors.Add<MyBehavior>()` to resolve a scoped instance from the current `ExecutionContext.ServiceProvider`). Resolved instances are reused across in-process retries of the same delivery. It applies to direct subscribers, `ServiceBusSubscribedSubscriber` (after `SubscribedManager` matches, so `args.Subscriber` identifies the matched `SubscribedBase`) and native messages (`args.IsNative` is true and `args.Event` is null). Dispatched messages that match no subscriber never enter the pipeline.

```csharp
public sealed class DuplicateGuardBehavior(IMyStore store) : ISubscriberBehavior
{
    public async Task<Result> InvokeAsync(EventSubscriberArgs args, SubscriberBehaviorDelegate next, CancellationToken cancellationToken)
    {
        if (await store.ExistsAsync(args.Event?.Id, cancellationToken).ConfigureAwait(false))
            return SubscriberBehaviorResult.Skip("Duplicate.");

        return await next(cancellationToken).ConfigureAwait(false);
    }

    public Task OnDispositionAsync(EventSubscriberArgs args, SubscriberDisposition disposition, CancellationToken cancellationToken)
        => disposition.Settlement == SubscriberSettlement.Completed ? store.MarkAsync(args.Event?.Id, cancellationToken) : Task.CompletedTask;
}
```

- **Ordering:** the first added behavior is outermost. `next` may be invoked at most once; the subscriber's result is already classified by its `ErrorHandler` when a behavior observes it.
- **Short-circuit:** return `SubscriberBehaviorResult.Skip` (complete, default silent), `Retry` (allow in-process retry where configured), `Redeliver` (defer retry to the transport), or `DeadLetter` without calling `next`.
- **Attempts:** `AttemptCount` starts at zero and increments before each in-process retry using the same per-delivery args, whether or not behaviors are configured and even when preprocessing fails. `ResultingException` and `ResultingErrorHandling` are cleared at the start of each attempt, so a successful retry does not expose a prior attempt's failure. Nested receives do not increment the count. Use fresh args for each broker delivery; the count is not the broker's delivery count.
- **Failures:** a behavior exception, a second `next` call or an unresolvable `Add<T>()` registration is classified as `ErrorHandling.None` regardless of the subscriber's policies. When behaviors are configured, unclassified subscriber failures surface as `EventSubscriberUnhandledException`; without behaviors, failure classification is unchanged.
- **Disposition:** the transport calls `NotifyDispositionAsync` once per delivery after settlement is actually applied — not per retry — invoking `OnDispositionAsync` in reverse order for behaviors that participated. `SubscriberDisposition` reports `Settlement` (`Completed`, `Abandoned`, `DeadLettered`, `NotSettled` or `SettlementFailed`), `AttemptedSettlement`, `Classification`, `Error`, `SettlementError`, `IsLockLost`, `IsCancelled` and `ReceiverPaused`. Callback failures are logged and never change settlement. Callbacks are best-effort: a process crash between settlement and notification skips them.

### Best-effort command replies

`ReplyToSubscriberBehavior` sends a best-effort reply after settlement for a CloudEvent command with a logical requester domain in `EventData.ReplyTo`. Register the behavior on the subscriber and an `IEventReplyPublisher`: `AddEventReplyPublisher(serviceKey)` registers the generic `EventReplyPublisher`, which publishes through the keyed broker `IEventPublisher` within a fresh `ExecutionContext.RunScopedInheritedAsync` scope. This preserves metadata selected by a custom `ExecutionContext.InheritFrom` implementation while remaining independent of the handler's possibly outbox-backed publisher; `AddAzureServiceBusPublisher` calls it with its own service key. Tenant is inherited from the subscriber's context, whose consistency with the request is already enforced by `EventSubscriberBase.TenantIdMismatchHandling`; only correlation is set from the reply. The first registration wins, and `AddExecutionContext` is required. Each send runs inside an `EventReplyInvoker` span (`CoreEx.Events.Subscribing.Replies.EventReply`, registered by `WithCoreExEventsSources`) tagged with `reply.outcome`, `reply.error_code`, `reply.to` and `reply.causation_id`, so failed or timed-out replies are recorded as span errors as well as logged warnings. Each send is bounded by `ReplyToSubscriberBehavior.ReplyTimeout` (default 30 seconds, allowing for cold-start connection and credential costs; must be positive) so a stalled broker cannot hold the receiver's processing slot. The default `NamedDestinationProvider` routes a `MessageType.ReplyTo` to the requester's command queue (`{destination}-{requester-domain}`). The requester domain originates from the incoming message, so it is checked by the pluggable `ReplyToDomainValidator`; the default `NamedDestinationProvider.IsSimpleDomainToken` requires letters, digits, `.`, `_` or `-` (starting with a letter or digit), so a reply cannot target an arbitrary entity path. Replace it where the messaging subsystem permits other valid names, or set it to `null` to defer validation to the messaging subsystem. Broker send permissions remain the primary access control; the optional `AllowedReplyToDomains` allowlist (default `null`, meaning any valid domain) adds defence in depth, for example `AddNamedDestinationProvider(configure: p => p.AllowedReplyToDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "orders" })`. Reply publish failures are logged as warnings by `EventSubscriberBase.NotifyDispositionAsync` and never change the settlement; `IEventReplyPublisher` itself propagates failures so other callers can react. A `FixedDestinationProvider` continues to use its fixed destination.

The behavior replies to a completed success, a completed terminal `CompleteAs*` failure, or a dead-lettered command. It stays silent for abandoned, unsettled, cancelled, or failed settlements. Replies use `CausationId` for the request message ID and preserve `CorrelationId` and tenant. `ReplyPartitionKey` overrides the reply's partition key; otherwise the request partition key is reused. This key is transport-neutral; Service Bus applies its configured `SessionIdStrategy`.

Replies are best effort, not guaranteed request/response: a crash after settlement can lose a reply, and an ambiguous send can produce a duplicate. Requesters must time out and deduplicate by `CausationId`. The reply title defaults to the request title suffixed with `.reply.{outcome}` (for example `contoso.products.product.reserve.v1.reply.succeeded`), so a requester can subscribe to each command's success and failure replies with typed handlers; override it with `ReplyToSubscriberBehavior.TitleFormatter` (a `null` result defers to the formatter's default title convention). `Entity` is `Reply`, `Action` is the outcome, and `Key` is copied from the request. The outcome and any error code are carried as the `replyoutcome` and `replyerrorcode` attributes (read with `GetReplyOutcome()` / `GetReplyErrorCode()`), so `Data` contains only the handler's result and versions independently. Failure replies carry no data and use a CoreEx error code when available or `CommandFailed`; they do not forward exception messages. Subscriber handlers can set successful result data through `args.SetReplyResultData(...)` (serialized immediately via `WithValue`, including any `[Schema]` version) or a result location published as the CloudEvents `dataref` through `args.SetReplyResultLocation(...)`, or opt out with `args.SuppressReply()`. These are extension methods in `CoreEx.Events.Subscribing.Replies` that store per-delivery state in `EventSubscriberArgs.Properties`, illustrating how third-party behaviors should extend the subscriber pipeline without changing its core types. Native messages are not eligible in this version. CloudEvent commands must be published with a formatter that preserves `MessageType`, `ReplyTo` and `ReplyPartitionKey` (the default `EventFormatter` uses the `messagetype`, `replyto` and `replypartitionkey` extensions); this is the formatter's contract and is not validated by publishers. Messages without message-type metadata decode as events and will not receive automatic replies.

Behaviors are not a durable tracking or exactly-once mechanism; store-backed deduplication or tracking must tolerate redelivery and its own store failures.

Tracked relational commands use `DatabaseOperationSubscriberBehavior` to wrap the handler and any transaction-sensitive behaviors so it can own the outer transaction. Purely observational behaviors may wrap it outside; no preceding behavior may start the unit-of-work transaction or perform business writes that must be atomic with operation completion. The generic behavior pipeline does not detect tracked metadata or enforce registration or ordering; if the behavior is omitted or bypassed, a handler can commit business effects while the operation remains unfinished until its deadline or recovery. The tracked-operation APIs are extension methods in `CoreEx.Database.Operations`, not members of `EventSubscriberArgs`; importing that namespace makes the methods available on args and stores per-delivery state in its `Properties` dictionary. The relational behavior returns `EventSubscriberRedeliveryException` for retryable tracked outcomes, so Service Bus abandons the current message for broker redelivery instead of rerunning tracked work through `MessageResiliency`. Each broker delivery receives fresh arguments, behavior instances and handler/database scope. See [tracked relational subscribers](../CoreEx.Database/README.md#tracked-relational-subscribers).

## Key types

| Type | Description |
|------|-------------|
| [`IEventFormatter`](./IEventFormatter.cs) | Formats/parses `EventData`, converts to/from `CloudEvent`, adds distributed-tracing headers. |
| **[`EventFormatter`](./EventFormatter.cs)** | Default `IEventFormatter` implementation; handles CloudEvents attribute mapping, trace propagation, and (via `DataExcludePaths`) app-wide `JsonFilter`-based redaction of the event `Data` payload. |
| **[`MessageType`](./MessageType.cs)** | Enum: `Event`, `Command`, `ReplyTo` — used in destination-name generation. |
| **[`ReplyToSubscriberBehavior`](./Subscribing/ReplyToSubscriberBehavior.cs)** | Sends best-effort terminal command replies after transport settlement. |
| **[`IEventReplyPublisher`](./Publishing/IEventReplyPublisher.cs)** | Transport abstraction used to publish replies independently of a handler's scoped publisher. |
| **[`EventReplyPublisher`](./Publishing/EventReplyPublisher.cs)** | Default `IEventReplyPublisher`; publishes through a keyed `IEventPublisher` within a fresh inherited execution-context scope. |
| **[`EventReplyInvoker`](./Subscribing/EventReplyInvoker.cs)** | Tracing boundary for each reply publication. |
| **[`CloudEventTracingExtensions`](./CloudEventTracingExtensions.cs)** | `LinkTraceContext(Activity?, IEnumerable<CloudEvent>)` - links an activity to each event's originating W3C trace context; used by an outbox relay's publish span, not by ordinary publishing. |

## Namespaces

| Namespace | Description | Documentation |
|-----------|-------------|---------------|
| **`CoreEx.Events.Publishing`** | Two-phase queue-then-publish pipeline: `IEventQueue`, `IEventPublisher`, `EventPublisherBase`, `IDestinationProvider`, `DestinationEvent`, `NoOpEventPublisher`. | [📖 README](./Publishing/README.md) |
| **`CoreEx.Events.Subscribing`** | Subscriber dispatch and error handling: `EventSubscriberBase`, `SubscribedManager`, `SubscribedBase`, `ErrorHandler`, `ErrorHandling`, subscriber exceptions, and best-effort command replies (`Subscribing.Replies`). | [📖 README](./Subscribing/README.md) |

## Related namespaces

- **[`CoreEx`](../CoreEx/README.md)** - Defines `EventData`, `CloudEvent` interop, `ExecutionContext`, and `Result<T>` used throughout the events pipeline.
- **[`CoreEx.Database.Outbox`](../CoreEx.Database/Outbox/README.md)** / **[`CoreEx.Cosmos.Outbox`](../CoreEx.Cosmos/README.md#namespaces)** - Outbox-pattern publishers that wrap `IEventPublisher`; persist events transactionally (relational outbox table / Cosmos DB `TransactionalBatch`) and relay them via a background host (poll-loop / Change Feed Processor), sharing the same `CloudEventTracingExtensions` and harmonized metric naming.
- **[`CoreEx.DomainDriven`](../CoreEx.DomainDriven/README.md)** - `Aggregate<TId, TSelf>` accumulates `EventData` internally; the application layer forwards those to the publishing queue within the same unit-of-work.
- **[`CoreEx.Invokers`](../CoreEx/Invokers/README.md)** - `EventPublisherInvoker` and `SubscribedInvoker` provide OpenTelemetry activity wrapping for publish and receive operations.

## AI Usage Guide

An [`AGENTS.md`](./AGENTS.md) file is included with this package. AI coding assistants (GitHub Copilot, Claude, Cursor, etc.) that support workspace-injected package documentation will automatically surface concise usage guidance, code examples, and `Do Not` rules for this package without requiring a local CoreEx checkout.
