<br/>

![Logo](./images/Logo256x256.png "CoreEx")

**A .NET framework, re-imagined as an AI-augmented foundation for enterprise back-end services.**

[![CI](https://github.com/Avanade/CoreEx/actions/workflows/CI.yml/badge.svg)](https://github.com/Avanade/CoreEx/actions/workflows/CI.yml) [![NuGet version](https://img.shields.io/nuget/vpre/CoreEx)](https://www.nuget.org/packages/CoreEx/absoluteLatest) [![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](./LICENCE)

## Introduction

_CoreEx_ helps teams build enterprise-grade back-end services faster — without giving up architecture, consistency, or governance.

Built-in AI support already knows _CoreEx_ patterns, conventions, and architecture — powering purpose-built skills and an expert agent that guide delivery toward production-grade, best-practice outcomes, consistently, every time.

_CoreEx_ also addresses the recurring concerns that .NET leaves to each team to solve independently: shaping business rule failures into consistent HTTP responses, publishing and subscribing to domain events and commands, implementing reference data with caching and validity, enforcing validation with structured error messages, and wiring data access across ADO.NET, Entity Framework Core, and Azure Cosmos DB with a shared unit-of-work model.

The solution is composed of focused, independently consumable packages — `CoreEx` provides the shared runtime primitives, and each additional package (`CoreEx.AspNetCore`, `CoreEx.Events`, `CoreEx.Database`, `CoreEx.Validation`, etc.) adds a specific capability layer. Teams adopt only what they need.

## Overview Video

The following 3-minute video provides an overview of _CoreEx_ — the motivation behind it, its architectural patterns, built-in AI support, and how to get started.

https://github.com/user-attachments/assets/7638294d-9e3c-474a-8e75-7d06cb41eb34

## Table of Contents

The remainder of this README is organized into the following sections.

- [Motivation](#motivation)
- [Better Together](#better-together)
- [Design Principles](#design-principles)
- [Key Capabilities](#key-capabilities)
- [Patterns in Practice](#patterns-in-practice)
- [Build and Package Status](#build-and-package-status)
- [Getting Started](#getting-started)
- [Samples](#samples)
- [AI](#ai)
- [License](#license)
- [Contributing](#contributing)
- [Security](#security)
- [Who is Avanade?](#who-is-avanade)

## Motivation

_CoreEx_ is intended to be the foundational library for any business-service implementation — the motivation for adopting it comes down to four things:

- **Value** — focus on business-value delivery; stop re-inventing the same foundational plumbing every time.
- **Velocity** — reduce delivery time by pairing the framework with agentic AI that builds it for you.
- **Consistency** — every service looks, builds, and behaves the same way, no matter who is on the team.
- **Confidence** — improve quality and reduce delivery risk by leaning on capabilities that are proven and tested.

## Better Together

The greatest developer velocity gains come not from any single capability, but from the intersection of all three:

<img src="./images/BetterTogetherVenn.png" alt="Better Together — Framework, Code-gen, and Gen AI / Copilot" width="600" />

- **Framework** _(**CoreEx**, UnitTestEx, DbEx)_ — encapsulates proven patterns and complexity into tested, shared components. Every team inherits a consistent, production-hardened baseline rather than rebuilding infrastructure from scratch, maximising reuse and freeing engineers to focus on differentiated business logic.
- **Code-generation** _(CoreEx.Generator, CoreEx.CodeGen, DbEx / OnRamp)_ — automates the translation of intent into implementation. Roslyn source generation, dev-time scaffolding, and database/entity layer generation combine to produce repetitive layers predictably and consistently every time — deterministic by design — eliminating manual error and accelerating the path from design to working code.
- **Gen AI / Copilot** — accelerates the development of the unique business value that only your organisation can deliver. AI assistance — probabilistic and context-aware — augments engineers during coding, testing, and review, compressing the feedback loop between idea and production-ready solution.

Where all three converge, the compound effect is multiplicative: the framework constrains the solution space so AI suggestions land in the right patterns; code-generation handles the deterministic heavy lifting so AI can focus on novel logic; and AI in turn accelerates how quickly teams adopt, extend, and validate both.

## Design Principles

The following principles shape how _CoreEx_ approaches the problem space:

- **Standardize** the scenarios .NET leaves open — there is no built-in standard for mapping a `NotFoundException` to HTTP 404, expressing a concurrency conflict as a `ProblemDetails` response, or publishing a domain event transactionally alongside a database commit. _CoreEx_ provides consistent, opinionated implementations of these patterns so every service in an organization behaves the same way.
- **Simplify** development by eliminating the boilerplate that accumulates around every API endpoint and data operation — execution context scoping, idempotency key handling, paged query translation, outbox relay, ETag management, change-log stamping — freeing teams to focus on business logic rather than infrastructure ceremony.
- **Codify** established enterprise architectural patterns — DDD aggregates and value objects, layered/hexagonal architecture, CQRS-style read/write separation, the transactional outbox, and Railway-Oriented Programming — as first-class, reusable building blocks instead of bespoke, per-team reinventions.
- **Enable flexibility** through opt-in modularity and composability — each package is an independent add-on, _CoreEx_ does not mandate an architectural style, and its abstractions (`IMapper`, `IUnitOfWork`, `IHybridCache`, `IEventPublisher`) are designed to be replaced or extended without disrupting the rest of the solution.

## Key Capabilities

Here is a high-level overview of some of the key capabilities provided by _CoreEx_:

**Core runtime**
- 🎯 **Semantic Exceptions** — Typed exception hierarchy (`NotFoundException`, `ValidationException`, `BusinessException`, `ConcurrencyException`, and more) with automatic HTTP status-code mapping and `ProblemDetails` serialization.
- 🔐 **Execution Context** — Thread-bound (async-local) request context carrying user identity, tenant, and timestamp; ASP.NET Core middleware integrates it directly into the request pipeline.
- 🔒 **Coordination & Idempotency** — In-memory coordination for single-process use, renewable synchronization leases, and Redis-backed atomic coordination and retained idempotency outcomes.
- 📦 **Entity & DDD Patterns** — Composable entity interfaces for identifiers (`IIdentifier<T>`), ETags (`IETag`), change logs (`IChangeLog`), composite keys, change tracking, aggregate roots with integration-event support, and persistence-state mutation guards.
- 🚂 **Railway-Oriented Programming** — `Result` and `Result<T>` monadic types for composable, exception-free error flows with full `async`/`await` support and short-circuit chaining.
- 💉 **Dependency Injection** — `[ScopedService]`, `[TransientService]`, and `[SingletonService]` attributes with `AddDynamicServicesUsing<T>` for convention-based registration without manual wiring.
- 🗺️ **Mapping & Conversion** — Bi-directional `IMapper<TSource, TDestination>` contracts, `ValueConverter<TSource, TDestination>` for EF Core and custom property mapping, and extension-based mapper helpers.
- 🔄 **JSON Extensions** — Merge-patch (`application/merge-patch+json`) support, property-include/exclude filtering, custom `JsonConverter` types, and `JsonSerializer` configuration helpers.

**Web / API**
- 🌐 **ASP.NET Core Integration** — `WebApi` execution helpers for MVC and Minimal API, `ExecutionContext` scoping middleware, idempotency key handling (`[IdempotencyKey]`), and exception-to-`ProblemDetails` translation with consistent error response shaping.
- 📋 **OpenAPI / NSwag** — `IOperationProcessor` that reads CoreEx MVC attributes (`[Paging]`, `[Query]`, `[Accepts]`, `[IdempotencyKey]`, `[ProducesNotFoundProblem]`) and injects the corresponding parameters, request bodies, and response entries into the generated OpenAPI specification; `[NonNullable]` describes mandatory nullable DTO properties correctly.
- **Typed HTTP Clients** — Fluent response validation and cached-result helpers for domain adapters calling other services.
- **GraphQL-lite** — An opt-in query bridge over existing `QueryArgsConfig` and paging, with JSON field projection rather than a separate resolver/filter implementation.

**Data**
- ✅ **Validation Framework** — Fluent, property-centric validator with composable rules, conditional clauses, async predicates, `RuleSet` grouping, base-validator include, FluentValidation interop bridge, and deep `ValidationException` / `ProblemDetails` integration.
- 📊 **Data Access & OData-style Querying** — `QueryArgsConfig`, `QueryFilterParser`, and `QueryOrderByParser` for safe, explicitly-configured `$filter` and `$orderby` LINQ translation; query arguments, paging, partitioning, logical deletion, and `IUnitOfWork` transactional orchestration.
- 🗄️ **Database & ORM** — `IDatabase` / `DatabaseCommand` ADO.NET abstraction with multi-result-set support, transactional outbox relay infrastructure, SQL Server and PostgreSQL implementations with OpenTelemetry metrics, and an Entity Framework Core integration layer with typed CRUD operations and `ValueConverter` bridges.
- **Azure Cosmos DB** — Typed CRUD/query access with ETags, multi-tenancy, logical deletion, scoped snapshot tracking, a transactional-batch outbox, and change-feed relaying with backlog replay on fresh leases.
- 📚 **Reference Data** — Typed `ReferenceData<TSelf>` / `ReferenceData<TId, TSelf>` base classes, thread-safe collections, hybrid caching and date validity; opt-in generated mutation APIs backed by EF Core or Cosmos, with validation and post-commit cache invalidation.
- ⚡ **Hybrid Caching** — `IHybridCache` abstraction with `FusionHybridCache` (ZiggyCreatures FusionCache) as the recommended implementation, providing L1/L2 hybrid storage and backplane-based cache invalidation.

**Messaging**
- 📨 **Event Publishing & Subscribing** — `EventData` ↔ CloudEvents formatting, a two-phase queue-then-publish pipeline, and configurable subscriber dispatch with per-subscriber structured error handling and dead-letter support.
- 🚌 **Azure Service Bus** — `ServiceBusPublisher` implementing `IEventPublisher`, named routing of commands to per-domain queues while events stay on a shared topic, keyed receivers, resiliency, OpenTelemetry metrics, and independently configurable per-destination session policies.
- **Partitioning Boundaries** — Shared partition sizing across relational outbox writers and relays, deterministic keyless routing, and separate Service Bus session grouping; consumer concurrency and broker partitions are distinct concerns.

**Tooling**
- **File Processing** — `CoreEx.IO` handles flat, routed and hierarchical CSV, streaming JSON documents and nested JSONL with shared validation, diagnostics and scoped execution. JSON documents support root or selected arrays and single root objects; JSONL supports optional metadata routes. `ValidateThenExecute` waits for whole-file acceptance; `ValidateAndExecute` deliberately permits partial writes. File CodeGen generates typed integrations from `*-file.yaml`; the host owns immutable replay and durable business idempotency.
- 🏗️ **Reference Data Code Generation** — Development-time `CoreEx.CodeGen` tooling that scaffolds contracts, read providers/controllers, repositories and mappers, plus opt-in mutation services/controllers, from a single schema-validated `ref-data.yaml` configuration file.
- **Provisioning & Scaffolding** — Composable `CoreEx.Template` solution/host/AI templates, relational database lifecycle tooling, and a Cosmos provisioning console for declared containers and seed data.
- 🧪 **Testing Toolkit** — `CoreEx.UnitTesting` provides fluent expectations, event/outbox assertions (SQL Server, PostgreSQL, Cosmos, Azure Service Bus), JSON/YAML seeds, and Aspire E2E lifecycle helpers with real cross-domain hosts and a WireMock host for third-party HTTP.

## Patterns in Practice

The capabilities above come to life in the [Contoso reference samples](./samples/README.md), which implement a fully working multi-domain service topology. The samples are the primary demonstration of _why_ CoreEx exists — they show how the packages compose into a coherent, production-shaped architecture.

The [Pattern Catalog](./samples/docs/patterns.md) is the best entry point: it indexes every architectural and design pattern demonstrated across the samples, grouped by concern, each linked to the layer documentation that shows it in code.

| Group | Patterns demonstrated |
|---|---|
| 🏛️ **Architecture** | Domain microservices, event-driven architecture (async-primary, sync-selective), hexagonal architecture, eventual consistency |
| 🌐 **API** | Thin-controller HTTP endpoints, idempotency keys |
| ⚙️ **Application** | CQRS, service orchestration, unit of work, composable validators, reusable policies |
| 📋 **Contracts** | Technology-agnostic DTOs shared across API and messaging, first-class reference data |
| 🏛️ **DDD** | Aggregates, entities, value objects with enforced invariants |
| 🗄️ **Infrastructure** | Repository abstraction, explicit mappers, persistence models, anti-corruption adapters, typed HTTP clients |
| 📨 **Messaging** | CloudEvent publishing, transactional outbox, outbox relay, event-driven replication, subscriber dispatch |
| 🛠️ **Tooling** | Schema-driven code generation, database lifecycle management via migration scripts |
| 🧪 **Testing** | Intra-domain host tests against real infrastructure, inter-domain mocking, unit tests, local Aspire orchestration for E2E validation |

→ **[View the full pattern catalog](./samples/docs/patterns.md)**

## Build and Package Status

**Contributor SDK:** Install the .NET 11 SDK to build and publish all supported target frameworks. There is no repository SDK pin; run `dotnet --version` from the repository root to check the selected SDK. Publishing defaults to all supported target frameworks in Release; use `.\nuget-publish.ps1 -Tfm 10 -configuration Debug` for reduced local packages (see [local build guidance](./CONTRIBUTING.md#local-builds-and-visual-studio) for feed isolation and independent project targets).

The build status is [![CI](https://github.com/Avanade/CoreEx/actions/workflows/CI.yml/badge.svg)](https://github.com/Avanade/CoreEx/actions/workflows/CI.yml) with the NuGet package status as follows, including links to the underlying source code and documentation:

Project/Package | Description | Source
-|-|-
`CoreEx`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx)](https://www.nuget.org/packages/CoreEx/absoluteLatest) | The foundational `CoreEx` package providing the core runtime primitives, patterns, and abstractions used across all other CoreEx libraries and consuming services. | [Link](./src/CoreEx)
`CoreEx.IO`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.IO)](https://www.nuget.org/packages/CoreEx.IO/absoluteLatest) | CSV, streaming JSON documents and nested JSONL with typed validation and metadata, streamed diagnostics, immutable replay and scoped execution. | [Link](./src/CoreEx.IO)
`CoreEx.AspNetCore`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.AspNetCore)](https://www.nuget.org/packages/CoreEx.AspNetCore/absoluteLatest) | Provides the ASP.NET Core integration layer for CoreEx: the `WebApi` execution helper (MVC and Minimal API variants), middleware for `ExecutionContext` scoping and exception-to-ProblemDetails translation, idempotency key handling, health check configuration, and OpenAPI/NSwag extensions. | [Link](./src/CoreEx.AspNetCore)
`CoreEx.AspNetCore.NSwag`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.AspNetCore.NSwag)](https://www.nuget.org/packages/CoreEx.AspNetCore.NSwag/absoluteLatest) | Provides the NSwag `IOperationProcessor` integration that reads CoreEx MVC attributes (`[Paging]`, `[Query]`, `[Accepts]`, `[IdempotencyKey]`, `[ProducesNotFoundProblem]`) and injects the corresponding parameters, request bodies, and response entries into the generated OpenAPI specification. | [Link](./src/CoreEx.AspNetCore.NSwag)
`CoreEx.Azure.Messaging.ServiceBus`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Azure.Messaging.ServiceBus)](https://www.nuget.org/packages/CoreEx.Azure.Messaging.ServiceBus/absoluteLatest) | Provides Azure Service Bus integration for CoreEx: a `ServiceBusPublisher` implementing `IEventPublisher`, subscriber bases wired to `EventSubscriberBase`, and receiver hosts with built-in resiliency, metrics, and session support. | [Link](./src/CoreEx.Azure.Messaging.ServiceBus)
`CoreEx.Azure.Functions`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Azure.Functions)](https://www.nuget.org/packages/CoreEx.Azure.Functions/absoluteLatest) | Azure Functions isolated-worker invocation context, MVC WebApi/idempotency and explicit native Service Bus settlement. Native bindings retain delivery/retry ownership; shared business libraries or standalone integration handlers are supported. | [Link](./src/CoreEx.Azure.Functions)
`CoreEx.Azure.Storage.Blobs`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Azure.Storage.Blobs)](https://www.nuget.org/packages/CoreEx.Azure.Storage.Blobs/absoluteLatest) | Host-neutral ETag-pinned input streams and create-only streamed JSONL/CSV attempt reports. | [Link](./src/CoreEx.Azure.Storage.Blobs)
`CoreEx.Caching.FusionCache`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Caching.FusionCache)](https://www.nuget.org/packages/CoreEx.Caching.FusionCache/absoluteLatest) | Provides a `FusionHybridCache` implementation of `IHybridCache` backed by the ZiggyCreatures FusionCache library, bridging CoreEx caching contracts to FusionCache's L1/L2 hybrid and backplane capabilities. | [Link](./src/CoreEx.Caching.FusionCache)
`CoreEx.Cosmos`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Cosmos)](https://www.nuget.org/packages/CoreEx.Cosmos/absoluteLatest) | Provides the core Azure Cosmos DB access layer: `ICosmosDb`/`CosmosDb` as the CoreEx-Cosmos bridge, `CosmosDbContainer<TModel>` and `CosmosDbMappedContainer<TValue, TModel, TMapper>` for typed CRUD + query operations with ETag/concurrency, multi-tenancy, logical-delete, and type-discriminator support, a `TransactionalBatch`-based transactional outbox (`CosmosDbUnitOfWork`), and a Change Feed Processor-based outbox relay. | [Link](./src/CoreEx.Cosmos)
`CoreEx.Data`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Data)](https://www.nuget.org/packages/CoreEx.Data/absoluteLatest) | Provides the `IUnitOfWork` transactional orchestration contract, `DataResult` mutation outcome types, data model base classes, and the `QueryArgsConfig` / `QueryFilterParser` / `QueryOrderByParser` pipeline for safe, explicitly-configured OData-style `$filter` and `$orderby` LINQ query translation. | [Link](./src/CoreEx.Data)
`CoreEx.Data.GraphQL`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Data.GraphQL)](https://www.nuget.org/packages/CoreEx.Data.GraphQL/absoluteLatest) | Provides a transport-agnostic "GraphQL-lite" bridge (`IGraphQLEngine`) over the existing `CoreEx.Data` querying pipeline: a single registered root field maps a GraphQL selection set to `QueryArgs`/`PagingArgs` and `JsonFilter` field projection, reusing each entity's existing `QueryArgsConfig` — no new per-entity resolver code required. | [Link](./src/CoreEx.Data.GraphQL)
`CoreEx.Database`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Database)](https://www.nuget.org/packages/CoreEx.Database/absoluteLatest) | Provides the `IDatabase` / `Database` ADO.NET abstraction, `DatabaseCommand` fluent query builder, `DatabaseRecord` row reader, multi-result-set support, convention-based column mapping, database wildcard translation, typed mapper contracts, and the transactional outbox relay infrastructure for publishing events from a relational database. | [Link](./src/CoreEx.Database)
`CoreEx.Database.Postgres`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Database.Postgres)](https://www.nuget.org/packages/CoreEx.Database.Postgres/absoluteLatest) | Provides the PostgreSQL (Npgsql) implementation of `IDatabase`: `PostgresDatabase`, `PostgresUnitOfWork`, outbox relay, Postgres-specific parameter extensions, and OpenTelemetry metrics for outbox operations. | [Link](./src/CoreEx.Database.Postgres)
`CoreEx.Database.SqlServer`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Database.SqlServer)](https://www.nuget.org/packages/CoreEx.Database.SqlServer/absoluteLatest) | Provides the SQL Server (`Microsoft.Data.SqlClient`) implementation of `IDatabase`: `SqlServerDatabase`, `SqlServerUnitOfWork`, session-context stamping, outbox relay, SQL Server-specific parameter extensions, and OpenTelemetry metrics for outbox operations. | [Link](./src/CoreEx.Database.SqlServer)
`CoreEx.DomainDriven`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.DomainDriven)](https://www.nuget.org/packages/CoreEx.DomainDriven/absoluteLatest) | Provides the foundational Domain-Driven Design (DDD) building blocks for CoreEx: typed entities, aggregate roots with integration-event support, persistence-state tracking, and mutation-guard helpers. | [Link](./src/CoreEx.DomainDriven)
`CoreEx.DurableTask`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.DurableTask)](https://www.nuget.org/packages/CoreEx.DurableTask/absoluteLatest) | Provides Durable Task SDK integration: `DurableContext` execution-context propagation into activities, orchestrator/activity base classes, idempotent `StartIfAbsentAsync` starts, and command-reply waits with `DurableReplySubscriber`. | [Link](./src/CoreEx.DurableTask)
`CoreEx.EntityFrameworkCore`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.EntityFrameworkCore)](https://www.nuget.org/packages/CoreEx.EntityFrameworkCore/absoluteLatest) | Provides the Entity Framework Core integration layer: `EfDb<TDbContext>` as the CoreEx-EF bridge, `EfDbModel<TModel>` and `EfDbMappedModel<TValue, TModel, TMapper>` for typed CRUD + query operations, `EfDbExtensions` for paged `IQueryable<T>` mapping helpers, `EfDbInvoker` for OpenTelemetry tracing, and EF `ValueConverter` bridges for CoreEx converter types. | [Link](./src/CoreEx.EntityFrameworkCore)
`CoreEx.Events`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Events)](https://www.nuget.org/packages/CoreEx.Events/absoluteLatest) | Provides the CoreEx event publishing and subscribing infrastructure: `EventData` ↔ CloudEvents formatting, a two-phase queue-then-publish pipeline, and configurable subscriber dispatch with structured error handling. | [Link](./src/CoreEx.Events)
`CoreEx.Redis`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Redis)](https://www.nuget.org/packages/CoreEx.Redis/absoluteLatest) | Provides Redis-backed atomic coordination leases and retained idempotency outcomes. | [Link](./src/CoreEx.Redis)
`CoreEx.RefData`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.RefData)](https://www.nuget.org/packages/CoreEx.RefData/absoluteLatest) | Provides the CoreEx reference data framework: typed base classes for reference data items and collections, a hybrid-cache-backed orchestrator, contextual date-validity checking, and a code-serialization collection. | [Link](./src/CoreEx.RefData)
`CoreEx.Validation`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.Validation)](https://www.nuget.org/packages/CoreEx.Validation/absoluteLatest) | Provides a fluent, property-centric validation framework for .NET classes: composable rules, conditional clauses, strongly-typed error messages, and deep integration with the CoreEx execution and exception model. | [Link](./src/CoreEx.Validation)
-- | -- | --
`CoreEx.CodeGen`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.CodeGen)](https://www.nuget.org/packages/CoreEx.CodeGen/absoluteLatest) | Development-time generation for reference data and typed CSV, JSON and JSONL ingestion; extends DbEx with EF model templates and relational outbox and operations provisioning. | [Link](./src/CoreEx.CodeGen)
`CoreEx.UnitTesting`<br/><sub>&nbsp;</sub><br/>[![NuGet version](https://img.shields.io/nuget/vpre/CoreEx.UnitTesting)](https://www.nuget.org/packages/CoreEx.UnitTesting/absoluteLatest) | Provides the complete CoreEx unit- and integration-testing toolkit: fluent expectations, event-capture assertions, JSON seed-data loading, and convenience extensions that bridge UnitTestEx with every major CoreEx subsystem. | [Link](./src/CoreEx.UnitTesting)


The included [change log](CHANGELOG.md) details all key changes per published version.

## Getting Started

**Requirements**: CoreEx targets .NET 10 and 11 (`net10.0`, `net11.0`). Infrastructure dependencies — SQL Server or PostgreSQL, Azure Service Bus, Redis — are opt-in per package; take only what the packages you use require.

→ **[Getting Started Guide](./docs/getting-started.md)** — install the template pack, scaffold a new solution, start local infrastructure, add API/Relay/Subscribe hosts, and run your first build.

→ **[Functions and File Processing Guide](./docs/getting-started-functions.md)** — build a Blob-to-Service-Bus integration with a mocked HTTP backend.

→ **[Messaging Guide](./docs/messaging.md)** — events vs commands, the transactional outbox, settlement, duplicates, automatic and deferred command replies, tracked operations, and orchestration guidance.

→ **[Durable Workflow Orchestration](./docs/orchestration.md)** — use the Durable Task SDK with CoreEx for idempotent starts, command-reply waits, and the Orders fulfilment saga.

## Samples

The [Contoso reference samples](./samples/README.md) show Products, Shopping, Customers, and Orders working together. Shopping reserves stock at checkout; Orders coordinates payment and warehouse fulfilment in a dedicated `*.Orchestrator` host. Customers demonstrates Cosmos DB persistence and its change-feed outbox relay.

| Resource | Description |
|---|---|
| [samples/README.md](./samples/README.md) | Runnable topology, prerequisites, infrastructure setup, and getting-started commands |
| [Pattern Catalog](./samples/docs/patterns.md) | Every architectural and design pattern demonstrated, grouped by concern with links to layer docs |
| [Layer Guide](./samples/docs/layers.md) | Business and host layer overview with the full dependency diagram |
| [Tooling Guide](./samples/docs/tooling.md) | Code generation and database lifecycle tooling |
| [Testing Guide](./samples/docs/testing.md) | Unit, intra-domain, inter-domain, and E2E testing strategy |
| [Aspire & E2E Guide](./samples/docs/aspire.md) | Local orchestration and cross-domain end-to-end validation |
| [Configuration Reference](./docs/configuration.md) | Every CoreEx configuration setting with its default, including the secure-by-default endpoint rules |

## AI

> **AI agents:** see [AGENTS.md](./AGENTS.md) for a structured CoreEx summary and the consumer cold-start installation steps.

The repository includes an AI workflow set in [`.github/`](./.github/) that gives GitHub Copilot and Claude Code authoritative knowledge of CoreEx patterns, conventions, and architecture — no need to explain CoreEx to the tool each time. Install the consumer bundle with `dotnet new coreex-ai` from a `CoreEx.Template::<version>` release matching the project's CoreEx packages; instructions, skills, commands, agent, and cached docs stay on one version.

**Agent** — `coreex-expert` provides architecture guidance, pattern recommendations, and design reviews aligned to the sample implementations. See the [agent README](./.github/agents/README.md) for the resolution flowchart and local doc cache design.

**Getting started** — type `/` in chat to invoke skills and prompts. Use `dotnet new` in a terminal for deterministic scaffolding.

| Command | What it does | Claude Code | GitHub Copilot Chat |
|---------|-------------|-------------|---------------------|
| [Expert guidance](./.github/agents/README.md) | Architecture, pattern, and design advice | `@coreex-expert` | Agent mode → **CoreEx Expert** |
| [CoreEx.Template](./src/CoreEx.Template/README.md) | Composable business-layer or repository-only scaffolds, deployable hosts, and Database and CodeGen tools | `dotnet new install CoreEx.Template::<version>` then the selected `coreex*` templates | Run the same `dotnet new` commands in the terminal |
| [`coreex-ai`](./src/CoreEx.Template/README.md#template-1----coreex-ai-ai-workflow-assets) | Installs this AI workflow set — agents, skills, prompts, instructions — into any repository | `dotnet new coreex-ai` | Run the same `dotnet new` command in the terminal |

**Skills — the AI-augmented building blocks** — per-capability (L1) skills guide changes to a single building block, and end-to-end (L2) skills guide a complete vertical slice. Invoke them as `/coreex-<name>` in Claude Code or via the matching `prompts/coreex-<name>.prompt.md` in Copilot.

| Group | Skill | What it does |
|---|---|---|
| **End-to-end (L2)** | `coreex-api-e2e` | New entity + full CRUD API — contract, migration, repository, validator, service, endpoint, and tests — in one guided workflow |
| | `coreex-subscriber-e2e` | New event subscriber (data-sync or business-process) — contract, handler, service, and tests — in one guided workflow |
| | `coreex-command-publish-e2e` | Send a **command** to another domain — adapter, outbox/direct call site, queue routing, Service Bus topology, API + Relay tests, and Aspire E2E |
| | `coreex-command-subscribe-e2e` | Handle a **command** addressed to this domain — contract, subscriber, dedicated command-queue receiver, topology, Subscribe tests, and Aspire E2E |
| | `coreex-orchestration-e2e` | Create a **durable process** — start boundary, worker workflow and activities, optional command/reply hand-offs, and boundary tests |
| | | |
| Contracts | `coreex-contract` | Hand-authored DTO/entity contracts — root, subordinate, or extending an existing one |
| | `coreex-refdata` | Reference data types — new entity, extra properties, seed rows, wiring into contracts |
| Domain | `coreex-aggregate` | DDD aggregates, entities, and value objects with enforced invariants |
| Application | `coreex-app-service` | Application-layer services — CRUD, CQRS reads, adapters, policies |
| | `coreex-validator` | Fluent validators with declarative rules and async predicates |
| | `coreex-policy` | Application-layer policies enforcing I/O-dependent business guards |
| Infrastructure | `coreex-repository` | Infrastructure-layer repositories — CRUD, custom queries, bi-directional mappers |
| | `coreex-adapter` | Anti-corruption-layer adapters and typed HTTP clients for cross-domain or external calls |
| | `coreex-db-migration` | Relational tables/schema or Cosmos container provisioning changes for a domain |
| Hosts | `coreex-api` | API controllers or Minimal API endpoints — CRUD and business actions |
| | `coreex-graphql` | GraphQL-lite query bridge (`CoreEx.Data.GraphQL`) on an API host |
| | `coreex-functions` | Native HTTP/Service Bus/Blob/Timer capabilities and UnitTestEx tests in shared-core or standalone Functions apps |
| | `coreex-file` | Typed CSV, JSON document and nested JSONL definitions, generated processors, scoped handlers and immutable source adapters |
| | `coreex-subscriber` | Event/command subscribers in a Subscribe host |
| | `coreex-orchestration` | Replay-safe Durable Task workflows, retry-safe activities, and in-memory workflow tests |
| Testing | `coreex-test-api` | Integration tests for an API host |
| | `coreex-test-subscribe` | Integration tests for a Subscribe host |
| | `coreex-test-relay` | Integration tests for an Outbox Relay host |
| | `coreex-aspire` | Aspire AppHost wiring, service-bus topology, MockHost stubs for third-party HTTP, and `Test.Aspire` E2E tests |
| **Review** | `coreex-review` | Read-only conformance review of completed work — missing artefacts, required test coverage, convention breaches and build/test evidence — with each finding routed to its owning skill |

See the [full skill catalog](./.github/coreex-ai-workflows.md#prompts-skills-and-templates) for full detail on each.

**Bootstrap and maintenance** — [`/coreex-bootstrap`](./.github/skills/coreex-bootstrap/SKILL.md) initializes a blank repository's root guidance and chains to [`/coreex-scaffold`](./.github/skills/coreex-scaffold/README.md) for solution scaffolding. [`/coreex-docs-sync`](./.github/skills/coreex-docs-sync/README.md) refreshes the entire version-pinned AI bundle, not just the docs cache. Together with the twenty-four L1/L2 workflows and `coreex-review`, these are **28 shipped CoreEx skills**.

**Framework-repository-only skills** — [`/acquire-codebase-knowledge`](./.github/skills/acquire-codebase-knowledge/README.md) maps an existing codebase and [`/aspire`](./.github/skills/aspire/README.md) orchestrates Aspire apps locally. Neither is installed by `coreex-ai`.

**Instructions** — 12 scoped instruction files are injected automatically when editing matching file types (contracts, services, repositories, controllers, tests, etc.). No action required.

**Customising** — the installed `coreex*` assets are overwritten on refresh, so never edit them; extend or override them with your own prefixed instruction files and wrapping skills. See [Customising CoreEx AI assets](./.github/coreex-ai-workflows.md#customising-coreex-ai-assets).

→ **[Full AI workflow overview](./.github/coreex-ai-workflows.md)**

## License

_CoreEx_ is open source under the [MIT license](./LICENCE) and is free for commercial use.

## Contributing

One of the easiest ways to contribute is to participate in discussions on GitHub issues. You can also contribute by submitting pull requests (PR) with code changes. Contributions are welcome. See information on [contributing](./CONTRIBUTING.md), as well as our [code of conduct](https://avanade.github.io/code-of-conduct/).

## Security

See our [security disclosure](./SECURITY.md) policy.

## Who is Avanade?

[Avanade](https://www.avanade.com) is the leading provider of innovative digital and cloud services, business solutions and design-led experiences on the Microsoft ecosystem, and the power behind the Accenture Microsoft Business Group.

Avanade has invested thousands of hours building and testing _CoreEx_ and its companion accelerators, so consuming teams can focus on their functional deliverables rather than re-building common framework capabilities from scratch.
