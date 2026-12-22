# app-name -- CoreEx Business Layers

This solution contains the **CoreEx business layers** (Contracts, Application, Infrastructure) and tests for the `domain-name` domain; hosts and tools are added with the other `coreex-*` templates.

**AI assistance:** if `.github/instructions/` is absent, install the CoreEx AI workflow assets (instructions, skills, prompts, agents) at the **repo root**, from the CoreEx.Template release matching this solution's CoreEx version:

```bash
# Single-repo (most common):
dotnet new coreex-ai

# Monorepo (CoreEx under a subfolder):
dotnet new coreex-ai --app-folder <relative-path-from-root>
```

Once installed, run `/coreex-scaffold` to add missing hosts or `/coreex-expert` for architecture guidance.

> After bumping the CoreEx NuGet version in `Directory.Packages.props`:
> - Re-run `dotnet new coreex-ai --force` to update instruction and prompt files to the new version.
> - Run `/coreex-docs-sync` to refresh the local `.github/docs/coreex/` cache.

---

## Project Structure

```
app-name/
+-- src/
|   +-- app-name.Contracts/        # Public contracts: entities, DTOs, event schemas
|   +-- app-name.Application/      # Business logic: services, validators, repository interfaces
|   +-- app-name.Domain/           # (coreex-domain addon, optional) Aggregates, value objects, domain events
|   +-- app-name.Infrastructure/   # EF Core / Cosmos DB repositories, outbox, external integrations
+-- tests/
|   +-- app-name.Test.Common/      # Shared test infrastructure: TestData marker, embedded seed data, ServiceBus (code-based topic/queue configuration)
|   +-- app-name.Test.Unit/        # Fast isolated unit tests (validators, services, no I/O)
+-- Directory.Packages.props       # Central NuGet version management (no versions in .csproj)
```

Database and CodeGen utilities are separate add-on templates (exact commands are in `README.md` → Developer tools). Add `coreex-database` for a provider-specific migration/provisioning project and `coreex-codegen` when reference-data or File generation is needed.
<!-- #if (refdata-enabled && has-data-provider) -->
`tests/app-name.Test.Unit` references `tools/app-name.Database` for its reference-data seed, so `coreex-database` must be added before the solution builds. This is a scaffold convention for a local database, not a CoreEx rule: reference data can equally be loaded in memory or from an HTTP adapter, but keep this solution's convention unless the user asks to change it. Do not remove that reference or copy the seed to work around a missing Database project; add the project.
<!-- #endif -->

---

## Feature Configuration

<!-- #if implement-sqlserver -->
- **Data provider:** SQL Server (`CoreEx.Database.SqlServer`, `CoreEx.EntityFrameworkCore`)
<!-- #elif implement-postgres -->
- **Data provider:** PostgreSQL (`CoreEx.Database.Postgres`, `CoreEx.EntityFrameworkCore`)
<!-- #elif implement-cosmos -->
- **Data provider:** Azure Cosmos DB (`CoreEx.Cosmos`) -- no EF Core; containers declared in `domain-nameCosmosDb` and provisioned by the `app-name.Database` project (`CosmosDbConsole`, added with `coreex-database`)
<!-- #else -->
- **Data provider:** None -- facade solution (e.g. over Dynamics 365 via HttpClient)
<!-- #endif -->
<!-- #if (refdata-enabled && has-data-provider) -->
- **Reference data:** Enabled -- `src/app-name.Application/ReferenceDataProvider.g.cs`; add `coreex-codegen` to generate the reference-data layer
<!-- #elif refdata-enabled -->
- **Reference data:** Enabled -- supply a provider for the owning source; unit tests use `tests/app-name.Test.Unit/Data/ref-data.seed.yaml`
<!-- #else -->
- **Reference data:** Disabled
<!-- #endif -->
- **Domain project:** Optional -- add `dotnet new coreex-domain -n app-name.Domain` when domain complexity warrants DDD
<!-- #if rop-enabled -->
- **Railway-Oriented Programming:** Enabled -- service methods return `Result`/`Result<T>`
<!-- #else -->
- **Railway-Oriented Programming:** Disabled -- standard exception-based error handling
<!-- #endif -->
<!-- #if (outbox-enabled && has-data-provider) -->
- **Transactional outbox:** Enabled -- events committed atomically with data via the outbox table
<!-- #else -->
- **Transactional outbox:** Disabled
<!-- #endif -->
<!-- #if implement-servicebus -->
- **Messaging:** Azure Service Bus (`CoreEx.Azure.Messaging.ServiceBus`)
<!-- #else -->
- **Messaging:** None configured
<!-- #endif -->
<!-- #if implement-redis -->
- **Cache provider:** Redis -- FusionCache (in-memory L1 + Redis L2 with backplane) for caching/reference data, and `CoreEx.Redis` coordination/idempotency; safe across multiple instances
<!-- #else -->
- **Cache provider:** InMemory -- no Redis (no `redis-cache` container); Api/Subscribe hosts use process-local `MemoryOnlyHybridCache` and `AddInMemoryCoordination()`, which log a start-up warning. Only for intentionally single-instance hosts (or solutions with no host needing a cache): cache entries, leases and idempotency records are not shared across instances/replicas and are lost on restart. Switch to Redis (record it here and add the `redis-cache` container) before scaling out or when a capability such as Functions idempotency needs cross-instance state
<!-- #endif -->

---

## Relevant Docs

`dotnet new coreex-ai` installs the following under `.github/docs/coreex/` (refresh later with `/coreex-docs-sync`):

- `.github/docs/coreex/layers.md` -- full layered architecture and dependency rules
- `.github/docs/coreex/patterns.md` -- CoreEx request/response and event patterns
- `.github/docs/coreex/application-scaffolding-guide.md` -- choosing the smallest safe CoreEx solution shape before adding code
- `.github/docs/coreex/contracts-layer.md` -- entities, DTOs, event schemas
- `.github/docs/coreex/application-layer.md` -- services, validators, repository interfaces
- `.github/docs/coreex/infrastructure-layer.md` -- EF Core / Cosmos DB, outbox, external integrations
- `.github/docs/coreex/testing.md` -- test project setup, `WithGenericTester`, `WithApiTester`
- `.github/docs/coreex/local-dev.md` -- running locally with .NET Aspire
- `.github/docs/coreex/tooling.md` -- Database and CodeGen tool projects
