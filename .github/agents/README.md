# CoreEx Expert Agent

The `coreex-expert` agent gives GitHub Copilot and Claude Code authoritative, CoreEx-idiomatic guidance — architecture decisions, pattern selection, layer design, and implementation advice — all aligned to the Contoso sample implementations.

It is defined once in `coreex-expert.agent.md` and works in both tools from the same file.

| Tool | How to invoke |
|------|--------------|
| GitHub Copilot Chat | Switch to **Agent** mode and select **CoreEx Expert** |
| Claude Code | `@coreex-expert` |

---

## How the agent resolves guidance

The agent prefers the local doc cache installed by `dotnet new coreex-ai` at the pinned `CoreEx.Template` version. `/coreex-docs-sync` refreshes that cache and the entire AI asset bundle together; it does not fetch GitHub `main`.

```
Developer asks a CoreEx question
              │
              ▼
  Read .github/docs/coreex/manifest.txt
              │
        ┌─────┴─────┐
        │           │
   manifest      no manifest
    present        │
        │          └──► offer to run /coreex-docs-sync first
        │                (never runs silently — always asks first)
        │
  compare coreex-version with project package references
        │
   ┌────┴────┐
   │         │
 matches   differs
   │       (coreex-version in manifest
   │        differs from version in project files)
   │         │
   │         └──► recommend running /coreex-docs-sync
   │
   ▼
Use local cache (always preferred over live GitHub fetches)
   │
   ├── .github/docs/coreex/*.md           ← architecture/setup docs, including messaging and durable orchestration
   │
   └── .github/docs/coreex/agents/*.md    ← per-package AI guides
              │
    inspect project package references
    to distinguish:
      • package already in project  →  guide on current usage
      • package not yet in project  →  recommend adopting it
```

The manifest records only `coreex-version`. Package adoption is determined from the project's package references, not a `referenced-packages` field or a sync timestamp.

---

## The local doc cache

`CoreEx.Template` packages the documentation at release time. `coreex-ai` installs it; `/coreex-docs-sync` reinstalls the bundle from the release matching the project's CoreEx NuGet version.

**`.github/docs/coreex/`** — architecture/setup docs:

| File | Content |
|------|---------|
| `layers.md` | Full layer dependency diagram and design-time tooling overview |
| `patterns.md` | Pattern catalog — every architectural, application, messaging, and testing pattern |
| `contracts-layer.md` | Generated contracts, `[Contract]`, `[ReferenceData]`, source generation |
| `domain-layer.md` | Aggregates, mutation guards, integration-event accumulation, `Result<T>` pipelines |
| `application-layer.md` | Service orchestration, `TransactionAsync`, validators, policies, adapters |
| `infrastructure-layer.md` | EF Core repositories, mappers, outbox wiring, relay publisher |
| `hosts-layer.md` | API, Subscribe, and Outbox Relay `Program.cs` shapes, middleware ordering |
| `testing.md` | Unit, integration, API, Subscribe, and Relay test patterns |
| `tooling.md` | CodeGen and Database project run order, generated-file ownership |
| `aspire.md` | Aspire orchestration for local distributed development and E2E testing |
| `local-dev.md` | Local infrastructure, connection strings, and startup sequences |
| `application-scaffolding-guide.md` | Choosing and composing solution/host templates |
| `configuration.md` | Every CoreEx configuration setting, its default, and the secure-by-default endpoint rules |
| `messaging.md` | Events vs commands, outbox, settlement, duplicates, command replies (automatic and deferred), tracked operations, orchestration guidance |
| `orchestration.md` | Durable Task SDK hosting with the Durable Task Scheduler and orchestration patterns |

**`.github/docs/coreex/agents/`** — 23 per-package AI usage guides, including `CoreEx.IO`, `CoreEx.Cosmos`, `CoreEx.Azure.Functions`, `CoreEx.Azure.Storage.Blobs`, `CoreEx.DurableTask` and `CoreEx.Redis`. All guides are synced unconditionally so the agent can guide on packages the project hasn't adopted. The cache also includes File and relational Database configuration references under `files/` and `database/`, plus their schemas under `schema/`.

**`.github/docs/coreex/manifest.txt`** — records `coreex-version`, stamped by the installed template release.

The cache is read-only in consumer repositories: `README.md` and a banner at the top of every cached markdown file say so, because `/coreex-docs-sync` replaces the whole bundle. Local guidance belongs in the consumer's own `AGENTS.md` or instruction files; the sources are maintained in the CoreEx repository.

### Staleness triggers

| Trigger | Agent action |
|---------|-------------|
| Cache absent | Offers to run `/coreex-docs-sync` before the first GitHub fetch |
| `coreex-version` in manifest ≠ version in project files | Recommends a refresh |

---

## Why sync every package guide

The bundle includes every package guide so the agent can explain installed packages and recommend packages the project has not adopted. Adding a package at the same CoreEx version does not require refreshing the bundle.

---

## Adopting the agent in a consuming project

Do not copy files by hand. The whole AI workflow set — including this agent — is installed by the `coreex-ai` template. From the **repo root** of the project that references CoreEx NuGet packages:

Resolve the version to pin first — **never run a bare `dotnet new install CoreEx.Template`** (it silently resolves to whatever is latest at that moment, which can desync the AI assets from the project's actual CoreEx version — see [AGENTS.md](../../AGENTS.md), Step 3, for the full resolution rule):

```bash
# Install the pinned template version (skip if already installed at that version)
dotnet new install CoreEx.Template::<version>

# Single-repo project:
dotnet new coreex-ai

# Monorepo — replace <subfolder> with the CoreEx app path (e.g. backend):
dotnet new coreex-ai --app-folder <subfolder>
```

`dotnet new coreex-ai` installs everything the agent depends on:

- `.github/instructions/` — the scoped, auto-injected instruction files
- `.github/prompts/` — wrappers for bootstrap, scaffold and every L1/L2 skill (`coreex-docs-sync` is invoked directly in Copilot)
- `.github/skills/` — the consumer skills in the [command catalog](../coreex-ai-workflows.md#command-catalog); `acquire-codebase-knowledge` and `aspire` are framework-repository-only
- `.github/agents/coreex-expert.agent.md` — this agent
- `.claude/commands/` — one wrapper for each CoreEx skill and the expert agent
- `.github/docs/coreex/` — the local docs cache (architecture docs + per-package guides) the expert reads first, already populated at the pinned version — no separate sync step needed on first install

Later, when the project's `CoreEx` NuGet version is bumped, re-run `/coreex-docs-sync` to refresh the whole bundle (instructions, skills, prompts, this agent, and the docs cache) to the matching `CoreEx.Template` release — the agent recommends this automatically when the cached `coreex-version` no longer matches the project (see the resolution flowchart above).

For deterministic project scaffolding, use the [CoreEx.Template](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.Template/README.md) `dotnet new coreex*` template pack rather than an agent skill.
