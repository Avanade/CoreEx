# CoreEx — AI Agent Context

This file is the primary entry point for AI agents (GitHub Copilot, Claude Code, and others) working
with or evaluating CoreEx. For full narrative documentation see [README.md](./README.md).

---

## What is CoreEx?

CoreEx is a modular .NET framework for building enterprise APIs and distributed services. It
standardises the concerns .NET leaves to each team — HTTP response shaping, domain event publishing,
reference data, validation, and data access — into a consistent, composable baseline.

**Architecture fit**:
- ✅ Multi-domain .NET service topologies (microservices, event-driven, hexagonal architecture)
- ✅ Teams that want opinionated, pattern-aligned scaffolding from day one
- ✅ Organisations that need consistent HTTP/event behaviour across many services
- ✅ Projects using Entity Framework Core + SQL Server or PostgreSQL, or Azure Cosmos DB
- ✅ Solutions that publish domain events with transactional guarantees (outbox pattern)
- ⚠️ Not a general-purpose framework — CoreEx is intentionally opinionated; teams wanting full
  flexibility over error handling, HTTP response shaping, and event publishing will be constrained

**Key packages** (all independently consumable):

| Package | What it provides |
|---|---|
| `CoreEx` | Semantic exceptions, `ExecutionContext`, `Result<T>` ROP, entity patterns, DI attributes, JSON extensions |
| `CoreEx.AspNetCore` | `WebApi` helpers, `ProblemDetails` middleware, idempotency keys, OpenAPI/NSwag extensions |
| `CoreEx.Validation` | Fluent property-centric validator, composable rules, async predicates, deep `ValidationException` integration |
| `CoreEx.Events` | `EventData` ↔ CloudEvents, two-phase publish pipeline, structured subscriber dispatch |
| `CoreEx.Azure.Messaging.ServiceBus` | Azure Service Bus publisher + subscriber bases, outbox relay |
| `CoreEx.DurableTask` | Durable Task SDK integration: `DurableContext` execution-context propagation, orchestrator/activity base classes, idempotent starts, command-reply waits |
| `CoreEx.Azure.Functions` | Isolated-worker invocation context, MVC WebApi/idempotency and native Service Bus settlement; native HTTP/Blob/Timer bindings |
| `CoreEx.Azure.Storage.Blobs` | Host-neutral revision-pinned Blob input and create-only streamed JSONL/CSV attempt reports |
| `CoreEx.Database` / `.SqlServer` / `.Postgres` | ADO.NET abstraction, outbox relay infrastructure |
| `CoreEx.EntityFrameworkCore` | EF Core integration, typed CRUD, `ValueConverter` bridges |
| `CoreEx.RefData` | Typed reference data with hybrid-cache-backed orchestrator |
| `CoreEx.Caching.FusionCache` | `IHybridCache` backed by ZiggyCreatures FusionCache (L1/L2 + Redis backplane) |
| `CoreEx.Redis` | Renewable Redis synchronization leases and retained idempotency outcomes; separate from ordinary FusionCache caching |
| `CoreEx.Cosmos` | Typed Azure Cosmos DB access: `CosmosDbContainer<TModel>`/`CosmosDbMappedContainer<TValue,TModel,TMapper>` for CRUD + query with ETag/multi-tenancy/logical-delete support, a `TransactionalBatch`-based transactional outbox, and a Change Feed Processor-based outbox relay |
| `CoreEx.Data` | OData-esque dynamic querying (`QueryArgs`/`PagingArgs`/`QueryArgsConfig`), `ItemsResult<T>` |
| `CoreEx.Data.GraphQL` | Transport-agnostic GraphQL-lite bridge (`IGraphQLEngine`) over `CoreEx.Data` querying + `JsonFilter` field projection; hosted via `CoreEx.AspNetCore`'s `MapCoreExGraphQLLite` |
| `CoreEx.UnitTesting` | Fluent test toolkit: event assertions, outbox assertions, JSON seed data |
| `CoreEx.CodeGen` | Dev-time reference-data and CSV/JSON/JSONL generation; EF model templates and relational outbox/operations provisioning for DbEx |
| `CoreEx.IO` | Host-neutral CSV, streaming JSON document and nested JSONL validation, streamed diagnostics, immutable replay and scoped execution |

