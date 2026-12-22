# domain-name Subscriber Host -- AI Agent Guide

This is the **Message Subscriber host** for the `domain-name` domain, part of the `solution-name` microservice. It receives messages from the configured message broker and dispatches them to subscriber implementations.

> **Before answering any CoreEx question:** check whether `.github/docs/coreex/` is populated at the solution root. If empty, run `/coreex-docs-sync` first. The package guide at `.github/docs/coreex/agents/CoreEx.Azure.Messaging.ServiceBus.md` is especially relevant to this project.

---

## Host Responsibilities

<!-- #if implement-servicebus -->
This is a **background worker host** -- it runs a Service Bus session receiver as a hosted service and delegates message handling to typed subscriber classes. It should contain:

- `Program.cs` -- startup, DI registration, subscriber wiring
- `Subscribers/` -- `SubscribedBase` or `SubscribedBase<TValue>` handlers
- No business logic; business processing belongs in `solution-name.Application`
<!-- #else -->
This is a **background worker host** with no messaging provider configured. It should contain:

- `Program.cs` -- startup and DI registration
- No business logic; business processing belongs in `solution-name.Application`
- Add a messaging provider (`CoreEx.Azure.Messaging.ServiceBus`) to enable message receiving
<!-- #endif -->

Read `.github/docs/coreex/hosts-layer.md` for the full host-layer guide.

## Workflow Correlation

`UseCoreExExceptionHandler()` runs before `UseExecutionContext()` so configuration failures receive standard error conversion. Execution sits after authentication (so the callback can map the user) and before authorization for optional HTTP `X-Correlation-Id` capture and response echo, including handled errors. Framework exception logs are outside the execution's correlation scope. Console formatter scopes are enabled in `appsettings.json`, and OpenTelemetry logging is configured to include scopes. Service Bus processing imports authoritative message correlation inside its receive boundary; absence clears correlation, and invalid legacy metadata warns/clears without rejecting otherwise processable messages. Newly created events snapshot the processing context. Do not use correlation for authentication, session routing or metric labels.

---

<!-- #if implement-servicebus -->
## Adding a New Subscriber

Use the `coreex-subscriber` skill when installed, with `.github/instructions/coreex-event-subscribers.instructions.md` as the conventions reference. Derive from `SubscribedBase` (key-only) or `SubscribedBase<TValue>` (typed payload), decorate with `[Subscribe("subject")]`, and delegate from `OnReceiveAsync` to the Application service or adapter. The existing `AddSubscribersUsing<Program>()` discovers handlers automatically; do not add per-handler registrations in `Program.cs`.

Consult `.github/docs/coreex/agents/CoreEx.Azure.Messaging.ServiceBus.md` for subscriber patterns and session receiver configuration.

---

## Session Receiver Configuration

The subscriber uses Azure Service Bus **session-enabled topics** for ordered, partitioned message delivery:

```json
// appsettings.Development.json
"Aspire": {
  "Azure": {
    "Messaging": {
      "ServiceBus": {
        "QueueOrTopicName": "domain-parent-lower",
        "SubscriptionName": "domain-name-lower"
      }
    }
  }
}
```

`MaxConcurrentSessions` (default: 4) controls parallelism -- each session processes messages sequentially, preventing ordering violations.

The receiver, subscriber and hosted service are registered with service keys (`receiver-events`, `subscriber-events`, `hosted-subscriber-events`) so further receivers -- e.g. a command queue named `domain-parent-lower-domain-name-lower` (as routed by the default `NamedDestinationProvider`: events to the shared topic, commands to `{topic}-{domain}` queues) -- can be added alongside with their own keys. Tests resolve the subscriber via `GetRequiredKeyedService<ServiceBusSubscribedSubscriber>("subscriber-events")`. The Service Bus topology used by the tests (and `Test.ResetAzureServiceBusAsync`) is defined in code in the `Test.Common` project `ServiceBus` class; the emulator `servicebus/Config.json` is intentionally empty.

When this host publishes to multiple session-enabled destinations, set any destination-specific producer profile under `CoreEx:Host:ServiceBus:Destinations:{exact-destination-name}` in each publishing host's configuration. The bucket count groups producer keys into sessions; it is separate from this receiver's `MaxConcurrentSessions` and does not represent Service Bus physical partitions.

<!-- #endif -->

---

## Caching

