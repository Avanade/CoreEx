# CoreEx.Redis Usage Guide

This guide covers host registration, lease usage, idempotency outcomes, key layout, operational limits and migration.

## Registration

When the host uses `Aspire.StackExchange.Redis.DistributedCaching`, `AddRedisDistributedCache("redis")` registers the host-owned `IConnectionMultiplexer` that `AddRedisCoordination()` resolves. The following example also registers `CoreEx.AspNetCore` HTTP idempotency:

```csharp
builder.AddRedisDistributedCache("redis");
builder.Services
    .AddRedisCoordination()
    .AddIdempotencyProvider();
```

For a coordination-only host, reference `Aspire.StackExchange.Redis` and use `builder.AddRedisClient("redis")` instead. Do not register both Aspire Redis client integrations for the same resource; distributed caching already adds the Redis client. Coordination does not use or register an `ICacheKeyProvider`; preserve that registration separately for ordinary caching.

For tests or intentionally single-instance applications, use the in-memory implementation instead:

```csharp
builder.Services
    .AddInMemoryCoordination()
    .AddIdempotencyProvider();
```

`InMemoryCoordination` shares state across DI scopes under one root service provider, without Redis. Independently built hosts/providers do not coordinate, even within the same operating-system process, and restarting loses the state. It is not a Redis failure fallback and does not coordinate across processes or replicas.

## Synchronization leases

`ISynchronizer` is a reusable acquisition service; `ISynchronizationLease` represents one acquisition. Acquisition returns null for contention and propagates backend failures. Dispose each lease, normally with `await using`, and link protected work to ownership loss:

```csharp
await using var lease = await synchronizer.TryAcquireAsync("scheduled-work", CompositeKey.Create("singleton"), cancellationToken).ConfigureAwait(false);
if (lease is null)
    return;

using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.OwnershipLost);
work.Token.ThrowIfCancellationRequested();
await ExecuteProtectedWorkAsync(work.Token).ConfigureAwait(false);
lease.OwnershipLost.ThrowIfCancellationRequested();
```

Disposal stops renewal and releases only the owner's claim. A lease is not a fencing token: code from a former owner can continue after expiry, so the protected resource must enforce fencing or durable uniqueness where stale writes matter.

The provider qualifies every name and key with the host `IHostSettings.DomainName` and, when present, the ambient `ExecutionContext.TenantId`. A tenant is an explicit isolation boundary: with a tenant the key is tenant-scoped, without one it is domain-wide. Supply the same stable name and key on all replicas. Keys are purpose-separated between leases and idempotency and do not use `ICacheKeyProvider`. A synchronized timer derives its lease name from the service type and `SynchronizerName`; its lease is domain-wide by default and tenant-scoped if its execution context is configured with a tenant.

## Idempotency outcomes

HTTP idempotency uses one authoritative claim/outcome record. Completed responses, including normally rendered application errors, are replayed. A thrown exception, cancellation, or response-rendering failure after application execution begins can leave an unknown business outcome; CoreEx retains an indeterminate record rather than automatically re-executing. Do not generate a new key to bypass an indeterminate result.

`CoordinationOptions` defaults to a 60-second lease, renewal every 20 seconds, a five-second backend-operation timeout, and eight-hour idempotency retention. Terminal retention starts at completion; an expired processing claim remains indeterminate for one retention window after its deadline, then expires and can execute again. Duplicate reads do not extend retention. Reconciliation requires the expected revision and external verification that the old operation cannot commit.

HTTP code can explicitly request release of a live idempotency attempt only when it can prove that retry is safe. Tracked publishing does not release or reconcile HTTP attempts automatically; it deduplicates by operation identity. Redis serializes release against renewal and completion and deletes only the same owner's pending, unexpired claim. A timeout or lost acknowledgement is not proof of release; the HTTP provider returns a store failure and does not promise that a same-key retry can proceed.

`AddRedisCoordination` advertises a 1 MiB maximum serialized response payload by default through `IIdempotencyStore.MaxPayloadSize`. Configure `maxIdempotencyPayloadSize` to a different positive byte limit, or `null` for no configured ceiling. A replayable response must be non-empty; `null` records a completed/no-replay outcome. HTTP idempotency stores a response only when both `MaxCachedResponseBodySize` and the store's payload ceiling permit it; otherwise the original caller still receives the response but subsequent requests cannot replay it.

