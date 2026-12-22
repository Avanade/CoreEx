# Getting Started with CoreEx

This guide walks through creating a new CoreEx-based microservice from scratch using the `CoreEx.Template` `dotnet new` template pack.

## What we're building

Throughout this guide we'll build the **People** domain — part of a fictional HR solution for Avanade. The solution name is `Avanade.Hr.People`. We'll scaffold the solution and stand up local infrastructure with a single AI prompt, then implement an **Employee** entity with full CRUD, a paged query endpoint, validation, and tests. We'll then add an Outbox Relay host and a Subscribe host and verify both with the generated integration tests. As an optional extension in step 11, we'll use self-subscription to provision and deactivate identity-provider accounts from employee lifecycle events. This demonstrates asynchronous decoupling within one domain, not only cross-domain integration.

Step 12 adds Aspire for local orchestration and an end-to-end test of that identity lifecycle flow across the running hosts.

By the end you'll have a running, fully tested CoreEx microservice as a foundation to build on.

---

## Contents

**Setup**
- [Prerequisites](#prerequisites)
- [Walk-through](#walk-through)

**Core walkthrough**
- [1. Create and enter your solution folder](#1-create-and-enter-your-solution-folder)
- [2. Install the template pack](#2-install-the-template-pack)
- [3. Install AI workflow assets](#3-install-ai-workflow-assets)
- [4. Open your IDE and scaffold the solution](#4-open-your-ide-and-scaffold-the-solution)
- [5–8. Bring your domain to life](#58-bring-your-domain-to-life)
- [5. Implement your first entity and API host](#5-implement-your-first-entity-and-api-host)
- [6. Add an Employee query endpoint](#6-add-an-employee-query-endpoint)
- [7. Add an Outbox Relay host](#7-add-an-outbox-relay-host)
- [8. Add a Subscribe host](#8-add-a-subscribe-host)
- [9. Build and test](#9-build-and-test)

**Going further (optional)**
- [10. Add GraphQL query support](#10-add-graphql-query-support)
- [11. Provision identity accounts asynchronously](#11-provision-identity-accounts-asynchronously)
- [12. Add Aspire and an end-to-end test](#12-add-aspire-and-an-end-to-end-test)

**Reference**
- [What's next](#whats-next)

---

## Prerequisites

| Requirement | Notes |
|---|---|
| **.NET SDK 10+** | `dotnet --list-sdks` to confirm |
| **Podman** (preferred) or **Docker** | For running local infrastructure |

### Git configuration (Windows)

Run this once to prevent Git for Windows overriding LF line endings:

```bash
git config --global core.autocrlf input
```

---

## Walk-through

The following video provides an example walk-through and commentary of implementing the Employee entity and API host as discussed in the steps below.

[Walk-through video](https://github.com/user-attachments/assets/6f410262-0cd8-47c3-ab7d-8ff5164c5fc2)

_Note:_ The video was accurate at the time of recording and may not reflect the latest changes in CoreEx. If you notice any discrepancies, please refer to the written steps below. Also, given the probabilistic nature of LLMs, AI-generated results _will_ vary; however, the overall solution outcome should be similar.

---

## 1. Create and enter your solution folder

Name the folder using the three-part `Company.Product.Domain` convention — this becomes the solution and project namespace root:

```bash
mkdir Avanade.Hr.People
cd Avanade.Hr.People
git init
```

---

## 2. Install the template pack

Install the latest release:

```bash
dotnet new install CoreEx.Template
```

The installed release writes its CoreEx version into the generated `Directory.Packages.props` and the AI assets' `manifest.txt`, so the runtime packages and AI guidance stay in step. When adding templates to an **existing** CoreEx solution instead, pin the version it already references: `dotnet new install CoreEx.Template::<version>`.

Verify installation — you should see the `coreex*` templates listed:

```bash
dotnet new list --tag CoreEx
```

---

## 3. Install AI workflow assets

Run `dotnet new coreex-ai` from the **repo root**. This installs CoreEx AI instructions, prompts, and agents into `.github/` so your AI tooling has full CoreEx context from the start:

```bash
dotnet new coreex-ai
```

For a **monorepo** where the CoreEx application lives in a subfolder, pass `--app-folder` to scope AI instructions to that path:

```bash
dotnet new coreex-ai --app-folder backend
```

---

## 4. Open your IDE and scaffold the solution

Open the solution folder in your IDE. Step 3 has already installed all the CoreEx AI context — no manual setup is needed.

- **GitHub Copilot Chat:** switch to **Agent** mode. Skills are available as `/coreex-*` commands; select **CoreEx Expert** when you want architecture guidance rather than changes.
- **Claude Code:** `CLAUDE.md` is pre-configured, so the CoreEx instructions load on startup. Skills are available as `/coreex-*` commands, and `/coreex-expert` provides architecture guidance.

### AI-assisted (recommended)

Make sure Podman (or Docker) is running, then paste the following. `/coreex-bootstrap` creates the root guidance files and chains to `/coreex-scaffold`, which runs the right `dotnet new coreex*` commands for the shape described:

```
/coreex-bootstrap

Base name Avanade.Hr.People. New domain: PostgreSQL, Redis, Azure Service Bus with the transactional outbox, reference data enabled, no Domain layer, no ROP. Do not add any hosts yet; they come later.

Podman is already running. Start the docker-compose infrastructure, apply the database and run CodeGen, then build the solution.
```

State the shape explicitly as above: the scaffold interview otherwise starts from its own conservative defaults (no local database, no reference data) and asks you one question at a time. The skill restates its derived plan before running anything, and flags any requirement that conflicts with CoreEx defaults rather than silently changing it.

The result is the business layers under `src/` (Contracts, Application, Infrastructure), `tests/` (Test.Common, Test.Unit), the Database and CodeGen tools under `tools/`, `docker-compose.yml`, and the root `README.md`/`AGENTS.md`/`CLAUDE.md`. It is an intentional empty shell: there are no entities, API routes or reference-data types yet. Step 5 implements the first entity.

The generated `docker-compose.yml` contains these local dependencies:

| Container | Port(s) | Purpose |
|---|---|---|
| `db-postgres` | 5432 | Domain database |
| `db-sql-server` | 1433 | Service Bus emulator backing store |
| `redis-cache` | 6379 | Distributed cache |
| `servicebus-emulator` | 5672, 5300 | Azure Service Bus emulator |
| `aspire-dashboard` | 18888 (UI), 4317 (OTLP) | Standalone OpenTelemetry dashboard, not the Aspire AppHost (step 12). Hosts export telemetry to it by default — open at http://localhost:18888 |

### Manual alternative

Run `dotnet new coreex` from inside the solution folder; the folder name is used as the solution name. The defaults configure PostgreSQL, Azure Service Bus, the transactional outbox and reference data:

```bash
dotnet new coreex
dotnet new coreex-database -n Avanade.Hr.People.Database --data-provider Postgres --refdata-enabled true --outbox-enabled true
dotnet new coreex-codegen -n Avanade.Hr.People.CodeGen --refdata-enabled true --data-provider Postgres
dotnet sln Avanade.Hr.People.slnx add tools/Avanade.Hr.People.Database/Avanade.Hr.People.Database.csproj --solution-folder tools
dotnet sln Avanade.Hr.People.slnx add tools/Avanade.Hr.People.CodeGen/Avanade.Hr.People.CodeGen.csproj --solution-folder tools
```

The Database and CodeGen tools are separate templates. With a local data provider and reference data (the defaults), the generated `Test.Unit` reads its ref-data seed from the Database project, so the solution does **not** build until `coreex-database` is added. This is a scaffold convention, not a CoreEx rule: reference data can equally be loaded in memory or from an HTTP adapter. Match each add-on's provider and feature flags to the `coreex` options — `coreex-codegen` defaults to no provider and no reference data, so its flags are required. The generated `README.md` lists the exact commands for the options you chose.

Then start the infrastructure, apply the database and generate the reference-data code:

```bash
podman compose up -d        # or: docker compose up -d
cd tools/Avanade.Hr.People.Database && dotnet run -- All && cd ../..
cd tools/Avanade.Hr.People.CodeGen && dotnet run && cd ../..
dotnet build
```

> **Run CodeGen before the first `dotnet run` of any host when reference data is enabled.** Until it runs, `IReferenceDataRepository` has no DI registration. `dotnet build` still succeeds, but starting a host with `ASPNETCORE_ENVIRONMENT=Development` throws a DI-validation exception: `Unable to resolve service for type '...IReferenceDataRepository'`.

#### Available options

If your project requires a different shape, the full `coreex` option set is:

| Option | Values | Default | Notes |
|---|---|---|---|
| `--data-provider` | `SqlServer` · `Postgres` · `Cosmos` · `None` | `Postgres` | `None` for a facade over an external system (no Database project needed; `Test.Unit` owns its seed); `Cosmos` uses `CoreEx.Cosmos` without EF Core |
| `--messaging-provider` | `ServiceBus` · `None` | `ServiceBus` | Azure Service Bus emulator is wired into `docker-compose.yml` when enabled |
| `--outbox-enabled` | `true` · `false` | `true` | Transactional outbox — commit events atomically with database writes |
| `--refdata-enabled` | `true` · `false` | `true` | Enables reference-data support; add `coreex-codegen` separately to generate it from `ref-data.yaml` |
| `--rop-enabled` | `true` · `false` | `false` | Railway-oriented programming — services return `Result`/`Result<T>` |
| `--cache-provider` | `Redis` · `InMemory` | `Redis` | `InMemory` drops Redis (no `redis-cache` container) and uses process-local caching/coordination with a start-up warning; only for intentionally single-instance hosts. Pass the same value to `coreex-api`, `coreex-subscribe` and `coreex-aspire` |

> **Need a DDD Domain layer?** `coreex` does not scaffold `Domain` directly — run `dotnet new coreex-domain` afterwards to add it as a separate project, wire it into the solution with `dotnet sln <name>.slnx add src/<name>.Domain`, and add a project reference from `Application` to the new `Domain` project: `dotnet add src/<name>.Application/<name>.Application.csproj reference src/<name>.Domain/<name>.Domain.csproj`. Without that last step, Application-layer code cannot use the aggregate types at all. Only add a Domain layer when the entity has real invariants to enforce (state machines, cross-property rules) — most CRUD-style entities don't need it.

---
## 5–8. Bring your domain to life

Steps 5 to 8 implement your first domain entity end-to-end behind an API host, add a query endpoint for it, then add an Outbox Relay host and a Subscribe host.

The **recommended path** uses AI-assisted prompts built on the CoreEx skill catalog — the AI reads `AGENTS.md` and the CoreEx instructions, invokes the relevant `.github/skills/` skill (e.g. `coreex-api-e2e` for step 5), and runs `dotnet new coreex-*` for you. The **manual path** lists the raw commands for each host if you prefer direct control.

Use the prompts in sequence. For each, ask your AI agent to work through **Plan → Review → Implement** phases — plan the approach first, confirm with you, then generate code. This prevents a 2,000-line diff appearing before you have a chance to course-correct.

---

## 5. Implement your first entity and API host

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code. It adds the API host, then uses the `coreex-api-e2e` skill to implement the entity end-to-end and run the API tests.

```
The local infrastructure containers (database, redis, service bus) are already running.

Work in phases: Plan your approach and present it for review before writing any code; once confirmed, implement.

Add an API host to the solution — it does not exist yet.

Use the coreex-api-e2e skill to add a new Employee entity end-to-end with the following properties:
  - FirstName (string)
  - NickName (string) - optional.
  - LastName (string)
  - Email (string) - required, unique (lowercase), must be a valid email address, immutable once set.
  - Gender (reference data)
  - Salary (decimal) - greater than zero.
  - DateOfBirth (DateOnly) - must be at least 16 years of age.

Operations needed: Get, Create, Update (and Patch), Delete (logical delete).

Run all the tests and correct any failures.
```

This invokes the [`coreex-api-e2e`](https://github.com/Avanade/CoreEx/blob/main/.github/skills/coreex-api-e2e/SKILL.md) skill, which chains together the contract, migration, repository, validator, application-service, API endpoint, and integration-test L1 skills in one guided pass — instead of hand-specifying each piece.

### Manual alternative

```bash
dotnet new coreex-api -n Avanade.Hr.People.Api --data-provider Postgres --refdata-enabled true --outbox-enabled true
dotnet sln Avanade.Hr.People.slnx add src/Avanade.Hr.People.Api --solution-folder hosts --include-references false
dotnet sln Avanade.Hr.People.slnx add tests/Avanade.Hr.People.Test.Api --solution-folder tests --include-references false
```

The template creates the API host under `src/` and its tests under `tests/`. The `dotnet sln` commands add the host to the `/hosts/` solution folder and the tests to `/tests/`; these virtual folders do not change the filesystem paths. On SDKs that support `--include-references`, setting it to `false` avoids re-adding already registered dependencies; omit it on older SDKs that do not support it.

CodeGen only emits the reference-data controller into an `*.Api` project that already exists, so re-run it now that the API host has been added:

```bash
cd tools/Avanade.Hr.People.CodeGen
dotnet run
cd ../..
```

After scaffolding, implement the domain entity, validation, and tests by hand following the [Pattern Catalog](https://github.com/Avanade/CoreEx/blob/main/samples/docs/patterns.md) and [Contoso samples](https://github.com/Avanade/CoreEx/tree/main/samples).

---

## 6. Add an Employee query endpoint

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code. It invokes the `coreex-api` skill to add a paged, filterable, sortable query endpoint for the existing Employee entity.

```
Work in phases: Plan your approach and present it for review before writing any code; once confirmed, implement.

Create a query endpoint for the Employee.
Support paging.
Support the following filter properties:
- LastName - either EQ or StartsWith (case insensitive)
- Gender - standard
Support the following ordering properties (use all three as the default in sequence specified):
- LastName
- FirstName
- Id

Run all the tests and correct any failures.
```

This invokes the [`coreex-api`](https://github.com/Avanade/CoreEx/blob/main/.github/skills/coreex-api/SKILL.md) skill, which scaffolds the `{Entity}ReadService`/`{Entity}ReadController` CQRS read pair and the underlying `QueryArgsConfig<TSelf>` filter/order configuration on the repository — following the same interview-first pattern used in step 5.

### Manual alternative

Follow the query pattern in the [Pattern Catalog](https://github.com/Avanade/CoreEx/blob/main/samples/docs/patterns.md) by hand: add an `EmployeeQueryArgsConfig` under `Infrastructure/Repositories/`, a `QueryAsync` method on the repository and `IEmployeeReadService`, and a matching `QueryAsync` action on `EmployeeReadController`. See `ProductQueryArgsConfig`/`ProductRepository` in the [Contoso samples](https://github.com/Avanade/CoreEx/tree/main/samples) for a worked example.

---

## 7. Add an Outbox Relay host

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code.

```
Work in phases: Plan your approach and present it for review before writing any code; once confirmed, implement.

Add the Outbox Relay host to the solution. Run the included relay integration tests; do not attempt to correct any failures.
```

### Manual alternative

```bash
dotnet new coreex-relay -n Avanade.Hr.People.Relay --data-provider Postgres --messaging-provider ServiceBus
dotnet sln Avanade.Hr.People.slnx add src/Avanade.Hr.People.Relay --solution-folder hosts --include-references false
dotnet sln Avanade.Hr.People.slnx add tests/Avanade.Hr.People.Test.Relay --solution-folder tests --include-references false
```

This adds `src/Avanade.Hr.People.Relay/` and `tests/Avanade.Hr.People.Test.Relay/`.

---

## 8. Add a Subscribe host

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code.

```
Work in phases: Plan your approach and present it for review before writing any code; once confirmed, implement.

Add the Subscribe host to the solution. Run the included integration tests and correct any failures.
```

### Manual alternative

```bash
dotnet new coreex-subscribe -n Avanade.Hr.People.Subscribe --data-provider Postgres --messaging-provider ServiceBus --refdata-enabled true
dotnet sln Avanade.Hr.People.slnx add src/Avanade.Hr.People.Subscribe --solution-folder hosts --include-references false
dotnet sln Avanade.Hr.People.slnx add tests/Avanade.Hr.People.Test.Subscribe --solution-folder tests --include-references false
```

This adds `src/Avanade.Hr.People.Subscribe/` and `tests/Avanade.Hr.People.Test.Subscribe/`.

---

## 9. Build and test

```bash
dotnet build
dotnet test tests/Avanade.Hr.People.Test.Unit   # fast, no infrastructure required
dotnet test                                      # all tests — requires containers + database
```

At this point you have a complete, fully tested CoreEx microservice — CRUD and query API, Outbox Relay, and Subscribe host, all green. Everything from here is optional: further extensions that build on the Employee entity you already have.

> **Note:** The [walk-through video](#walk-through) above covers the core walkthrough only. It predates the AI-assisted scaffold in step 4, the query endpoint in step 6, the review below and the optional extensions.

### Review the result (recommended)

Green tests only prove what the tests check. Before relying on the generated code, open a **new** chat session (so the reviewer does not grade its own work) and paste:

```text
Use the coreex-review skill to review all changes in this solution against the CoreEx conventions.
```

The [`coreex-review`](https://github.com/Avanade/CoreEx/blob/main/.github/skills/coreex-review/SKILL.md) skill is read-only. It reports missing artefacts and required test cases, convention breaches and anything it could not verify, each with a file reference and the rule it is based on. Ask it to route the findings to the owning skills if you want them fixed.

---

## Going further (optional)

## 10. Add GraphQL query support

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code. The `coreex-graphql` skill is self-contained — no additional prompt detail is required.

```
/coreex-graphql
```

This invokes the [`coreex-graphql`](https://github.com/Avanade/CoreEx/blob/main/.github/skills/coreex-graphql/SKILL.md) skill, which wires up `AddCoreExGraphQLLite`/`MapCoreExGraphQLLite` on the API host (first-time only) and registers a GraphQL root for the Employee query endpoint added in step 6 — bridging its existing `QueryArgsConfig`, with no new filter/sort logic written.

### Manual alternative

Follow [`CoreEx.Data.GraphQL`'s AGENTS.md](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.Data.GraphQL/AGENTS.md) to wire `AddCoreExGraphQLLite`/`MapCoreExGraphQLLite` by hand and register an `AddQuery<EmployeeLite>` (or `AddQuery<Employee>` if there's no separate "Lite" projection) root.

## 11. Provision identity accounts asynchronously

This optional extension builds on the Employee API, Outbox Relay, and Subscribe host created in steps 5, 7 and 8. It adds an `Email` login identifier and consumes the Employee lifecycle events in the same domain to provision or deactivate accounts in an external identity provider such as Okta. This is an intentional self-subscription: the subscriber runs asynchronously in a separate host, decoupling identity-provider availability from the employee API. No real Okta tenant is needed; mock the HTTP calls in tests.

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code.

```
Work in phases: Plan your approach and present it for review before writing any code; once confirmed, implement.

Add subscribers that consume the existing Employee lifecycle events and provision (on create) or deactivate (on delete) the user through an identity-provider adapter and typed HTTP client (Okta is the example). A soft-delete means that the email can be read bypassing the standard repository filter, so that the subscriber can deactivate the user even after the employee is deleted.

Mock the HTTP calls in tests; no live Okta tenant is required. Test the subscriber behavior and HTTP client.

This is an intentional self-subscription that decouples identity lifecycle work asynchronously from the Employee API.

Run the relevant tests and correct any failures.
```

This uses the existing Relay and Subscribe hosts rather than adding another service. The API commits the employee change and outbox event atomically; the Relay forwards committed events, and the Subscribe host performs the identity-provider call independently. A temporary identity-provider failure therefore does not roll back employee creation or deletion.

---

## 12. Add Aspire and an end-to-end test

This optional extension builds on the identity-provider integration in step 11. Aspire orchestrates the API, Relay, and Subscribe hosts together, while an end-to-end test verifies employee creation and deletion through to the corresponding identity-provider calls. The database, cache, and message broker remain real local infrastructure managed by Compose; only the external identity provider is stubbed through the Aspire MockHost. Test setup reseeds the database, clears Redis and recreates Service Bus entities, so run integration suites sequentially.

### AI-assisted (recommended)

> Paste the following into GitHub Copilot (Agent mode) or Claude Code.

```
Work in phases: Plan your approach and present it for review before writing any code; once confirmed, implement.

Add Aspire to the existing solution to orchestrate the API, Relay, and Subscribe hosts.

Add an end-to-end test that creates an Employee through the API and verifies the user is provisioned, then deletes the Employee and verifies the user is deactivated. Exercise the real hosts, database, outbox, and message broker; stub the external identity provider through the Aspire MockHost. No live Okta tenant is required.

Run the end-to-end test and correct any failures.
```

This uses [`coreex-scaffold`](https://github.com/Avanade/CoreEx/blob/main/.github/skills/coreex-scaffold/SKILL.md) to add the Aspire AppHost, MockHost, and Test.Aspire projects, then [`coreex-aspire`](https://github.com/Avanade/CoreEx/blob/main/.github/skills/coreex-aspire/SKILL.md) to wire the hosts and implement the cross-host test. Unlike the individual host tests, this proves the asynchronous flow across process boundaries, waiting for each identity-provider call before proceeding.

---

## What's next

If your process needs durable coordination across steps or a later reply, add the optional `coreex-orchestrator` worker and its in-memory test project. Use `/coreex-orchestration` for the workflow itself or `/coreex-orchestration-e2e` when the process also needs a start path and boundary tests. Aspire runs the worker locally only if wired to do so; it does not take the place of Durable Task. See the [orchestration guide](orchestration.md#worker-host-setup).

| Resource | Description |
|---|---|
| `README.md` | Solution-local developer reference (infrastructure, database commands, conventions) |
| `AGENTS.md` | AI-oriented project brief — architecture, configuration, docs index |
| [Pattern Catalog](https://github.com/Avanade/CoreEx/blob/main/samples/docs/patterns.md) | Every CoreEx architectural and design pattern, with links to layer docs |
| [Layer Guide](https://github.com/Avanade/CoreEx/blob/main/samples/docs/layers.md) | Business and host layer overview with full dependency diagram |
| [Contoso samples](https://github.com/Avanade/CoreEx/tree/main/samples) | Complete reference implementation — Products, Shopping, Orders domains |
| [Capabilities Guide](https://github.com/Avanade/CoreEx/blob/main/docs/capabilities.md) | Deep capability and pattern explanations |