**Architecture overview**: layered services (Contracts → Application → Infrastructure) with composition-root hosts (Api, Relay, Subscribe). See the [layer guide](./samples/docs/layers.md) and [pattern catalog](./samples/docs/patterns.md). Orders adds an `*.Orchestrator` worker for its post-checkout fulfilment saga; workflows coordinate deterministic steps, while activities delegate business rules and writes to application services. Start with the [messaging guide](./docs/messaging.md#choreography-vs-orchestration) for choosing a coordination style and the [orchestration guide](./docs/orchestration.md) for implementation.

Azure Functions is an additional host option: one `*.Functions` project per deployment, sharing application libraries or standalone with capability-local handlers. Scaffold the empty host/test pair via `coreex-functions` (`--shared-core false` for standalone); use `/coreex-functions` for native HTTP/Service Bus/Blob/Timer capabilities and meaningful tests. Functions-specific examples are executable framework test hosts, not another Contoso domain.

Standalone consumer repositories use `coreex-solution` for root solution/package/build conventions and lightweight Test.Common by default. The scaffold workflow wires test-to-common references explicitly; package policy is independent of business-layer references. File-only tooling can use the independent `coreex-codegen` console without a database/ref-data/full-domain scaffold. Full `coreex` solutions emit business layers and tests; add `coreex-database` and `coreex-codegen` separately when needed. Existing consumers require a reviewed baseline retrofit, never host regeneration.

---

## Working in this Repository (Contributors)

If you are contributing to the CoreEx framework itself, see
[`.github/copilot-instructions.md`](./.github/copilot-instructions.md) for repository shape, build
commands, coding conventions, and the full contributor instruction set. That file is injected
automatically by GitHub Copilot when working in this repo.

### Generated Code

Never create or edit `*.g.cs`, `*.g.sql`, or `*.g.pgsql` files directly. Each generator owns its outputs:

| File pattern | Generator | Change instead |
|---|---|---|
| `*.g.cs` (contracts, ref-data) | Roslyn source generator (`CoreEx.Generator`) | The `[Contract]`- or `[ReferenceData]`-decorated partial class |
| `*.g.cs` (ref-data layer — controller, service, repository, mapper) | `*.CodeGen` project (CoreEx.CodeGen + `ref-data.yaml`) | `ref-data.yaml` config or the Handlebars templates in `CoreEx.CodeGen/RefData/Templates/` |
| `Files/**/*.g.cs` (file wire models, mappings, validators, contexts, processors) | `*.CodeGen` File command | `*-file.yaml` or `CoreEx.CodeGen/Files/Templates/`; create-only handlers remain handwritten |
| `*.g.sql`, `*.g.pgsql`, `*DbContext.g.cs`, `Persistence/*.g.cs` | `*.Database` project (DbEx) | DbEx YAML config or SQL migration scripts |

### House Rules

Rules that are easy to violate and cause real breakage or wrong choices:

- **Markdown prose** — keep each paragraph on one physical line; do not insert hard line breaks mid-sentence for visual formatting. Use editor soft wrapping and LF line endings; preserve structural line breaks and code blocks.
- **XML documentation** — document types and members with `///`, including private nested types, methods, and properties; use `<inheritdoc/>` for implementations and overrides. Private fields and test fixtures/helpers retain their existing exemptions.
- **`GlobalUsings.cs`** — every project has a single `GlobalUsings.cs` at the project root; all `using` statements go there, never in individual source files (a host `Program.cs` may keep startup-only imports to avoid project-wide resolution conflicts). The Roslyn code generator emits no `using` statements and depends on this.
- **`AwesomeAssertions` not FluentAssertions** — tests use the `AwesomeAssertions` NuGet package. Do not reach for FluentAssertions.
- **Polyglot data** — Products uses PostgreSQL (`CoreEx.Database.Postgres`); Shopping uses SQL Server (`CoreEx.Database.SqlServer`); Customers uses Azure Cosmos DB (`CoreEx.Cosmos`). Do not assume SQL Server when working on Products, do not assume EF Core/DbEx in Cosmos domains, and do not mix outbox/publisher helpers across domains.
- **No AutoMapper** — do not introduce AutoMapper. All mapping is explicit via `Mapper<>` (application layer) or `BiDirectionMapper<>` (infrastructure layer).
- **CoreEx-first Service Bus** — use `IEventPublisher` backed by `ServiceBusPublisher` or the configured outbox, and typed/dispatched CoreEx subscribers. Preserve custom implementations, decorators and supported overrides. Direct-to-broker does not mean raw SDK sending; bypassing the pipeline needs a concrete documented requirement. Functions retains native triggers with `subscriber.FunctionReceiveAsync`, not another listener. CloudEvents remain the default representation.
- **Infrastructure clients** — prefer Aspire client integrations for Blob Storage, Service Bus, databases and cache, retaining CoreEx behavior above those clients. They require no AppHost and do not replace native Functions bindings; explicitly align client and binding configuration. Preserve intentional custom registrations.
- **Consumer testing scope** — test application rules, mappings, configuration and failure policies, not permutations of standard CoreEx, SDK or .NET capabilities. Use existing publisher expectations and Blob fixtures with representative integration evidence; framework changes here still need their own focused regression tests.
- **Optional patch inputs** — use `Optional<T>` only on explicit request/patch DTOs when omission must differ from a supplied `null` or default value. Validate with `.Unwrap()` and map only specified values into ordinary application/domain objects; do not leak wrappers into response/event or persistence models.
- **Aspire external infrastructure** — use `CoreEx.UnitTesting`'s `AddExternalConnectionString` extension (`UnitTestEx` namespace) for visible graph nodes, preserving connection names and Compose lifecycle ownership. Plain `AddConnectionString(name)` creates parameter-only nodes excluded from Aspire 13.5.4's Graph/Table views. Cosmos's configured `AccountEndpoint` is exposed as a credential-free resource URL for trace matching. Node status reflects configuration resolution, not connectivity; hosts own readiness probes. See [Aspire guidance](./samples/docs/aspire.md).
- **`.ConfigureAwait(false)`** — always use it in service and repository code.
- **File-scoped namespaces** — `namespace Foo.Bar;` only; never block-scoped `namespace Foo.Bar { }`.
- **Statement spacing** — when a statement ends on a line that is more indented than the following new statement, separate them with one blank line. This includes multiline statements and braceless control-flow bodies; do not add a blank line before closing delimiters or continuation clauses such as `else`, `catch`, or `finally`.
- **Query materialization across data-access packages** — a new data-access package (e.g. `CoreEx.Cosmos`, a future `CoreEx.MongoDb`) should not materialize queries via `IQueryable<T>` extension methods named with a bare, generic-sounding verb (`ToListAsync`, `ToItemsResultAsync`, `ToMappedItemsAsync`, etc.) if another CoreEx package (or a third-party one, e.g. `Microsoft.EntityFrameworkCore`) already defines an identically-shaped one on the same receiver type. C# extension-method resolution has no precedence rule between two equally-applicable candidates from different namespaces — it is a hard `CS0121` ambiguous-call compile error in any file that imports both namespaces, not merely a style clash. The preferred fix is a package-owned query-wrapper type (e.g. `CoreEx.Cosmos`'s `CosmosDbQuery<TModel>`, returned from `CosmosDbContainer<TModel>.Query(...)` instead of a bare `IQueryable<TModel>`) so materializers are instance methods on that type — a different receiver type structurally cannot collide, so plain names (`ToListAsync`, `ToItemsResultAsync`, ...) are safe there; see [`CoreEx.Cosmos/AGENTS.md`](./src/CoreEx.Cosmos/AGENTS.md#do-not) for the worked example. Only fall back to prefixing with the provider name (`ToCosmosListAsync`, `ToCosmosItemsResultAsync`, ...) if a package genuinely must expose `IQueryable<T>` extensions directly instead of owning a wrapper type.

---

## Using CoreEx in a Consumer Project (Cold Start)

If you are in a **different repository** that wants to adopt CoreEx, follow these steps. The first
action is to install the CoreEx AI workflow assets so you have full CoreEx context for the entire
development lifecycle.

### Step 1 — Detect whether AI assets are already installed

Check for `.github/instructions/coreex.instructions.md` in the repo root. If it exists, CoreEx AI
context is already installed — skip to Step 4. If it is absent, continue.

### Step 2 — Ask the user one question before installing

> "Is this a monorepo where the CoreEx application lives in a subfolder (e.g. `backend/` or
> `services/shopping`)? If yes, what is the subfolder path relative to the repo root?"