The default HTTP header parser accepts quoted Structured Field strings and supported legacy bare keys; `StrictHeaderValidation = true` accepts only quoted strings. HTTP keys are qualified by the host domain and, when present, the ambient tenant. Run authentication and authorization before replay. See the [HTTP idempotency guide](../CoreEx.AspNetCore/Idempotency/README.md) for request identity and response handling.

## Redis key layout

Redis uses provider-specific, case-sensitive namespaces. Lease and idempotency keys start with `CoreEx:coordination:v1:lease:` and `CoreEx:coordination:v1:idempotency:` respectively. Each is followed by `domain:{domain}[:tenant:{tenant}]:operation:{operation}:instance:{instance}`; the `tenant` segment is present only when a tenant ID is set, so domain-wide keys omit it.

Reserved characters in each identity value, including colons and Redis glob metacharacters, are UTF-8 percent-encoded so components cannot escape their segments. Redis rejects malformed Unicode in identity values rather than replacing it with a character that could collide with another key. These segments are visible to Redis operators and tooling; do not put secrets or sensitive personal data in them. HTTP idempotency deliberately hashes its caller and HTTP key into the instance identifier, but that hash is not an authorization credential or a guarantee against guessing. Other providers choose their own representation of the identity.

## Guarantees and limits

Redis provides atomic coordination decisions against the participating authoritative primary, not exactly-once business execution. A lease cannot stop stale work after ownership expires, so lease expiry can permit overlapping execution. Asynchronous failover, restoring an older snapshot, eviction, manual deletion, or retention expiry can erase coordination state and permit repeated work. Use persistence and a no-eviction policy for coordination data where operationally appropriate, bound Redis operation timeouts, and do not silently fall back to in-memory state. A timed-out write may have committed; callers must treat unknown outcomes as indeterminate rather than blindly retrying.

Owner-checked decisions use single-key Lua scripts embedded from the [package's script sources](https://github.com/Avanade/CoreEx/tree/main/src/CoreEx.Redis/Scripts); each file documents its `KEYS`/`ARGV` contract. Idempotency deadline comparisons use Redis server time (`TIME`); scripts that read time and then write require effects replication (the default since Redis 5; always on in Redis 7+). Single-key scripts are Redis Cluster safe.

## Breaking migration and rollout

Coordination and idempotency take a name and `CompositeKey`. Different key layouts do not share leases or receipts, even when they describe the same operation. Coordinate any cutover across replicas, drain active leases and requests, and account for retained or indeterminate outcomes and their retry windows. A retry using a different layout cannot see its earlier receipt and can execute again; records are not automatically migrated. Custom providers must implement the name-and-key contracts and qualify them by domain and ambient tenant.

Replace `AddHybridCacheSynchronizer` with `AddRedisCoordination` (or `AddInMemoryCoordination` for a deliberately single-instance host). The `ISynchronizer` contract and its extensions are now in `CoreEx.Coordination` rather than `CoreEx.Hosting.Synchronization`; update imports and implementations to use the owned-lease API. Replace `AddHybridCacheIdempotencyProvider` with the selected coordination store plus `AddIdempotencyProvider`. Retain existing custom key-provider and FusionCache registrations for ordinary cache and reference-data use; coordination no longer depends on FusionCache semantics.

The Redis key namespace is versioned and old HybridCache entries are not imported as claims or terminal receipts. Do not run old and new replicas concurrently for operations that rely on the same idempotency keys: their stores do not share ownership decisions. Drain old replicas and complete a coordinated rollout before enabling the new provider, accounting for in-flight requests and the legacy response-retention window. Retried requests after rollout may execute if their only receipt existed in the old cache; assess that exposure before cutover.

## Further reading

- [CoreEx.Redis README](./README.md) - Package overview, capabilities and type reference.
- [ASP.NET Core idempotency](../CoreEx.AspNetCore/Idempotency/README.md) - Request identity and HTTP behavior.
- [Host composition patterns](https://github.com/Avanade/CoreEx/blob/main/samples/docs/hosts-layer.md) - Host-level setup patterns.
