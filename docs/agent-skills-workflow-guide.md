---
description: "Guide to CoreEx templates, agent skills, and how they fit together"
tags: ["skills", "workflow", "templates", "domains"]
---

# CoreEx Templates and Agent Workflow Guide

## Overview

CoreEx now uses the `CoreEx.Template` `dotnet new` template pack for deterministic scaffolding. Agent skills remain useful for codebase discovery, architecture guidance, and local orchestration. This guide explains which tool to use for each part of the workflow.

| Tool | Type | Purpose | Typical Use |
|------|------|---------|------------|
| `CoreEx.Template` | `dotnet new` template pack | Scaffold solution and host projects deterministically | Greenfield solution and host creation |
| `CoreEx Expert` | Agent | Review architecture choices and recommend CoreEx-aligned patterns | Shape selection, design review, capability planning |
| `/acquire-codebase-knowledge` | Skill | Document and understand an existing codebase | Onboarding and architecture discovery |
| `/aspire` | Skill | Orchestrate distributed apps locally | Running and debugging Aspire apps |
| `/coreex-<capability>` | Skills (L1) | Add or change one building block (contract, repository, service, API, validator, etc.) | Guided, convention-aligned changes to an existing domain |
| `/coreex-*-e2e` | Skills (L2) | Deliver a whole slice across layers, tests and Aspire | New entity, event subscriber, or command send/receive |
| `/coreex-aspire` | Skill | Wire AppHost, `MockHost` and `Test.Aspire` end-to-end tests | Cross-domain E2E coverage |
| `/coreex-orchestration` | Skill | Add or change a Durable Task workflow in an existing worker | Replay-safe coordination, retry-safe activities and in-memory tests |
| `/coreex-orchestration-e2e` | Skill | Create a durable process from start boundary to outcome | Worker, optional message hand-offs and boundary tests |
| `/coreex-bootstrap` | Skill | Initialize blank-repository guidance and chain to scaffold | First-time repository setup after `coreex-ai` |
| `/coreex-scaffold` | Skill | Choose and execute the appropriate template commands | Guided greenfield scaffolding |
| `/coreex-docs-sync` | Skill | Refresh the whole version-pinned AI bundle | After a CoreEx package version change |
| `/coreex-review` | Skill | Read-only conformance review of completed work | After L1/L2 work, before human review, or as a PR reviewer |

