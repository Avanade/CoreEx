# CoreEx.Azure.Functions — AI Usage Guide

## Purpose and boundaries

Azure Functions isolated-worker integration for CoreEx execution context, existing MVC WebApi HTTP handling, explicit HTTP idempotency and classified Service Bus settlement. Functions owns routing, bindings, scheduling, retries, listener lifecycle and scaling. Do not install a second CoreEx receiver or imitate ASP.NET endpoint middleware on the worker.

`coreex-functions` scaffolds an empty host and matching `*.Test.Functions` project. Shared-core mode references existing Application/Infrastructure libraries; standalone mode has no such requirements. Both follow effective CPM with inline fallback when disabled. New standalone repositories use `coreex-solution` for root conventions/Test.Common; the optional `--test-common-project` wires its test-only reference. Thin triggers delegate to shared services or capability-local handlers. Multiple hosts are independent deployments; test names derive from each full host name.

## Invocation context

Correlation is automatically captured for the existing `HttpRequest`/`IActionResult` integration before the invocation callback, returned through deferred `OnStarting`, and reflected in worker-side logging scopes and `correlation.id`. Null remains absent; malformed HTTP headers return safe 400 before the function. Native `HttpRequestData`/`HttpResponseData` and Functions host-process logs are outside coverage. Service Bus subscribers import message correlation; invalid metadata warns, clears ambient correlation and still processes. Idempotency replay must echo the current correlation, never the cached original. See [workflow correlation](./README.md#workflow-correlation).

Register `AddExecutionContext()` and call `UseCoreExExecutionContext()` on the worker builder. For HTTP, call `ConfigureFunctionsWebApplication()` first. The middleware initializes/clears ambient invocation state, supports custom context factories and adds HTTP informational headers before rendering.

The optional `UseCoreExExecutionContext((context, executionContext, cancellationToken) => ...)` callback is singleton-owned: resolve scoped dependencies via `context.InstanceServices`, not captured root services. Request headers, baggage, message identifiers and function keys do not authenticate a tenant/user automatically.

## HTTP

Register `AddMvc()` and `AddMvcWebApi()`, then use `CoreEx.AspNetCore.Mvc.WebApi` with native `HttpRequest` / `IActionResult`. Choose `ConvertUnhandledExceptionsToProblemDetails = true` when unexpected exceptions inside WebApi should be sanitized. Exceptions outside WebApi and non-HTTP failures propagate; this package is not universal HTTP exception middleware.

```csharp
var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();
builder.AddHostSettings();
builder.Services.AddExecutionContext();
builder.Services.AddMvc();
builder.Services.AddMvcWebApi((_, webApi) => webApi.ConvertUnhandledExceptionsToProblemDetails = true);
builder.UseCoreExExecutionContext();
builder.Build().Run();
```

Host settings must be configured; imports belong in `GlobalUsing.cs`. Register application/local handlers and their dependencies only when required. An empty host does not need MVC, health functions or speculative dependency wiring.

Prefer Aspire client integrations for worker-owned Blob, Service Bus, database and cache clients; they require no AppHost and retain CoreEx behavior above the client. Explicitly align their named configuration with the separate Functions binding app settings. Native trigger-supplied clients and intentional custom registrations remain valid.

`webApi.FunctionWithIdempotencyAsync(request, ct => webApi.PostAsync(..., cancellationToken: ct), isRequired: true, cancellationToken: cancellationToken)` wraps a deferred operation with the supplied WebApi instance and an explicitly registered `IIdempotencyProvider`. Register `AddIdempotencyProvider()` with `AddRedisCoordination()` for multi-process hosts, or `AddInMemoryCoordination()` only for tests or intentionally single-instance hosts. If `AddRedisDistributedCache("redis")` is already registered, it supplies the host-owned multiplexer; do not also call `AddRedisClient("redis")`. HTTP keys are qualified by host domain and ambient tenant; establish a trusted tenant before the idempotency boundary and account for the separate-keyspace rollout.

The helper renders inside the capture boundary and returns `EmptyResult`; return it directly. Worker middleware around `next(context)` or `[IdempotencyKey]` alone does not capture the later ASP.NET proxy rendering. Do not use this helper for streaming, extra HTTP output bindings or already-started responses.

Completed responses, including normally rendered application errors, replay. A thrown exception, cancellation, rendering failure, or failed terminal recording after application entry may leave an indeterminate outcome, which blocks automatic re-execution. Required/invalid-key and fingerprint validation failures occur before protected work. The default retention is eight hours and the existing response replay ceiling is 512 KB; oversized responses are completed but unavailable to replay. Fingerprints include the method, actual path, raw query, selected headers and body. Redis failover to stale data, restoration, eviction, deletion, or retention expiry can erase claims and permit re-execution; neither Redis nor process-local state guarantees exactly-once business execution. Keep durable invariants and stale-writer protection at the protected resource. See the [CoreEx.Redis guide](../CoreEx.Redis/README.md).

## Service Bus

CoreEx messaging is the default even for simple Functions workloads. Publish through the configured `IEventPublisher` backed by `ServiceBusPublisher` or outbox; direct means bypassing the outbox, not CoreEx. With no outbox, register the broker publisher as default, add each command/event and await `PublishAsync(cancellationToken)`. For generated file forwarding, resolve the publisher in each fresh unit-handler scope; it retains queued messages and is single-use until reset, so do not capture one for the entire file. See the [Service Bus guide](../CoreEx.Azure.Messaging.ServiceBus/README.md).

Preserve configured custom publisher/subscriber implementations, decorators and supported overrides; configuration and `ConfigureMessage` are valid customization points, not reasons to recreate the pipeline. Default receiving to the typed/dispatched subscriber overload below. Raw SDK sends/output bindings or custom callbacks need a concrete documented requirement. Native trigger ownership and explicit native representation do not imply bypassing CoreEx messaging.

`subscriber.FunctionReceiveAsync(message, actions, entityPath, ..., cancellationToken)` requires `AutoCompleteMessages = false`; the former `actions.FunctionReceiveAsync(..., handler, ...)` callback overload was removed in v4.4. The `(…, args, options, cancellationToken)` overload accepts a reusable `FunctionServiceBusOptions` (`MaxDeliveryCount`/`MaxDeliveryErrorHandling`); keep the original overload's signature unchanged when adding options.

Use `ServiceBusSubscribedSubscriber` when CloudEvents need subject/source dispatch. For a uniform payload, use `ServiceBusSubscriberBase<T>` with validation/error classification and no dispatcher. Both subscriber bases default to `MessageRepresentation.CloudEvent` through the inherited `DataRepresentation` property; binary/structured handling uses `ContentMode`, and `args.CloudEvent` exposes the decoded envelope. Explicitly select `DataRepresentation = MessageRepresentation.Native` for direct native JSON; existing native typed subscribers need this opt-in when upgrading. Choose poison policy explicitly: default invalid-envelope/payload and validation/business handling can complete as error rather than dead-letter. Set typed subscriber `InvalidDataHandling` and `ErrorHandler` to the intended dispositions.

| Outcome | Bridge behavior |
|---|---|
| Success / classified complete | Complete once. |
| Retry | Abandon once, no processing retry loop. |
| DeadLetter | Dead-letter once with bounded metadata. |
| Unclassified (`ErrorHandling.None`) | Fail the invocation without bridge settlement; subscriber classification preserves the original error as the inner exception. Use for unexpected or operational failures. |
| `Catastrophic` | Fail the invocation without bridge settlement; does not stop the worker or pause the Functions listener. Reserve for deliberate escalation, not as the fallback for non-retryable errors. |
| Invocation cancellation | Propagate, no bridge settlement. |
| Settlement failure | Propagate, no second settlement attempt. |

Share trigger entity constants/expressions with `entityPath`, including topic/subscription paths. Expressions like `%Topic%/Subscriptions/%Subscription%` resolve from ambient worker `IConfiguration` for metrics; missing/malformed settings fail before processing. This label does not select the listener or settle a different entity. The Functions host must receive consistent binding settings too.

Receive enrichment uses the existing activity/producer links without replacing the worker span. Baggage is bounded and opt-in (`PropagateBaggage` on the subscriber), not authentication. Choose telemetry sampler/exporter separately; CoreEx does not install one.

Prefer a Subscribe host when receiver-level backpressure, circuit-breaker pause/resume or its full receiver resilience policy is required. Native single-message non-session delivery is proven; sessions/batches need requirements-specific verification.

## Native Blob / Timer and reliability

Use native binding extensions and SDK types. No CoreEx Blob base class, synthetic CloudEvents wrapper or competing timer scheduler is required. Configure binding/entity/schedule connections as Functions host settings; worker `appsettings.json` alone is not sufficient.

For replayable file input and streamed reports, explicitly reference the optional host-neutral `CoreEx.Azure.Storage.Blobs` package. `BlobReadSource.CreateAsync` captures the revision and credential-free URI; pass `source.OpenReadAsync` to CoreEx.IO. Use `BlobJsonlReport` for create-only JSONL output with explicit completion and keep file-specific diagnostic/summary shapes in a thin adapter. Failed/ambiguous writes propagate and fault the report instance; a new attempt is required, not blind append retries. Native triggers, container provisioning, admission/retention and business idempotency stay outside this package.

Separate explicit content rejection from operational failure. Preserve cancellation and let failed I/O propagate. A BlobClient sees the current object, not necessarily an event's historical revision; use conditional ETag reads or versions/snapshots when needed. Deterministic outputs aid replay but do not make Blob-to-Service-Bus sends transactional. Output bindings are not an outbox.

Blob poison queues, Timer retry behavior, Event Grid retries and Service Bus broker delivery limits are different mechanisms. Do not promise uniform retries or exactly-once. Provision output containers/subscriptions separately.

For schema-defined CSV, JSON documents and JSONL, use File CodeGen rather than hand-authoring wire models, mappings, or validators. The framework test-host examples are driven by `inventory*-file.yaml` in `tests/CoreEx.Azure.Functions.TestApp.CodeGen`; generated types stay in `InventoryImports/Files`, while handwritten processor partials own trusted context and report hooks. The native Blob triggers use Azure Storage SDK clients, durable Append Blob reports, and a SQL Server unit of work that commits item changes, receipts, and outbox writes atomically. The Aspire proof uploads input to Azurite and posts a storage-shaped event through the Functions webhook; `EventGridExtensionMethods.CreateBlobCreatedEvent` simulates only notification delivery because Azurite does not emit Event Grid events. This local test does not verify Azure Event Grid provisioning, authentication, or delivery.

## Testing and discovery

Use UnitTestEx 7 `FunctionTester.Create<TFunction>()` against the real host; `HttpTrigger<T>()` / `Trigger<T>()` run worker composition and middleware. Deferred results use `ToHttpResponseMessageAssertor(request)`. Eager idempotency output uses `SnapshotHttpResponse(response)` with a caller-owned readable/seekable response buffer; it preserves stream ownership/position and does not execute the result again.

Consumer tests should assert application rules, mappings, outcomes and selected failure/settlement policies, not every CoreEx parser, transport or SDK permutation. Reuse publisher expectations (pass-through by default; explicit bypass avoids the broker), non-HTTP `OnEventPublish` hooks, and `CoreEx.UnitTesting.Blobs` fixtures rather than recreating protocol simulators. Pure file processors can use immutable bytes and fresh streams. Framework behavior changes still require focused regression tests here.

Invocation tests do not prove bindings, broker redelivery, authorization or cloud provisioning. Retain representative Core Tools/Aspire runtime evidence for those local boundaries; simulated Azurite Event Grid notifications do not prove Azure subscriptions or authentication.

For creation/modification use `/coreex-functions`; for the empty host use `/coreex-scaffold`. Scoped Functions instructions and the skill ship in the same version-pinned AI bundle as this guide.