<!-- #if implement-redis -->
The subscriber wires FusionCache with both in-memory (L1) and Redis distributed (L2) backing for ordinary cache and reference-data use. Redis coordination is separate: `AddRedisCoordination()` stores synchronization and idempotency state across instances using name-and-key identities qualified by host domain and ambient tenant, while `AddIdempotencyProvider()` supplies the HTTP integration. Preserve the configured `ICacheKeyProvider` for ordinary caching.
<!-- #else -->
The subscriber was scaffolded with `--cache-provider InMemory`: `AddMemoryOnlyHybridCache()` supplies a process-local `IHybridCache` (including reference data) and `AddInMemoryCoordination()` supplies process-local synchronization and idempotency storage. There is no Redis dependency, and a warning is logged at start-up stating these limits. Only run this host as a single instance: cache entries, leases and idempotency records are not shared across replicas and are lost on restart. Switch to the Redis wiring (FusionCache + `AddRedisCoordination()`) before scaling out, and record `Cache provider: Redis` in the solution-root `AGENTS.md`.
<!-- #endif -->

---

## This Host's Feature Configuration

<!-- #if implement-servicebus -->
- **Messaging:** Azure Service Bus -- session receiver with `SubscribedManager` dispatch
<!-- #else -->
- **Messaging:** None configured -- add a messaging provider to enable message receiving
<!-- #endif -->
<!-- #if implement-sqlserver -->
- **Database:** SQL Server -- used for outbox publishing when subscribers need to emit their own events
<!-- #elif implement-cosmos -->
- **Database:** Azure Cosmos DB -- `builder.AddAzureCosmosClient("Cosmos")` plus `AddCosmosDb<domain-nameCosmosDb>("domain-name-lower")`; used for outbox publishing when subscribers need to emit their own events
<!-- #elif implement-postgres -->
- **Database:** PostgreSQL -- used for outbox publishing when subscribers need to emit their own events
<!-- #else -->
- **Database:** None -- no database configured; subscribers do not persist data directly
<!-- #endif -->
<!-- #if refdata-enabled -->
- **Reference data:** Enabled -- the non-generic `AddReferenceDataOrchestrator()` is registered and binds the CodeGen-generated `ReferenceDataProvider` (`IReferenceDataProvider`) from DI at runtime; reference data is available in subscriber logic
<!-- #else -->
- **Reference data:** Disabled
<!-- #endif -->

---

## Key Packages

| Package | Purpose |
|---|---|
<!-- #if implement-servicebus -->
| `CoreEx.Azure.Messaging.ServiceBus` | Service Bus session receiver, `SubscribedManager` |
<!-- #endif -->
| `CoreEx.Events` | `SubscribedBase`, `SubscribedBase<TValue>`, `[Subscribe]` |
<!-- #if implement-redis -->
| `CoreEx.Caching.FusionCache` | FusionCache `IHybridCache` integration |
| `CoreEx.Redis` | Redis-backed synchronization and idempotency storage |
<!-- #endif -->
<!-- #if implement-sqlserver -->
| `CoreEx.Database.SqlServer` | SQL Server outbox for outbound events |
<!-- #endif -->
<!-- #if implement-postgres -->
| `CoreEx.Database.Postgres` | PostgreSQL outbox for outbound events |
<!-- #endif -->
<!-- #if implement-cosmos -->
| `CoreEx.Cosmos` | Cosmos DB access and transactional outbox (`CosmosDbEventPublisher`) for outbound events |
<!-- #endif -->
<!-- #if implement-relational -->
| `CoreEx.EntityFrameworkCore` | EF Core integration (`EfDb`, `IEfDbContext`) |
<!-- #endif -->
<!-- #if refdata-enabled -->
| `CoreEx.RefData` | Reference data orchestration |
<!-- #endif -->

---

## Relevant Docs

- `.github/docs/coreex/hosts-layer.md` -- subscriber host startup patterns
- `.github/docs/coreex/patterns.md` -- event and messaging patterns
- `.github/docs/coreex/messaging.md` -- settlement, duplicates, command replies (automatic and deferred) and orchestration guidance
- `.github/docs/coreex/local-dev.md` -- running locally with .NET Aspire
<!-- #if implement-servicebus -->
- `.github/docs/coreex/agents/CoreEx.Azure.Messaging.ServiceBus.md` -- Service Bus receiver, session config, subscriber patterns
<!-- #endif -->
- `.github/docs/coreex/agents/CoreEx.Events.md` -- event type system and subscriber contracts
- `.github/docs/coreex/agents/CoreEx.Caching.FusionCache.md` -- caching
- `.github/docs/coreex/agents/CoreEx.Redis.md` -- coordination and idempotency guarantees
<!-- #if refdata-enabled -->
- `.github/docs/coreex/agents/CoreEx.RefData.md` -- reference data patterns
<!-- #endif -->
