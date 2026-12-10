# CoreEx.Redis

> Provides Redis-backed synchronization leases and retained idempotency outcomes for CoreEx.

## Overview

`CoreEx.Redis` implements CoreEx's host-neutral `ISynchronizer` and `IIdempotencyStore` contracts with atomic Redis operations. It depends on CoreEx and StackExchange.Redis, not ASP.NET Core, FusionCache, or `IHybridCache`.

The package qualifies keys by the host domain and ambient tenant, stores renewable owner-checked leases and retained idempotency outcomes, and exposes registration extensions over the host-owned Redis connection. CoreEx also provides an explicit in-memory implementation for tests and intentionally single-instance applications.

## Motivation

- Keep distributed coordination independent of ordinary hybrid caching and its cache-key policy.
- Provide shared Redis-backed leases and idempotency decisions across application replicas.

## Key capabilities

- 🔒 **Renewable synchronization leases**: coordinate work with owner-checked acquisition, renewal and release, and detect ownership loss.
- 🔁 **Retained idempotency outcomes**: atomically claim requests, replay completed responses, and surface in-progress, conflicting, unavailable or indeterminate states.
- 🗝 **Domain- and tenant-qualified keys**: isolate operation identities without relying on `ICacheKeyProvider`.
- ⚙️ **Explicit registration and bounds**: configure lease, timeout and retention options plus a maximum serialized response payload.

## Key types

| Type | Description |
|------|-------------|
| **[`RedisCoordination`](./RedisCoordination.cs)** | Redis-backed implementation of `ISynchronizer` and `IIdempotencyStore`. |
| **[`CoreExRedisExtensions`](./CoreExRedisExtensions.cs)** | Registers the Redis coordination providers over the host-owned multiplexer. |
| [`ISynchronizer`](../CoreEx/Coordination/ISynchronizer.cs) | Reusable acquisition service for owned synchronization leases. |
| [`ISynchronizationLease`](../CoreEx/Coordination/ISynchronizationLease.cs) | Represents one owned lease, including its ownership-loss token. |
| [`IIdempotencyStore`](../CoreEx/Idempotency/IIdempotencyStore.cs) | Defines atomic idempotency claims, retained outcomes and reconciliation. |
| **[`CoordinationOptions`](../CoreEx/Coordination/CoordinationOptions.cs)** | Configures lease duration, renewal, backend timeout and idempotency retention. |

## Related Namespaces

- **[`CoreEx`](../CoreEx/README.md)** - Defines the coordination and idempotency contracts and the in-memory implementation.
- **[`CoreEx.Hosting`](../CoreEx/Hosting/README.md)** - Provides synchronized hosted services that consume `ISynchronizer`.
- **[`CoreEx.AspNetCore.Idempotency`](../CoreEx.AspNetCore/Idempotency/README.md)** - Integrates idempotency outcomes with HTTP requests.
- **[`CoreEx.Caching.FusionCache`](../CoreEx.Caching.FusionCache/README.md)** - Provides ordinary hybrid caching independently of coordination.

## Additional Resources

- [Usage guide](./USAGE.md) - Registration, lease handling, idempotency behavior, guarantees and rollout guidance.
- [StackExchange.Redis](https://github.com/StackExchange/StackExchange.Redis) - The Redis client used by this package.

## AI Usage Guide

An [`AGENTS.md`](./AGENTS.md) file is included with this package. AI coding assistants can use it for registration, usage patterns and safety boundaries.