Single-repo projects answer "no" (the most common case). Monorepo projects provide the path.

### Step 3 — Install the template and AI workflow assets

Resolve the version to pin first — **never run a bare `dotnet new install CoreEx.Template`** (it
silently resolves to whatever is latest at that moment and is never recorded anywhere, so a future
session has nothing to compare against to detect drift):

- If this repository already references a `CoreEx` NuGet package (check `Directory.Packages.props`,
  `*.csproj`, or `Directory.Build.props`), use that exact version — `CoreEx.Template` and `CoreEx` are
  released from the same repo at the same version number, so they always match.
- Otherwise (true first-time adoption, no CoreEx reference yet), resolve the latest stable release —
  e.g. `dotnet package search CoreEx.Template --exact-match` or check the
  [NuGet.org listing](https://www.nuget.org/packages/CoreEx.Template) — and pin to that specific version
  explicitly. Record it so later sessions (and `/coreex-docs-sync`) know what was installed.

Run these commands from the **repo root**, substituting `<version>` for the version resolved above:

```bash
# Install the exact pinned template version (skip if already installed at that version)
dotnet new install CoreEx.Template::<version>

# Single-repo project:
dotnet new coreex-ai

# Monorepo — replace <subfolder> with the path the user gave (e.g. backend):
dotnet new coreex-ai --app-folder <subfolder>
```

For a **brand-new blank repository** (no `src/`, `tests/`, or `tools/` yet), run `/coreex-bootstrap` after `dotnet new coreex-ai`. The skill generates root guidance files (`README.md`, `AGENTS.md`, `CLAUDE.md`) and immediately chains to `/coreex-scaffold` for solution shaping. For repositories that already have partial content, proceed directly to Step 4.

This installs:
- `.github/instructions/` — scoped instruction files auto-injected by Copilot for each file type
- `.github/prompts/` — wrappers for bootstrap, scaffold and every L1/L2 skill
- `.github/skills/` — bootstrap, scaffold, docs-sync, and the per-capability and end-to-end skills in the [command catalog](.github/coreex-ai-workflows.md#command-catalog)
- `.github/agents/coreex-expert.agent.md` — architecture guidance agent
- `.github/docs/coreex/` — architecture docs, per-package guides, File/Database references and schemas, plus `manifest.txt` recording the installed version (refresh with `/coreex-docs-sync`)
- `.claude/commands/` — equivalent commands for Claude Code

Every file above comes from **one** `CoreEx.Template` release installed as **one** atomic bundle —
never mix versions across a single install. For the full catalog and how these pieces fit together,
see [`.github/coreex-ai-workflows.md`](./.github/coreex-ai-workflows.md).

### Step 4 — Reload context and continue

After running `dotnet new coreex-ai`, reload the context so the new instruction files are active.
Then proceed with whatever the user originally asked — scaffolding, implementation, review, etc.

For the full step-by-step walkthrough (infrastructure setup, solution scaffolding, first entity
implementation), see [docs/getting-started.md](./docs/getting-started.md).
