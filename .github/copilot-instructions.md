---
# applyTo is intentionally omitted — this file is applied globally by VS Copilot convention for copilot-instructions.md.
description: "Project-wide guidelines and conventions for CoreEx development"
tags: ["guidelines", "conventions", "comments"]
---

# Copilot Instructions

## Purpose
CoreEx is a modular .NET framework for enterprise APIs and distributed services. Favor CoreEx-native primitives, patterns, and extensions over ad-hoc implementations.

## Project Configuration State (read before asking)

A CoreEx solution scaffolded with `dotnet new coreex` records its project-wide choices in the **solution-root
`AGENTS.md` "Feature Configuration"** block: `data-provider` (SQL Server / PostgreSQL / Cosmos / None), `refdata-enabled`,
`rop-enabled` (exception vs `Result<T>`), `outbox-enabled`, `messaging-provider` (Service Bus / None), and `cache-provider` (Redis / InMemory). Whether a Domain layer is
present is inferred from the existence of `src/*.Domain/` (added via `dotnet new coreex-domain`).

Before asking the user a project-wide question, **resolve it from that recording first**, cross-checked against the
real artefacts (package references, `dbex.yaml`, presence of the `*.Domain` project). Re-state the resolved values for
confirmation rather than re-prompting; if the recording and artefacts disagree, **stop and flag** rather than guessing.
When a change enables a feature the recording marks disabled (e.g. the first ref-data type in a `refdata-enabled:
false` solution), update the recording. The skills and instructions rely on this — it is what keeps them from
re-asking `data-provider`/`rop-enabled`/etc. on every task. (In this framework repository there is no such generated
solution; the rule applies to consumer solutions where these assets are installed.)

