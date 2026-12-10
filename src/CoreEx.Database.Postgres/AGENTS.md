# CoreEx.Database.Postgres — AI Usage Guide

PostgreSQL implementation of `IDatabase` / `IUnitOfWork` with transactional outbox support.

## Registration

```csharp
// Program.cs
builder.AddAzureNpgsqlDataSource("Postgres");   // Aspire resource name
builder.Services
    .AddPostgresDatabase()
    .AddPostgresUnitOfWork()
    .AddPostgresOutboxPublisher()               // transactional outbox publisher
    .AddDbContext<MyDbContext>()
    .AddEfDb<MyEfDb>();
```

## Error Code Convention

Functions/procedures raise `SQLSTATE` values to signal domain exceptions — no application-layer switch statements.

| SQLSTATE | CoreEx exception |
|---|---|
| 56001 | `ValidationException` |
| 56002 | `BusinessException` |
| 56004 | `ConcurrencyException` |
| 56005 | `NotFoundException` |
| 56006 | `ConflictException` |
| 56007 | `DuplicateException` |

## Outbox

`PostgresOutboxPublisher` writes events to the outbox table within the current `TransactionAsync` scope. The `PostgresOutboxRelayHostedService` polls and forwards them to `IEventPublisher` (typically Azure Service Bus).

```csharp
// Relay host Program.cs
builder.Services
    .AddPostgresDatabase()
    .AddPostgresUnitOfWork()
    .AddPostgresOutboxRelay();

builder.AddPostgresOutboxRelayHostedService();  // called on builder, not builder.Services
```

`PostgresOutboxRelayHostedService` self-pauses/self-resumes via `DatabaseOutboxRelayHostedServiceBase.Resiliency` (a Polly circuit breaker, same shape as the Cosmos DB and Azure Service Bus relays) - a sustained failure ratio pauses the whole hosted service for an exponentially-increasing backoff, then automatically resumes to re-test recovery, without requiring a manual `ResumeAsync()` call. A failure for one partition no longer prevents other, unrelated partitions from being attempted in the same tick.

Poison-message/dead-letter handling is still **not implemented** - a permanently-failing row is cancelled and rescheduled with backoff forever, with no built-in give-up. The claim query claims a *strictly contiguous* run starting from the oldest pending row for a given tenant/partition, stopping at the first still-leased-or-unavailable row - a permanently-failing row therefore stays the oldest pending row forever and blocks every row after it in the same partition from ever being claimed, indefinitely, not just delayed. The circuit breaker mitigates the blast radius (other partitions keep flowing, and the host self-recovers once the underlying cause clears) but does not solve this - the affected partition itself remains stuck until an operator intervenes.

**Detecting a stuck partition:** `postgres.outbox.enqueue` continuing to climb while `postgres.outbox.relay.publish` stays flat for the same partition is the signal. `postgres.outbox.relay.oldest_lag`/`newest_lag` are recorded on both a successful and a failed publish attempt, so they keep climbing (rather than going silent) for as long as a batch keeps failing - alert on a sustained rise in `postgres.outbox.relay.oldest_lag`, not just on `postgres.outbox.relay.publish.failed`, since a low failure count can still mean one partition has been stuck for a long time.

## Operations store

`PostgresOperationStore` is the relational `IOperationStore` over a single purpose-built operations table, using embedded parameterized SQL with no stored functions. Register it with `services.AddPostgresOperationStore()` after `AddPostgresDatabase()`; the registered `NpgsqlDataSource` supplies independent connections. The store defaults to `snake_case(DomainName)` and `operation`; use `AddPostgresOperationStore(schema: "sales")` for a different or otherwise unsuitable default schema, and `AddPostgresOperationStore((_, s) => s.TableName = "sales_operation")` where the default table name clashes with a business table (as with the outbox, the default is overridable rather than reserved). Provision the table by setting `operations: true` in the Database project's `dbex.yaml`; `operationsSchema` optionally overrides the root `schema`, and `operationsName` overrides the table name. Match both values on the store. CoreEx.CodeGen writes a timestamped, gen-once migration into `Migrations/`; DbEx stops for a rebuild if it is newly created, then applies and journals it on the next run. Do not export or hand-author the table. Create and complete join the ambient transaction; claim, renew, release, cancel and cleanup use an independent connection. Fences observe database time after locking the row; the ETag is the system `xmin` column. See the [operation store design](https://github.com/Avanade/CoreEx/blob/main/docs/design/async-operations-design.md#operation-store-and-provisioning).

`xmin` is transaction-scoped and transaction IDs can wrap around, so the ETag is not guaranteed to change on every mutation or recreation. Use `OperationId` to distinguish incarnations and the claim fields for execution fencing.

## OpenTelemetry

```csharp
builder.WithCoreExTelemetry()
    .WithCoreExPostgresTelemetry()
    .UseOtlpExporter();
```

## Do Not

- Do not mix `UseExpectedSqlServerOutboxPublisher` / `ExpectSqlServerOutboxEvents` in tests for a Postgres-backed domain — use the Postgres equivalents.
- Do not call `AddPostgresOutboxRelayHostedService()` on `builder.Services` — call it on `builder`.

## Further Reading

- [README](./README.md) — full API reference including `PostgresDatabase`, metrics, and Npgsql extensions.
- [CoreEx.Database](../CoreEx.Database/README.md) — abstract base types.
- [Infrastructure layer](../../samples/docs/infrastructure-layer.md) — PostgreSQL-specific repository, mapper, and outbox wiring in the Products sample.
- [Tooling](../../samples/docs/tooling.md) — `*.Database` project (DbEx) for PostgreSQL schema generation and outbox infrastructure setup.