The consumer bundle ships bootstrap, scaffold, docs-sync, and the L1/L2 skills in the [complete asset inventory](../.github/coreex-ai-workflows.md#command-catalog). Generic `/acquire-codebase-knowledge` and `/aspire` are available in this framework repository but are not installed by `coreex-ai`.

---

## Tool Descriptions

### 1. `CoreEx.Template` — Deterministic Scaffolding

**Purpose:** Create a new CoreEx solution and optional API, relay, or subscriber hosts using deterministic templates.

**When to use:**
- Starting a new bounded context or microservice
- Creating the initial layered project structure
- Adding a standard API, relay, or subscriber host to a new solution
- You want repeatable output that matches the template pack exactly

**What it creates:**
- `dotnet new coreex` scaffolds the shared business layers (Contracts, Application, Infrastructure) and tests
- `dotnet new coreex-database` adds the migration/provisioning tool (with a local data provider and reference data, the generated `Test.Unit` reads its seed from it, so add it before building)
- `dotnet new coreex-codegen` adds the reference-data and File code-generation tool
- `dotnet new coreex-api` adds an API host
- `dotnet new coreex-relay` adds an outbox relay host
- `dotnet new coreex-subscribe` adds a subscriber host
- `dotnet new coreex-orchestrator` adds a Durable Task worker and in-memory workflow tests
- `dotnet new coreex-functions` adds an Azure Functions isolated-worker host and test project
- `dotnet new coreex-domain` adds an optional DDD layer
- `dotnet new coreex-aspire` adds AppHost, MockHost and Test.Aspire projects
- `dotnet new coreex-solution` adds a repository/Test.Common baseline without business layers
- `dotnet new coreex-ai` installs the version-pinned AI workflow and documentation bundle

**Output characteristics:**
- Deterministic and repeatable
- Aligned to current CoreEx conventions
- Best for greenfield scaffolding, not for retrofitting existing code
- Templates never modify the `.slnx`; register each emitted project with `dotnet sln add`

**Example workflow:**
```
dotnet new install CoreEx.Template::<version>
dotnet new coreex-ai
dotnet new coreex -n Avanade.Erp.Orders
dotnet new coreex-database -n Avanade.Erp.Orders.Database --data-provider Postgres --refdata-enabled true --outbox-enabled true
dotnet new coreex-codegen -n Avanade.Erp.Orders.CodeGen --data-provider Postgres --refdata-enabled true
dotnet new coreex-api -n Avanade.Erp.Orders.Api
```

Pin `<version>` to the project's CoreEx package version, or explicitly resolve and record a stable release for first-time adoption.

---

### 2. `CoreEx Expert` — Shape and Capability Guidance

**Purpose:** Review a requirement or existing implementation and recommend the right host shape, capability set, and implementation path.

**When to use:**
- Deciding between API-only, API plus relay, API plus subscriber, or orchestration
- Planning a new domain before running `dotnet new`
- Retrofitting messaging or subscriber capabilities into an existing domain
- Comparing your use case to Products, Shopping, or other samples

**What it helps with:**
- Determines which `coreex*` templates you need
- Identifies what can be scaffolded versus what must be implemented manually
- Produces sample-aligned plans for retrofit work
- Calls out risks, tradeoffs, and missing prerequisites

**Best practice:**
- Ask it to inspect the current domain first
- Ask for the smallest safe change
- Ask it to cite the closest sample or instruction file

**Example workflow:**
```
User: Inspect this domain and tell me whether I need API only, API + relay, or API + subscribe.
→ CoreEx Expert reviews the current code and samples
→ User runs the needed `dotnet new` templates or makes the recommended manual changes
```

---

### 3. `/acquire-codebase-knowledge` — Codebase Discovery & Documentation

**Purpose:** Map, document, and understand an existing codebase structure.

**When to use:**
- Onboarding to a new CoreEx repository or codebase
- Creating architectural documentation
- Understanding how an existing domain is structured
- Analyzing cross-domain dependencies
- Documenting layering and separation of concerns
- Planning a refactor or migration

**What it discovers:**
- Project structure and organization
- Dependency graphs and cross-project relationships
- Layer architecture (Contracts → Application → Infrastructure)
- Design patterns and conventions in use
- Integration points and messaging patterns
- Technology stack and framework choices

**Output characteristics:**
- Comprehensive codebase maps
- Architecture documentation
- Pattern identification
- Dependency analysis
- Best practice summaries

**Relationship to other skills:**
- Run this first if inheriting unfamiliar code
- Use output to inform retrofit decisions and template selection
- Helps determine if existing code aligns with CoreEx patterns before manual extension

**Example workflow:**
```
User: Onboard to existing Shopping domain
→ /acquire-codebase-knowledge documents the structure
→ User understands layering and patterns
→ User can then plan manual extensions or new hosts with better context
```

---

### 4. `/aspire` — Distributed App Orchestration

**Purpose:** Run, manage, and debug Aspire distributed applications locally.

**When to use:**
- Starting the local development environment
- Debugging multiple services together
- Viewing Aspire dashboard and observability
- Managing service dependencies
- Adding new resources to orchestration
- Checking service health and logs

**What it handles:**
- `aspire start` / `aspire stop` commands
- Aspire dashboard access
- Service dependency resolution
- Container and local resource management
- OpenTelemetry and observability
- Resource status and health checks

**Integration:**
- Used after domain(s) are created and configured
- Works with solutions scaffolded by `CoreEx.Template`
- Validates domains that were extended manually using repo conventions
- Provides feedback on Service Bus, databases, and messaging

**Example workflow:**
```
User: Ready to test Orders and Shopping domains together
→ /aspire start orchestrates all services
→ /aspire opens dashboard to monitor
→ Services interact via Service Bus after the required wiring is implemented
```

---

### 5. `/coreex-*` Workflow Skills — Guided Capability Changes

**Purpose:** Add or modify CoreEx building blocks in an existing solution by following the repo's instructions and sample patterns, rather than hand-editing from scratch. All L1/L2 skills have a Copilot prompt and a Claude command wrapper (`/coreex-<name>`). The full catalog lives in [`.github/coreex-ai-workflows.md`](../.github/coreex-ai-workflows.md).

**End-to-end (L2) skills and their supporting Aspire (L1) skill:**

| Skill | Use when |
|---|---|
| `coreex-api-e2e` | Adding a brand-new entity with CRUD endpoints, from table to integration tests |
| `coreex-subscriber-e2e` | Adding an **event** subscriber (data sync or business-process choreography) |
| `coreex-command-publish-e2e` | This domain must **send a command** to another domain: adapter, outbox vs direct publish, `NamedDestinationProvider` queue routing, Service Bus topology, tests and Aspire E2E |
| `coreex-command-subscribe-e2e` | This domain must **receive a command** addressed to it: contract, app service, subscriber, dedicated keyed queue receiver, tests and Aspire E2E |
| `coreex-aspire` | Wiring a host, queue/topic, inter-domain dependency or third-party stub (`MockHost`) into the AppHost and `Test.Aspire` |
| `coreex-orchestration-e2e` | Creating a durable process including its start boundary and tests; use `coreex-orchestration` for changes inside an existing worker |

**Events vs commands:** events go to the shared topic and any interested domain may subscribe; a command goes to the target domain's own queue (`{destination}-{domain}`) and is only ever consumed by that domain. Pick the skill accordingly.

**Example workflow:**
```
User: Shopping must tell Products to confirm a reservation after checkout.
→ /coreex-command-publish-e2e in Shopping (adapter + call site + queue routing)
→ /coreex-command-subscribe-e2e in Products (subscriber + keyed queue receiver)
→ /coreex-aspire verifies the cross-domain flow in Test.Aspire
```

---

## Typical Development Workflows

### Workflow A: Greenfield Domain from Scratch

**Scenario:** Building a new domain (e.g., Payments, Reporting, Inventory).

```
1. Ask CoreEx Expert for shape guidance
   ↓ (decide: API-only, relay, subscriber, orchestration)

2. Run `dotnet new coreex` and the required `coreex*` host templates
   ↓ (scaffold the deterministic baseline)

3. Customize generated code
   ↓ (add business logic, contracts, validation rules, and persistence details)

4. /aspire
   ↓ (test domain in context of other services)
```

**Tools used sequentially:** `CoreEx Expert` → `dotnet new coreex*` → customize → `/aspire`

---

### Workflow B: Extending an Existing Domain

**Scenario:** Orders domain already exists; now add event publishing and subscribers.

```
1. /acquire-codebase-knowledge
   ↓ (understand: current structure, dependencies, patterns)

2. Ask CoreEx Expert for the smallest retrofit plan
   ↓ (identify: outbox events, Service Bus wiring, subscriber host needs)

3. Implement domain events and handlers
   ↓ (code: event contracts, event handlers, business logic)

4. /aspire
   ↓ (test: event flow, cross-domain integration)
```

**Tools used sequentially:** `/acquire-codebase-knowledge` → `CoreEx Expert` → implement → `/aspire`

---

## Decision Tree: Which Tool to Use

```
START: What do you need?

├─ I need to CREATE a new solution or host
│  └─ → Use CoreEx.Template (`dotnet new coreex*`)
│
├─ I have an EXISTING domain and want to ADD features
│  ├─ Unsure what shape or files should change?
│  │  └─ → Use CoreEx Expert first
│  └─ If the codebase is unfamiliar → Use /acquire-codebase-knowledge first
│
├─ I'm NEW to a codebase and need to UNDERSTAND it
│  └─ → Use /acquire-codebase-knowledge
│
├─ I want to RUN the system locally or DEBUG multiple services
│  └─ → Use /aspire
│
├─ I want to SEND or RECEIVE a command, or add an event subscriber
│  └─ → Use /coreex-command-publish-e2e, /coreex-command-subscribe-e2e or /coreex-subscriber-e2e
│
├─ I want a cross-domain end-to-end (Aspire) test
│  └─ → Use /coreex-aspire
│
└─ I want to PLAN a refactor or understand dependencies
   └─ → Use /acquire-codebase-knowledge
```

---

## Integration Points

### Between `CoreEx.Template` and `CoreEx Expert`

- **Handoff:** `CoreEx Expert` helps choose the smallest viable shape; `CoreEx.Template` creates the deterministic baseline.
- **Compatibility:** Templates are for greenfield scaffolding; the agent is for decisions and manual retrofit guidance.
- **Timing:** Ask for advice first when the host shape is unclear.

### Between `/acquire-codebase-knowledge` and `CoreEx Expert`

- **Prerequisite:** Run `/acquire-codebase-knowledge` first if you are inheriting unfamiliar code.
- **Decision Making:** Its output makes retrofit recommendations more concrete and evidence-based.
- **Retrofit Readiness:** Helps determine whether existing code can be extended cleanly or needs more restructuring.

### Between Templates or Manual Changes and `/aspire`

- **Execution Environment:** `/aspire` provides the runtime orchestration for domains created or extended by the other tools.
- **Observability:** `/aspire` dashboard visualizes event flows, messaging, and service health across templated and manually extended domains.
- **Testing Loop:** After scaffolding or retrofit work, use `/aspire` to validate the implementation.

---

## Key Principles

1. **Deterministic Scaffolding:** New project structure comes from `CoreEx.Template`, not chat-driven code generation.

2. **Conventions Over Configuration:** Templates, instructions, and samples work together around the same CoreEx project structure and naming patterns.

3. **Inspect Before Retrofitting:** For existing domains, inspect first and then make the smallest safe manual change.

4. **Scaffolding Is a Baseline:** Templates provide structure, not finished business logic. Customization is still required.

5. **CoreEx Alignment:** Agents and skills should continue to anchor recommendations to samples, instructions, and CoreEx patterns.

---

## Common Scenarios and Recommended Sequencing

### New Microservice: E-Commerce Domain

1. **Ideation:** Decide on Orders, Products, Payments domains
2. **Choose shape:** `CoreEx Expert` → decide which hosts each domain needs
3. **Create Products:** `dotnet new coreex` + needed hosts
4. **Create Orders:** `dotnet new coreex` + needed hosts
5. **Create Payments:** `dotnet new coreex` + needed hosts
6. **Customize:** implement business logic and messaging details
8. **Integrate:** `/aspire` → run all three together, validate event flow

**Tools in sequence:** `CoreEx Expert`, `dotnet new coreex*` × N, customize, `/aspire`

---

### Migrating Existing Codebase to CoreEx

1. **Assess:** `/acquire-codebase-knowledge` → understand current structure
2. **Compare:** Review generated map against CoreEx expectations
3. **Decide:** Retrofit manually, add a new host with a template, or rebuild using `CoreEx.Template`?
4. **Extend:** make the smallest manual CoreEx-aligned changes that fit the current code
5. **Validate:** `/aspire` → test migrated domain in new environment

**Tools in sequence:** `/acquire-codebase-knowledge`, `CoreEx Expert`, optional `dotnet new coreex*`, `/aspire`

---

### Team Onboarding to Contoso Sample

1. **Orient:** `/acquire-codebase-knowledge` → document Contoso structure
2. **Review:** Generated map shows Products, Shopping, Orders layers
3. **Explore:** `/aspire` → run sample locally, observe services
4. **Propose:** Team proposes new domain → `CoreEx Expert` → pick the right template set
5. **Scaffold:** run `dotnet new coreex*` and then add the required business logic
6. **Validate:** `/aspire` → new domain integrates with existing services

**Tools in sequence:** `/acquire-codebase-knowledge`, `/aspire`, `CoreEx Expert`, `dotnet new coreex*`, `/aspire`

---

## FAQ

**Q: When should I use `CoreEx.Template` versus ask an agent for help first?**

A: Use `CoreEx.Template` whenever you are creating a new solution or host shape. Ask `CoreEx Expert` first when you are unsure which host combination to scaffold or when you want an evidence-backed plan before making changes.

---

**Q: Should I use `/acquire-codebase-knowledge` before retrofitting an existing domain?**

A: Yes, when the codebase is unfamiliar or when you are not sure whether it already aligns to CoreEx patterns. It gives you the evidence needed to make a safer retrofit plan.

---

**Q: What if I only want part of the scaffolded shape?**

A: Use only the templates you actually need. Start with `dotnet new coreex` for the business layers and tests. Add `coreex-database` for owned persistence, `coreex-codegen` for generation, and only the hosts the use case requires.

---

**Q: Can multiple domains share a database?**

A: Yes. The templates assume a conventional per-domain shape, but you can adapt that after scaffolding if your architecture requires shared infrastructure. Review the Contoso sample before diverging.

---

**Q: How do I know if my existing code is compatible with a manual CoreEx retrofit?**

A: Run `/acquire-codebase-knowledge` first and review the output. Look for:
- Standard project structure (5 layers)
- CoreEx naming conventions
- Use of `IUnitOfWork`, validators, repositories
- Absence of conflicting frameworks (e.g., conflicting IoC patterns)

If alignment is unclear, ask the CoreEx Expert agent.

---

## See Also

- [CoreEx Capabilities](capabilities.md) — Detailed feature guide
- [Application Scaffolding Guide](application-scaffolding-guide.md) — Deep dive on domain structure
- [Orchestration Guide](orchestration.md) — durable business workflows with the Durable Task SDK; use the [Aspire guide](../samples/docs/aspire.md) for local process orchestration
- [Aspire sample guide](../samples/docs/aspire.md) — AppHost, `MockHost` and `Test.Aspire` end-to-end tests
- [Agent Interaction Guide](agent-interaction-guide.md) — How to interact with CoreEx agents effectively