## Repository Shape
- `CoreEx.sln`: main solution for framework + samples.
- `src\`: reusable CoreEx libraries (AspNetCore, Database, EntityFrameworkCore, Events, Validation, DomainDriven, RefData, Caching, etc.).
- `gen\CoreEx.Generator\`: Roslyn source generator for contracts.
- `tests\`: framework-level tests.
- `samples\src\Contoso.*\`: sample domains split by layer/host.
- `samples\aspire\Contoso.Aspire\AppHost.cs`: orchestration entrypoint (plus `Contoso.Aspire.MockHost` for stub dependencies and `Contoso.Test.Aspire` for automated cross-domain smoke testing).
- `coreex-starter\`: separate starter template repo — ignore unless user wants starter changes.

## Build, Test, and Run
- **Build**: `dotnet build CoreEx.sln`
- **Test**: `dotnet test CoreEx.sln` or target specific projects.
- **Single test**: `dotnet test <proj> --filter "FullyQualifiedName~<name>"`
- **Local target framework (inner loop)**: projects multi-target `net10.0;net11.0`. Locally, develop, build, and test on `net10.0` Debug only — set the user environment variable `CoreExLocalTargetFramework=net10.0` (honoured by the root `Directory.Build.props` policy imported by `src`, `samples`, and `tests`; ignored when `CI=true` and by `dotnet pack`). The policy does not force Debug or change single-target projects. Keep framework defaults in props, not late targets or duplicate project declarations, so SDK initialization and Visual Studio framework discovery agree. Restart Visual Studio after changing the environment variable. Do **not** use `dotnet build -f net10.0` on the solution: it fails with `NETSDK1005` on non-net10 projects such as `CoreEx.Generator` (netstandard2.0). Avoid local Release builds unless specifically required. CI builds and tests all target frameworks in Release; run a full multi-target build locally (`-p:CoreExLocalTargetFramework=`) only when changing `#if NET…` code, framework-conditional package versions in `Directory.Packages.props`, or framework-sensitive APIs. For direct `msbuild -t:Pack` or Visual Studio Pack, explicitly clear `CoreExLocalTargetFramework`; unlike `dotnet pack`, those entry points do not supply the CLI's `_IsPacking` global property. `nuget-publish.ps1` already clears the switch.
- **Reclaiming disk**: run [`tools/clean-build-outputs.ps1`](../tools/clean-build-outputs.ps1) (`-WhatIf` to preview) to remove all `bin`/`obj` `Debug`/`Release` outputs.
- **Samples**: docker-compose infrastructure + dotnet run for Database projects + Aspire AppHost.
- **`CoreEx.Template` changes**: `dotnet build`/`dotnet test` do **not** exercise `src/CoreEx.Template/content/**` — that's raw `dotnet new` template content, not compiled C#. Any change under `src/CoreEx.Template/content/` (a host's `Program.cs`/`GlobalUsing.cs`/`.csproj`, a `template.json` symbol, etc.) must be validated by actually scaffolding it: run [`tools/validate-template-pack.ps1`](../tools/validate-template-pack.ps1), which packs the template, installs it, scaffolds every parameter combination it knows about into temp directories, and `dotnet build`s the ones flagged `Build = $true`. It also runs in CI (`.github/workflows/CI.yml`). If you add a new template, host, or parameter combination, add a matching scenario to the script's `$testScenarios` array — parameter-conditional bugs (an unconditional `global using`/`ProjectReference` that should have been gated behind a symbol like `has-data-provider` or `implement-servicebus`) only surface when the generated code is actually compiled, which most existing host-template scenarios don't yet do since they scaffold in isolation without their `coreex` solution siblings.
- **Template guidance comments**: first-use help in `src/CoreEx.Template/content/**` uses a per-line `#>` (YAML/scripts) or `//>` (C#) prefix so consumers and agents delete it on first real use; plain `#`/`//` comments are permanent. Start each guidance block with a `#> Template guidance: delete every '#>' line…` line.
- **Linting**: No separate `dotnet format`. Build is the lint pass (nullable, LangVersion=preview, TreatWarningsAsErrors in `src\Directory.Build.props`).
- **Formatting**: 4 spaces for `*.cs`, 2 spaces for `*.json|*.xml|*.yaml|*.props|*.csproj|*.sln|*.sql` per `.editorconfig`.
- **Line endings**: `.editorconfig` (`end_of_line = lf`) and `.gitattributes` (`* text=auto eol=lf`) both mandate LF. Tooling (`dotnet new` templating, Roslyn/Handlebars code generators, and file-writing AI tools) does not consult either file and can emit CRLF on Windows regardless. Before finishing any task that created or edited files, run `git add --renormalize <changed paths>` (or `.` if changes are broad) as a closing step — it is a no-op if nothing drifted, so always safe to run. Do this in addition to, not instead of, `run_build`.
- **Ad-hoc spike/reflection projects**: this repo uses Central Package Management (root `Directory.Packages.props`). A throwaway `dotnet new console` project scaffolded *inside* the repo tree (even outside `src\`/`tests\`) will silently inherit it and can fail to restore (`NU1008`) if it references a package/version not centrally pinned. Scaffold spike projects outside the repo tree, or set `<ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>` in the spike project's own `.csproj` to opt out locally.

## Local Development Infrastructure

All sample hosts depend on containerised infrastructure. Start it before running any host or integration test:

```bash
podman compose -f docker-compose.yml up -d   # Podman preferred; `docker compose` also works
```

| Service | Port(s) | Purpose |
|---|---|---|
| `db-sql-server` | 1433 | Shopping domain database; Service Bus emulator backing store |
| `db-postgres` | 5432 | Products domain database |
| `redis-cache` | 6379 | FusionCache Redis backplane (all domains) |
| `servicebus-emulator` | 5672 AMQP, 5300 mgmt | Azure Service Bus emulator; namespace `sbemulatorns`; topic `contoso` with subscriptions `products` and `shopping` (both session-enabled) plus session-enabled command queue `contoso-products`; config at `servicebus/Config.json` |
| `dts-emulator` | 8080, 8082 | Azure Durable Task Scheduler emulator; task hubs `default` and `orders` |
| `cosmos-emulator` | 8081 (HTTPS gateway), 8083 (health, `/ready`), 1234 (Data Explorer) | Azure Cosmos DB **vNext** (Linux) emulator, host networking; backs the Customers domain database and `CoreEx.Cosmos.Test.Unit`; no container cap (see `docker-compose.yml` comment) |
| `aspire-dashboard` | 18888 UI, 4317 OTLP | Standalone OpenTelemetry dashboard; usable without running the full Aspire AppHost |

Connection strings for each service in development are in each host's `appsettings.Development.json` under the `Aspire:` configuration key hierarchy. See [`samples/docs/local-dev.md`](../samples/docs/local-dev.md) for full detail, connection string patterns, and startup sequences.

## Architecture
- **Two roles**: framework packages (`src\`) + sample reference implementations (`samples\`).
- **Business layers** (strict inward dependency — inner layers have no knowledge of outer): `*.Contracts` → `*.Domain` (optional) → `*.Application` → `*.Infrastructure`. Confirmed by project references: `*.Domain` references only `*.Contracts`; `*.Application` references `*.Contracts` and `*.Domain`; `*.Infrastructure` references `*.Application` (and transitively `*.Domain`) — never the reverse in either case.
- **Host layers**: `*.Api`, `*.Relay`, `*.Subscribe`, `*.Functions`, and the optional `*.Orchestrator` worker demonstrated by Orders. The worker owns deterministic process coordination; activities delegate business rules, I/O, and transactions to application services or adapters. Functions supports shared application libraries or standalone capability-local handlers; use the scoped Functions instructions rather than ASP.NET startup recipes.
- **Design-time tooling** (no runtime presence): `*.CodeGen` generates the reference-data layer from `ref-data.yaml` and typed file integrations from `*-file.yaml`. Relational `*.Database` projects use DbEx with CoreEx.CodeGen for EF models and outbox/operations provisioning; Cosmos domains use a Cosmos DB provisioning console.
- **Sample flow**: Controllers → `WebApi` helpers → Application services (validate + `IUnitOfWork`) → Infrastructure repositories (EF/CoreEx.Cosmos + explicit mappers) → transactional outbox → relay publishes to Service Bus → subscribers consume.
- **Polyglot data**: Products uses PostgreSQL (`CoreEx.Database.Postgres` + `CoreEx.EntityFrameworkCore`); Shopping uses SQL Server (`CoreEx.Database.SqlServer` + `CoreEx.EntityFrameworkCore`); Customers uses Azure Cosmos DB (`CoreEx.Cosmos`; direct SDK access, no EF Core, and a `*.Database` provisioning console instead of DbEx migrations/schema). Layers above Infrastructure are database-agnostic.
- **Primary domains**: Products and Shopping complete; Customers (Cosmos DB) demonstrates typed CRUD + transactional outbox + a change-feed Relay host, but has no Subscribe host; Orders (SQL Server) demonstrates outbox-driven Durable Task orchestration via `CoreEx.DurableTask`. See `samples\README.md` for topology.
- **Aspire**: orchestrates all sample hosts in `samples\aspire\Contoso.Aspire\AppHost.cs` for local distributed development and E2E testing.

## Key Conventions That Matter in This Repo

### CoreEx-First Patterns
- Prefer CoreEx primitives before introducing external libraries that overlap with framework capabilities.
- For Service Bus in any host/layer, publish through `IEventPublisher` backed by `ServiceBusPublisher` or the configured outbox; receive through the CoreEx typed/dispatched subscriber pipeline. Preserve configured custom implementations, decorators and supported overrides. Direct publishing bypasses the outbox, not CoreEx; raw SDK sending/output bindings or handwritten receive pipelines require a concrete documented reason. Functions owns its native trigger and delegates to `subscriber.FunctionReceiveAsync`, never a competing listener. CloudEvents remain the default; native payloads do not require a separate pipeline.
- Prefer CoreEx exception types (`NotFoundException`, `ValidationException`, `BusinessException`, `ConcurrencyException`, etc.) and CoreEx `Result`/`Result<T>` flows over custom error wrappers.
- Do not introduce AutoMapper in any repository unless the repository maintainer explicitly requests it. Repositories and services use explicit mapping helpers/classes.

### Contracts and Source Generation
- Contracts are commonly declared as `[Contract] public partial class ...`.
- Mutable contracts often implement `IIdentifier<T>`, `IETag`, and `IChangeLog`.
- Use `[NonNullable]` for properties that are mandatory/required but declared nullable (`string?`, `int?`) for DTO flexibility, so OpenAPI reports them as non-nullable.
- Use `[ReadOnly(true)]` for server-managed fields and `[ReferenceData<T>]` for reference-data-backed code properties.
- Use `Optional<T>` only on explicit patch/input DTOs when omission must differ from supplied `null` or default values; validate with `.Unwrap()` and map only specified values into ordinary application/domain objects. Do not leak wrappers into response/event or persistence models.
- Canonical casing transformations belong in property setters when already established by the model (for example `Sku` uppercasing in `ProductBase`).
- Favor the existing source-generation approach; do not hand-write members that are meant to be generated.

### Dependency Injection and Layering
- Services and repositories commonly self-register with `[ScopedService<...>]`.
- Hosts use `AddDynamicServicesUsing<T1, T2, ...>()` to discover and register services instead of manually wiring every type.
- Keep interface/implementation layering intact:
  - application interfaces live in `Application\Interfaces\`, `Application\Repositories\`, `Application\Adapters\`, or `Application\Policies\`;
  - infrastructure implementations live in `Infrastructure\`.
- There are two distinct mapping layers — do not conflate them:
  - **Application-level** (`Application\Mapping\`): Domain aggregate → Contract, using `Mapper<TSource, TDest, TSelf>`; present only in domains with a Domain layer (e.g. Shopping).
  - **Infrastructure-level** (`Infrastructure\Mapping\`): Contract ↔ Persistence model, using `BiDirectionMapper<TFrom, TTo, TSelf>`; present in all domains.

### Application-Service Shape
- Application services follow a repeated pattern:
  1. guard/normalize inputs;
  2. validate with CoreEx validators;
  3. load current state where needed;
  4. when a local mutation and its event require atomicity, write both inside `_unitOfWork.TransactionAsync(...)`;
  5. add `EventData` to `_unitOfWork.Events` inside that same transactional scope. A database-free forwarding flow instead awaits the configured direct publisher and tolerates duplicates.
- Use exception-based flows for straightforward CRUD-style services.
- Use `Result<T>` pipelines for aggregate-oriented flows and multi-step orchestration, especially in Shopping.

### Adapters (Anti-Corruption Layer)
- When a domain needs to interact with another domain or external service, define an **adapter interface** in `Application\Adapters\`. The Application layer depends on this domain-idiomatic abstraction — never on the remote API's schema or transport directly.
- Infrastructure implements the adapter using a **typed HTTP client** (`Infrastructure\Clients\`) for the transport concern, keeping client and orchestration in separate focused classes.
- Register typed HTTP clients in `Program.cs` via `builder.AddTypedHttpClient<TClient>("ServiceName")` (or `builder.AddNamedHttpClient("ServiceName")`), which automatically wires base address configuration, `IdempotencyKeyHandler`, service discovery, and `Microsoft.Extensions.Http.Resilience` standard resilience handlers.
- Inside typed clients, use `client.Send(method, uri)` or `Get`/`Post`/`Put`/`Patch`/`Delete`, then `WithJson(value)` for JSON or `WithContent(content)` for explicit content. `HttpRequestBuilder` is single-use; exactly one body assignment is allowed. Fluent configuration (`WithQuery`, `WithPaging`, headers, `WithStatusResult`, `WithValidator`) precedes terminal execution with automatic response disposal (except raw-response terminals).
- Two adapter roles appear in Shopping:
  - **Synchronous adapter** (`IProductAdapter`) — real-time calls (e.g. inventory reservation at checkout); the HTTP client is called live inside the unit of work.
  - **Sync/replication adapter** (`IProductSyncAdapter`) — event-driven data replication; receives published domain events and maintains a local eventually-consistent copy in the domain's own store.
- Do not call `HttpClient` directly from services — always go through the adapter interface.

### Policies
- Policies (`Application\Policies\`) encapsulate **domain-level guard logic** that requires I/O — adapter or repository calls. A policy provides a named, independently testable home for rules that depend on external state and cannot be expressed in a validator alone (synchronous) or in the domain model (no async I/O). Policies return `Result` or `Result<T>` and can be called from any point in service orchestration where the condition needs to be verified.
- Use a policy when an invariant cannot be expressed in a validator alone (e.g. confirming a referenced entity exists before allowing a mutation).
- Policies return `Result` or `Result<T>` and compose naturally into `Result<T>` service pipelines via `.GoAsync()` / `.ThenAsAsync()`.

### Host Composition
Prefer Aspire client integrations for host-owned infrastructure clients, including Blob (`Aspire.Azure.Storage.Blobs` / `AddAzureBlobServiceClient`), Service Bus, databases and Redis. Retain CoreEx behavior above the registered clients and preserve intentional custom registrations. Client integrations need no AppHost; Functions binding settings still require explicit alignment with worker client configuration. See `coreex-host-setup.instructions.md`.

- `Program.cs` files follow a predictable CoreEx host shape:
  - `builder.AddHostSettings();`
  - `AddExecutionContext()`
  - `AddMvcWebApi()` and `AddHttpWebApi()`
  - host-specific SQL Server / Redis / Service Bus / outbox registrations
  - `PostConfigureAllHealthChecks()`
  - NSwag/OpenAPI registration
  - OpenTelemetry wiring
  - middleware order with `UseCoreExExceptionHandler()`, `UseExecutionContext()`, and host-specific additions such as `UseIdempotencyKey()` or `MapHostedServices()`.
- API hosts, subscriber hosts, and outbox relay hosts intentionally have different startup shapes. Do not collapse them into one generic startup unless the user explicitly asks for that refactor.
- Functions isolated-worker hosts use native triggers, `UseCoreExExecutionContext`, MVC WebApi for HTTP and explicit Service Bus settlement; no competing receiver or automatic health endpoint. Use `/coreex-functions` for capabilities/tests and `/coreex-scaffold` for an empty host/test pair. Executable reference examples live in `tests\CoreEx.Azure.Functions.TestApp`, invocation tests in `tests\CoreEx.Azure.Functions.Test.Unit` and runtime proofs under `tests\aspire\`.

### Controllers and HTTP
- Use CoreEx `WebApi` helpers (`PostAsync`, `PutAsync`, `PatchAsync`, `DeleteAsync`).
- PATCH: `application/merge-patch+json`.
- POST: use `[IdempotencyKey]`.
- OpenAPI/health endpoints standard in hosts.

### Data and Messaging
- Transactional outbox + Azure Service Bus are first-class messaging patterns across all domains.
- **Products** uses PostgreSQL; **Shopping** uses SQL Server. Do not assume SQL Server when working on Products.
- Shopping: synchronous HTTP inventory reservation + transactional outbox + async event publishing. Preserve this split.
- Both domains use `CoreEx.Caching.FusionCache` (hybrid in-process + Redis backplane cache) for reference data and ordinary caching. Redis-backed coordination and HTTP idempotency use `CoreEx.Redis`, separately from FusionCache; clear ordinary cache state via `Test.ClearFusionCacheAsync()` in test `[OneTimeSetUp]`.

### Testing
Consumer tests should cover application-owned rules, mappings, configuration and failure policies, with representative integration checks of framework wiring. Do not export the framework's exhaustive capability matrices or transport simulators into consumer solutions; use existing CoreEx.UnitTesting publisher expectations and Blob test fixtures. Framework changes in this repository still require focused regression tests of the behavior being changed.

- Framework: UnitTestEx + NUnit + AwesomeAssertions (the `AwesomeAssertions` NuGet package — not FluentAssertions).
- Sample: `WithGenericTester<EntryPoint>` (unit) or `WithApiTester<Program>` (API/Subscribe/Relay).
- Integration tests: per-class named seed files `Data\read-data.seed.yaml` / `Data\mutate-data.seed.yaml` (Products), or a single `Data\data.yaml` (Orders/Shopping), in Test.Common + `Resources\` JSON expectations.
- **Intra-domain dependencies are real; inter-domain dependencies are always mocked.** Own database, cache, and outbox are started and seeded in `[OneTimeSetUp]`. Cross-domain HTTP calls and direct broker publishes are replaced with `MockHttpClientFactory` / `UseExpectedAzureServiceBusPublisher()`.
- Outbox assertion helpers are database-specific: `UseExpectedPostgresOutboxPublisher()` for Products; `UseExpectedSqlServerOutboxPublisher()` for Shopping; `UseExpectedCosmosDbOutboxPublisher()` for Customers. Do not mix helpers across providers.
- Mock downstream HTTP calls; do not assume live APIs.
- **Outbox test-coverage split — don't re-flag as a gap without checking both places**: `tests\CoreEx.Database.SqlServer.Test.Unit` / `tests\CoreEx.Database.Postgres.Test.Unit` cover library-level logic only (parameter extensions, error-code mapping, `DatabaseRecord`/`DatabaseCommand` behavior) against a live database via DbEx migrations in the sibling `*.Test.Console` project — they do **not** exercise `SqlServerOutboxPublisher`/`SqlServerOutboxRelay` or `PostgresOutboxPublisher`/`PostgresOutboxRelay` end-to-end. That coverage lives in `samples\tests\Contoso.Products.Test.Relay` (Postgres) and `samples\tests\Contoso.Shopping.Test.Relay` (SQL Server): both spin up the real relay host and assert delivery on the Service Bus emulator. Customers exercises Cosmos outbox writes in `samples\tests\Contoso.Customers.Test.Api`, and real two-container forwarding, cleanup, first-start exclusion, and management in `samples\tests\Contoso.Customers.Test.Relay`. Aspire additionally covers the real Customers API-to-broker flow using an isolated observation subscription.

### House Rules
- In framework projects, keep one top-level type per file. When non-generic and generic types share a name, use separate files such as `CsvRecordRoute.cs` and `CsvRecordRouteT.cs` (`T2`, `T3`, etc. for higher generic arity). Private nested implementation types may remain with their owner; preserve established partial-type file layouts.
- Code comments end with a period/full stop.
- Use `///` XML documentation for types and members, including private nested types, methods, and properties; use `<inheritdoc/>` for implementations and overrides. Private fields and test fixtures/helpers retain their existing exemptions.
- Separate property declarations with one empty line before the next property's XML documentation, including in nested types. Empty lines must contain no whitespace.
- Do not hard-wrap prose in READMEs, AGENTS files, skills, instructions, or other Markdown documents for visual formatting. Keep each paragraph on one physical line; use editor soft wrapping, LF line endings, and line breaks only for Markdown structure or code blocks.
- Always use `.ConfigureAwait(false)` in service/repository code.
- `<Nullable>enable</Nullable>` and `<ImplicitUsings>enable</ImplicitUsings>` are set in `Directory.Build.props` — treat nullable warnings as errors, never suppress them with `!` without justification.
- Every project has a single `GlobalUsing.cs` at the project root. All `using` statements go there — never in individual source files, except startup-only imports in a host `Program.cs` that would otherwise cause project-wide resolution conflicts. The code generator (`*.CodeGen`) emits no `using` statements and depends on this.
- File-scoped namespace declarations only: `namespace Foo.Bar;` — never block-scoped.
- Single-line `if` bodies do not need braces: `if (x) return;`
- When a statement ends on a line that is more indented than the following new statement, separate them with one blank line. This includes multiline statements and braceless control-flow bodies; do not add a blank line before closing delimiters or continuation clauses such as `else`, `catch`, or `finally`.
- Use expression-bodied syntax (`=>`) when the entire method or property body is a single expression.
- Private instance fields are always prefixed with `_`.
- Files end with exactly one trailing newline — never extra blank lines after the last line of content (check the tail of every file you create or edit).

### Generated Code
Never create or edit `*.g.cs`, `*.g.sql`, or `*.g.pgsql` files directly. Each generator owns its outputs:

| File pattern | Generator | Change instead |
|---|---|---|
| `*.g.cs` (contracts, ref-data) | Roslyn source generator (`CoreEx.Generator`) | The `[Contract]`- or `[ReferenceData]`-decorated partial class |
| `*.g.cs` (ref-data layer — controller, service, repository, mapper) | `*.CodeGen` project (CoreEx.CodeGen + `ref-data.yaml`) | `ref-data.yaml` config or the Handlebars templates in `CoreEx.CodeGen/RefData/Templates/` |
| `*.g.sql`, `*.g.pgsql`, `*DbContext.g.cs`, `Persistence/*.g.cs` | `*.Database` project (DbEx) | DbEx YAML config or SQL migration scripts |

See [INSTRUCTION_AUTHORING.md](INSTRUCTION_AUTHORING.md#generated-code) for full generator ownership detail.

## Key Docs to Read Before Large Changes
- `README.md` — repo-level positioning and top-level commands.
- `samples\README.md` — runnable Contoso architecture and local setup.
- `docs\capabilities.md` — deeper CoreEx capability and pattern explanations.
- `docs\configuration.md` — every CoreEx configuration setting and default; keep it current when adding or changing a `CoreEx:*` setting.
- `samples\docs\layers.md` — full layer diagram, dependency rules, and design-time tooling overview.
- `samples\docs\patterns.md` — pattern catalog with links to layer-specific detail for every architectural, application, messaging, and testing pattern used in the samples.
- `samples\docs\<layer>.md` — detailed walkthrough for each layer: `contracts-layer.md`, `application-layer.md`, `domain-layer.md`, `infrastructure-layer.md`, `hosts-layer.md`, `testing.md`, `tooling.md`.
- `.github\instructions\*.instructions.md` — area-specific rules auto-injected when editing matching files (`Program.cs`, contracts, application services, repositories, validators, subscribers, tests).

## Agent Customizations (Prompts, Skills, and Templates)

The following prompts, skills, and templates are available. Type `/` in chat to invoke prompts and skills; use
`dotnet new` in a terminal for templates. For the full catalog and the skills-vs-prompts-vs-instructions distinction,
see [coreex-ai-workflows.md](./coreex-ai-workflows.md).

| Command | Type | When to use |
|---------|------|-------------|
| `CoreEx.Template` | Template pack | Deterministic `dotnet new` scaffolding. Pin the version — `dotnet new install CoreEx.Template::<version>` — then `dotnet new coreex` (business layers), `coreex-database` / `coreex-codegen` (tools; with a local provider and reference data, the generated `Test.Unit` needs Database), `coreex-api` / `coreex-relay` / `coreex-subscribe` (hosts), `coreex-domain` (optional DDD layer), `coreex-aspire` (optional local-orchestration AppHost), or `coreex-ai` (AI workflow assets). Validate any change to `src/CoreEx.Template/content/**` with [`tools/validate-template-pack.ps1`](../tools/validate-template-pack.ps1) — see "Build, Test, and Run" above. |
| `coreex-solution` / `coreex-codegen` / `coreex-database` | Templates | Repository/Test.Common baseline without business layers, independent File/reference-data generation, or provider-specific migration/container provisioning. Standalone Functions follows effective CPM independently of `shared-core`; the scaffold workflow wires test-to-common references explicitly and stages existing-project retrofits instead of regenerating hosts. |
| `CoreEx Expert` | Agent | Architecture guidance, pattern recommendations, and design review. Invoke via `/coreex-expert` (or `@coreex-expert`). |
| `/coreex-bootstrap` | Skill-backed prompt | Initialize root guidance in a blank repository after `coreex-ai`, then chain to `/coreex-scaffold`. |
| `/coreex-scaffold` | Skill-backed prompt | Guided greenfield solution scaffolding (chooses the smallest safe shape, runs the `dotnet new coreex*` commands). |
| `/coreex-docs-sync` | Skill | Refresh the whole AI asset bundle (instructions, skills, prompts, the `coreex-expert` agent, and the `.github/docs/coreex/` doc cache) to a new pinned CoreEx version after a version bump. |
| `/coreex-<capability>` | Skills (L1) + matching prompts | Add or modify one building block: `coreex-contract`, `coreex-refdata`, `coreex-db-migration`, `coreex-repository`, `coreex-adapter`, `coreex-app-service`, `coreex-validator`, `coreex-policy`, `coreex-aggregate`, `coreex-api`, `coreex-graphql`, `coreex-subscriber`, `coreex-aspire`, and `coreex-test-api` / `coreex-test-subscribe` / `coreex-test-relay`. |
| `/coreex-orchestration` | Skill (L1) + matching prompt | Implement or change a Durable Task workflow and its in-memory tests; add the worker through `coreex-orchestrator`. |
| `/coreex-*-e2e` | Skills (L2) + matching prompts | Complete new slices: `coreex-api-e2e`, `coreex-subscriber-e2e`, `coreex-command-publish-e2e`, `coreex-command-subscribe-e2e`, and `coreex-orchestration-e2e`. |
| `/coreex-review` | Skill + prompt | Read-only conformance review of completed work (missing artefacts, required test coverage, convention breaches, build/test evidence); best run in a fresh session or as a PR reviewer. Findings route to the owning skills. |
| `/coreex-functions` | Skill + prompt | Native HTTP/Service Bus/Blob/Timer capabilities and UnitTestEx tests in existing Functions apps. Scaffold the empty host/test pair with `dotnet new coreex-functions`; use `--shared-core false` for standalone integration. |
| `/coreex-file` | Skill + prompt | CSV, JSON document and nested JSONL definitions, generated processors, scoped handlers, streamed reports and immutable source adapters. |
| `/acquire-codebase-knowledge`, `/aspire` | Repository-only skills | Repo onboarding documentation; local Aspire orchestration. Not shipped by `coreex-ai`. |

## Guidance for Authoring Instructions and Skills

When creating or maintaining Copilot instruction files and skills:

- **Instruction files** (`.instructions.md`) — see [INSTRUCTION_AUTHORING.md](./INSTRUCTION_AUTHORING.md) for standards on YAML frontmatter, section order, and content rules.
- **Skill files** (`SKILL.md`) — see [SKILL_AUTHORING.md](./SKILL_AUTHORING.md) for the directory structure pattern (`references/`, `assets/`), lean main file rules (<300 lines), and cross-referencing guidelines.

Both documents define durable patterns for creating guidance that is discoverable, maintainable, and context-efficient.
