# Web API Publishing and Async Operations Design

CoreEx supports untracked HTTP publishing and opt-in tracked operations. SQL Server and PostgreSQL provide durable operation stores. Use tracked operations for single-command, in-domain work; use Durable Task Scheduler or Durable Functions when work needs durable timers, multi-step orchestration, human input or compensation. CoreEx does not provide a Cosmos operation store or status-endpoint long polling.

## Publishing and acceptance

`WebApi.PublishAsync` validates and publishes through the configured `IEventPublisher`. Untracked publication is the default: it returns a bodyless `202 Accepted` without creating state or attaching tracking metadata. The host chooses direct publication or a transactional outbox. The [HTTP guide](../../src/CoreEx.AspNetCore/README.md#asynchronous-publishing-and-operation-resources) covers request mapping, bodyless factories and publisher configuration.

Mark tracked MVC actions with `[PublishTracking]` or Minimal API routes with `.WithPublishTracking()`. Register `AddCoreExOperations()`, an application-owned operation name with `AddCoreExOperationType<TMessage>()`, and an operation store in the API host. The tracking marker adds OpenAPI metadata to the publish endpoint; `MapCoreExOperations()` exposes the shared status, result and cancel routes. `WebApiPublishOperationOptions` selects the operation and optionally supplies the submission key and lifetime overrides; it is not the tracking switch on a routed endpoint.

The store creates or finds an operation by host domain, ambient tenant, operation name and a canonical `CompositeKey`. An omitted key generates fresh work. An authorized retry with the same retained identity returns the existing GUID without republishing, even if the body differs. The GUID identifies an incarnation; recreating a purged identity generates a new GUID, so old messages and links do not target the new operation. Neither the submission key nor its hash is returned by the default HTTP representation.

Only a newly created operation publishes a self-addressed CloudEvent command. The message carries `operationid` and `operationname`, with the normal event domain and tenant metadata. These attributes are not authentication or a substitute for trusted producer and routing configuration. The store enforces inactivity expiry independently of the message.

For atomic acceptance, the operation store and the transactional outbox must enlist in the same scoped relational unit of work. The acceptance transaction commits only the operation row and initiating outbox event; the relay publishes to the broker later. If commit acknowledgement is lost, retrying with the same operation identity can reconcile while that operation is retained.

Direct publishing is non-atomic. If a publisher outside the unit-of-work queue throws, the API attempts to mark the operation failed only when no subscriber attempt has begun, then rethrows the original exception. A broker send can have succeeded despite an error, and an operation-state update can also fail. A direct publisher used as the unit-of-work queue is likewise not atomic with the database. Applications own recovery for these cases; CoreEx does not enforce an outbox at acceptance.

Operations, HTTP idempotency and coordination are independent. Redis can retain HTTP responses for replay and provide general-purpose synchronization leases. An endpoint may use `Idempotency-Key` to derive a submission key, but CoreEx does not do so automatically. Redis receipts do not enlist in relational acceptance or completion and do not replace operation create-or-get. None of these guarantees covers work accepted after retention has expired or external effects that were not enlisted.

## Operation store and provisioning

| Component | Responsibility |
|---|---|
| `IOperationStore` / `OperationStoreBase` | Create-or-get, lookup, claim/renew/release, fenced completion, cancellation and cleanup. Lifecycle calls emit `OperationStoreInvoker` traces and debug logs. |
| `SqlServerOperationStore` / `PostgresOperationStore` | Relational stores over a purpose-built operations table. `InMemoryOperationStore` offers non-durable, process-local state. |
| `CoreEx.CodeGen` and DbEx | Generate and apply migrations for the operations table; no operation-store stored procedures or functions are required. |

Register `AddSqlServerOperationStore()` or `AddPostgresOperationStore()` in the runtime host. In the relational Database project, register `AddCoreExAssemblies<Program>()` and set `operations: true` in `dbex.yaml`. CodeGen creates a timestamped immutable migration; if generated on that run, rebuild the Database project and rerun `All` so DbEx can apply and journal it. The table defaults to `Operation` / `operation`; match the runtime schema and table to the YAML `schema` or `operationsSchema` and `operationsName`. See the [DbEx integration guide](../../src/CoreEx.CodeGen/Database/README.md).

The store retains the canonical instance ID and hashes the complete identity with `CompositeKey.ToCanonicalHash`. The versioned SHA-256 framing distinguishes null from an empty component and preserves ordinal identity, including case and trailing spaces. It rejects invalid UTF-8 input such as unpaired surrogates. Lookups also verify the stored identity components ordinally; database collation does not define operation identity. Treat keys as identifiers, not secrets.

| Data | Semantics |
|---|---|
| Status | `Accepted`, `Running`, `Retrying`, `Succeeded`, `Failed`, `Cancelled` or `Expired`. A running operation can have an expired claim and still be recoverable. |
| Initiator and claim | `InitiatedBy` records the trusted owner. The execution fence checks operation ID, claim owner, attempt and expiry. Cancellation requests are recorded separately from terminal cancellation. |
| Progress, errors and result | Progress and error details are safe projections. Successful completion can store one application-owned resource URI or validated inline JSON, limited to 32,768 characters. |
| Lifetimes | The effective `InactivityTimeout` and `TerminalRetention` (24 hours each by default) are recorded at creation and not reset by duplicates. Durations round up to whole milliseconds. |
| Timestamps | `AbandonAfter` is the inactivity deadline, not a handler runtime limit. Creation and release base it on database time; claim and renewal base it on claim expiry. `PurgeAfter` determines when retained terminal state can be deleted. |
| Concurrency token | SQL Server uses `RowVersion`; PostgreSQL uses `xmin`. `xmin` is transaction-scoped and can repeat, so it is not a unique per-mutation or per-incarnation token. Neither serves as the execution fence. |

Create and complete join an existing explicit database transaction or use a store-owned one. Claims, renewals, releases and cancellation use short independent transactions; cleanup uses bounded statements on an independent connection. SQL Server clones the connection and PostgreSQL uses the registered `NpgsqlDataSource`; `OperationDatabaseFactory` can override the independent connection. Do not claim an operation inside the transaction that created it before commit. No ambient `System.Transactions` or distributed transactions are required.

Runtime SQL is embedded and parameterized; configured identifiers are delimited and escaped. The database supplies UTC timestamps. Claim and fenced state changes observe time after taking the row lock, so a lock wait cannot revive a stale claim. For create-or-get, SQL Server locks the key range before observing creation time; PostgreSQL finalizes a newly inserted row's timestamps after any conflicting insert resolves. Cleanup expires unfinished operations after inactivity and purges terminal operations after retention; it never purges active work.

## HTTP status, result and cancellation

The API host establishes the execution principal and tenant. Ownership compares `AuthenticationUser.UserName` to `InitiatedBy` ordinally within the operation's domain, tenant and name. The environment user and unknown users do not establish HTTP ownership. An operation type can opt in to anonymous ownership with `AllowAnonymous(true)`; callers then share an owner and the random operation ID acts as a bearer capability. This is appropriate for unauthenticated samples, not a substitute for authentication. Additional per-type authorization cannot bypass ownership.

| Route | Behavior |
|---|---|
| `GET /operations/{id}` | Returns `200` with the public operation status or `304` on an ETag match. Exposes `accepted`, `running`, `retrying`, `succeeded`, `failed`, `canceled` and `expired`; ongoing work can include `Retry-After`. The ETag hashes the public representation rather than using the database token. |
| `GET /operations/{id}/result` | On success, returns `200` with inline JSON (or `304`), `303` to an application-owned resource, or `204` if neither is supplied. Unsuccessful or unfinished operations return `409` with `operation-not-succeeded`. |
| `POST /operations/{id}/cancel` | Cancels accepted or retrying operations immediately, or requests cooperative cancellation of running work. Terminal conflicts return `409`; types can disable cancellation. |

Missing or unauthorized work returns `404`. Operation and result links honor `PathBase`, `UseAbsolutePaths` and `WebApiBase.BaseAddress`. A `202`, `404`, stale status or expiry is not evidence that business effects did or did not occur. Check the existing operation or reconcile by the same submission key rather than blindly submitting a new one.

## Relational subscriber integration and proof

Register `DatabaseOperationSubscriberBehavior` on the existing subscriber, before transaction-sensitive behaviors. Purely observational behaviors can wrap it, but no earlier behavior can open the business transaction or perform writes that must be atomic with completion. The operation store, `IDatabaseUnitOfWork` and used transactional outbox must share the exact same scoped `IDatabase`. The generic subscriber pipeline does not enforce registration or ordering. See [tracked relational subscribers](../../src/CoreEx.Database/README.md#tracked-relational-subscribers) for receiver configuration and handler APIs.

1. The behavior verifies the CloudEvent metadata, stored identity and tenant before invoking the handler. Missing or mismatched state is dead-lettered; unavailable state is retried rather than executed untracked. Retained terminal state prevents repeat execution. Broker routing selects the handler; the operation name does not prove which CLR handler was selected.
2. The worker claims independently and renews the claim while running (one minute by default; renewal every third of the duration). The lease is a recovery and fencing window, not a work-duration limit, and is separate from Service Bus auto-lock renewal.
3. The behavior owns the outermost business transaction. Success requires fenced completion and outbox flush before commit. A lost fence, cancellation, handler failure or failed completion rolls back local business and outbox writes; failure or cancellation is recorded separately while the claim is still owned. Cancellation is cooperative; a request recorded before the success completion row lock prevents success.
4. Retryable tracked outcomes use broker redelivery and a fresh scope, not the receiver's in-process `MessageResiliency`. A permanently rejected message can be dead-lettered; lost, bypassed or broker-dead-lettered delivery can leave state unfinished until inactivity expiry.

Tracked-only handlers import `CoreEx.Database.Operations` and call `args.EnsureTrackedOperation()` before business work. `SetOperationProgressAsync` records progress independently, and `SetOperationResultLocation` or `SetOperationResultData<T>` captures one successful result for the attempt. These extension methods store per-delivery state in `EventSubscriberArgs.Properties`, leaving the Events package independent of database operations. Result capture does not complete the operation. Only work actually enlisted in the verified transaction is atomic. Earlier commits, other connections and external calls still need business idempotency or compensation; delivery is at least once.

The [framework Aspire test](../../tests/aspire/CoreEx.Operations.Test.Aspire) exercises API acceptance, a PostgreSQL outbox, broker redelivery after rollback, retained progress and a single committed business row and output event. The [Contoso Products Aspire test](../../samples/aspire/Contoso.Test.Aspire/E2ETest.InventoryAdjustTracked.cs) covers `/api/inventory/adjust/async`, polling, results, replay, operation-key reconciliation and bounded waiting through the existing relay and subscriber. These are local PostgreSQL and Service Bus emulator proofs, not evidence of exactly-once delivery, cloud failover or atomic external effects. Sample owner isolation is tested at the API boundary, not by the unauthenticated Aspire flow.

## Bounded wait

`WithPreferWait()` opts an operation type into tracked POST `Prefer: wait=N`. The effective wait is the smallest of the client's whole-second request, host `OperationsOptions.MaxWait` and operation maximum. The host can disable waiting by setting its maximum to zero. The monotonic budget starts at `PublishAsync` entry and includes preparation and acceptance; it does not interrupt acceptance.

Waiting requires the store and any resolved unit of work to report no active transaction through `ITransactionState`. An active or unknown transaction, an untracked endpoint or an unfinished duplicate does not wait. A finished, authorized duplicate can return its result without publishing again. A publisher that defers sending may outlast the wait; reporting no active transaction is not proof of durable commitment or delivery.

An honored wait reads immediately and backs off (100 milliseconds initially, up to one second by default), reauthorizing each observed state. If the next poll interval does not fit, the deadline ends the wait without another read. Store and authorization implementations must cooperate with cancellation. Canceling the HTTP request stops observation, not accepted work.

`Operation-Location` is retained and `Preference-Applied: wait` identifies an honored wait. Success returns `200` with inline JSON and its representation ETag, `303` to a resource, or `204` with no result; a POST does not return `304`. Failure, cancellation or expiry returns a distinct `409` problem; timeout returns `202` with the latest known state. Observation failure returns sanitized `503` with the operation link so the client can reconcile. Authorization denial remains a nondisclosing `404`.

Enabled tracked responses vary on `Prefer` and are `private, no-store`. By default HTTP idempotency excludes `Prefer` from fingerprints and `Preference-Applied` from replayed headers; replay retains the operation link and does not wait again.

## Cosmos boundary

Cosmos `TransactionalBatch` can include only one container and logical partition. An independent state container cannot commit atomically with a business mutation and its outbox. The Cosmos outbox requires an active unit of work bound by an enlisted mutation and a `/partitionKey` container path; it is not a generic publish-only tracked publisher.
