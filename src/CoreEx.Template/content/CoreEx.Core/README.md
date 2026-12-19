# app-name

A CoreEx microservice for the `domain-name` domain.

## This solution

<!-- #if implement-sqlserver -->
- **Data provider:** SQL Server (`CoreEx.Database.SqlServer`, `CoreEx.EntityFrameworkCore`)
<!-- #endif -->
<!-- #if implement-postgres -->
- **Data provider:** PostgreSQL (`CoreEx.Database.Postgres`, `CoreEx.EntityFrameworkCore`)
<!-- #endif -->
<!-- #if implement-cosmos -->
- **Data provider:** Azure Cosmos DB (`CoreEx.Cosmos`)
<!-- #endif -->
<!-- #if implement-none-data -->
- **Data provider:** None — facade over an external system (no local database)
<!-- #endif -->
<!-- #if (refdata-enabled && has-data-provider) -->
- **Reference data:** Enabled — `src/app-name.Application/ReferenceDataProvider.g.cs`; add the `coreex-codegen` tool to generate the reference-data layer
<!-- #elif refdata-enabled -->
- **Reference data:** Enabled — supply a provider for the owning source; unit tests use `tests/app-name.Test.Unit/Data/ref-data.seed.yaml`
<!-- #endif -->
<!-- #if rop-enabled -->
- **Railway-oriented programming:** Enabled — services return `Result`/`Result<T>`
<!-- #endif -->
<!-- #if (outbox-enabled && has-data-provider) -->
- **Transactional outbox:** Enabled — events committed atomically with data
<!-- #endif -->
<!-- #if implement-servicebus -->
- **Messaging:** Azure Service Bus (`CoreEx.Azure.Messaging.ServiceBus`)
<!-- #endif -->

---

## Prerequisites

| Requirement | Notes |
|---|---|
| **.NET SDK** | `net10.0` — see `Directory.Build.props` |
| **Podman** (preferred) or **Docker** | Required to run the infrastructure containers |

### Git configuration (Windows)

```bash
git config --global core.autocrlf input
```

Run this once. Git for Windows defaults to `core.autocrlf=true`, which overrides the `.gitattributes` LF enforcement and causes noisy diffs. `input` mode stores LF on commit without expanding to CRLF on checkout.

---

## Solution structure

```
app-name/
├── src/
│   ├── app-name.Contracts/        # Public contracts, DTOs, event schemas
│   ├── app-name.Application/      # Services, validators, repository interfaces
│   └── app-name.Infrastructure/   # EF Core / Cosmos DB repositories, outbox, external adapters
└── tests/
    ├── app-name.Test.Common/      # Shared test infrastructure, seed data and (Service Bus) topology
    └── app-name.Test.Unit/        # Fast isolated unit tests (no I/O)
```

Host projects (`app-name.Api`, `app-name.Relay`, `app-name.Subscribe`) are added separately with `dotnet new coreex-api`, `coreex-relay`, and `coreex-subscribe`. See [Adding hosts](#adding-hosts) below.

## Optional developer tools

The `coreex` template contains the business layers and tests only. Add the database utility project when this solution owns a database, using the same provider and feature flags selected for `coreex`, then register it in the solution:

```bash
dotnet new coreex-database -n app-name.Database --data-provider Postgres --refdata-enabled true --outbox-enabled true
dotnet sln app-name.slnx add tools/app-name.Database/app-name.Database.csproj --solution-folder tools
```

Change `--data-provider` to `SqlServer` or `Cosmos` to match this solution. The Database project handles relational migrations for SQL Server/PostgreSQL and container provisioning for Cosmos. Omit it when the data provider is `None`.

When reference data is enabled, add the CoreEx CodeGen project and register it in the solution:

```bash
dotnet new coreex-codegen -n app-name.CodeGen --refdata-enabled true --data-provider Postgres
dotnet sln app-name.slnx add tools/app-name.CodeGen/app-name.CodeGen.csproj --solution-folder tools
```

Use the same provider as the CoreEx domain. For a file-only integration, add `coreex-codegen` without `--refdata-enabled` or `--data-provider`; it then emits no `ref-data.yaml`.

---

## Infrastructure

<!-- #if has-data-provider -->
Start the containers before running the solution or any integration tests:

```bash
podman compose up -d   # Podman (preferred)
docker compose up -d   # Docker
```

| Container | Port(s) | Purpose |
|---|---|---|
<!-- #if implement-sqlserver -->
| `db-sql-server` | 1433 | SQL Server — domain schema and data |
<!-- #endif -->
<!-- #if implement-postgres -->
| `db-postgres` | 5432 | PostgreSQL — domain schema and data |
<!-- #endif -->
<!-- #if implement-cosmos -->
| `cosmos-emulator` | 8081 (HTTPS) | Azure Cosmos DB (vNext) emulator — domain database and containers |
<!-- #endif -->
| `redis-cache` | 6379 | Redis — FusionCache distributed backplane |
<!-- #if implement-servicebus -->
| `servicebus-emulator` | 5672 (AMQP), 5300 (mgmt) | Azure Service Bus emulator |
<!-- #endif -->
| `aspire-dashboard` | 18888 (UI), 4317 (OTLP) | OpenTelemetry traces and logs |

Stop and remove containers:

```bash
podman compose down
```

<!-- #else -->
This solution is a facade (no local database). Start Redis for caching and the dashboard for telemetry:

```bash
podman compose up -d
```

<!-- #endif -->
<!-- #if implement-cosmos -->
### Connection strings

The connection string is in each host's `appsettings.Development.json` under `ConnectionStrings:Cosmos` (the well-known local emulator account key). The database identifier is `domain-name-lower`:

```json
"ConnectionStrings": {
  "Cosmos": "AccountEndpoint=https://localhost:8081/;AccountKey=C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw=="
}
```

<!-- #endif -->
<!-- #if implement-sqlserver -->
### Connection strings

Connection strings are in each host's `appsettings.Development.json` under the `Aspire:` key hierarchy. The `Database` default:

```json
"Aspire": {
  "Microsoft": {
    "Data": {
      "SqlClient": {
        "ConnectionString": "Data Source=127.0.0.1,1433;Initial Catalog=domain-name;User id=sa;Password=yourStrong(!)Password;TrustServerCertificate=true"
      }
    }
  }
}
```

<!-- #endif -->
<!-- #if implement-postgres -->
### Connection strings

Connection strings are in each host's `appsettings.Development.json` under the `Aspire:` key hierarchy. The `Database` default:

```json
"Aspire": {
  "Npgsql": {
    "ConnectionString": "Server=127.0.0.1;Database=domain-name-lower;Username=postgres;Password=yourStrong#!Password"
  }
}
```

<!-- #endif -->
---

<!-- #if implement-cosmos -->
## Database

If the optional Database project has not been added yet, follow [Optional developer tools](#optional-developer-tools) first.

The Cosmos DB database and containers are provisioned (not migrated) from code, then seeded — required once on first run and after any container change:

```bash
dotnet run --project tools/app-name.Database -- All
```

| Command | Effect |
|---|---|
| `-- All` | Create the database and containers, then import the seed data |
| `-- DropAndAll` | Drop the database, then create, provision and seed it |
| `-- ResetAndData` | Empty the containers and re-import the seed data (the database must exist) |
| `--help` | List all commands and options |

Containers are declared in `tools/app-name.Database/Program.cs` (`ConfigureProvisionArgs`) and must match `src/app-name.Infrastructure/Repositories/domain-nameCosmosDb.cs`; seed data is in `tools/app-name.Database/Data/` (top-level key = container id).

<!-- #elif has-data-provider -->
## Database

Migrate and seed from the Database project directory — required once on first run and after any schema change:

```bash
cd tools/app-name.Database
dotnet run -- All
```

<!-- #if outbox-enabled -->
**CoreEx outbox migrations:** set `outbox: true` in the Database project's `dbex.yaml`. CoreEx.CodeGen generates the outbox/lease migration and six provider routines. If the migration is new, DbEx stops after CodeGen; rebuild the project to embed it, then rerun `dotnet run -- All` to apply and journal it before deploying the routines. Never edit an applied CoreEx migration; later table changes arrive as new timestamped scripts on package upgrade. Set `operations: true` to provision the asynchronous operations table in the same way.

<!-- #endif -->
| Command | Effect |
|---|---|
| `-- all` | Create schema, run migrations, seed reference data |
| `-- drop` | Drop and recreate the database |
| `-- reset` | Reset seed data only (schema stays) |
| `-- migrate` | Apply migrations without seeding |

See `tools/app-name.Database/Migrations/` for migration scripts and `tools/app-name.Database/Data/` for seed data.

<!-- #endif -->
<!-- #if (refdata-enabled && has-data-provider) -->
---

## Reference data code generation

If the optional CodeGen project has not been added yet, follow [Optional developer tools](#optional-developer-tools) first.

After editing `tools/app-name.CodeGen/ref-data.yaml`, regenerate the C# reference data layer from the CodeGen project directory:

```bash
cd tools/app-name.CodeGen
dotnet run
cd ../..
```

Commit the generated `*.g.cs` files alongside the `ref-data.yaml` changes. **Never edit generated files by hand** — they are overwritten on the next run.

> **Run this before your first `dotnet run`, not just after editing `ref-data.yaml`.** The scaffold's
> `ReferenceDataProvider` requires `IReferenceDataRepository`, which only gets a DI registration once CodeGen
> generates it. `dotnet build` succeeds either way, but starting a host with `ASPNETCORE_ENVIRONMENT=Development`
> (the default for IDE launch profiles) before CodeGen has ever run throws a DI-validation exception at startup.
>
> This also applies any time a **new API host is added to an existing solution** after CodeGen already ran:
> CodeGen only emits the reference-data controller into an `*.Api` project that exists at generation time — it
> silently skips it (logging a warning, not an error) for any API project added later. Re-run CodeGen after
> adding a host, not just after editing `ref-data.yaml`.

<!-- #endif -->
---

## Build and test

```bash
dotnet build
dotnet test
```

<!-- #if has-data-provider -->
Unit tests in `tests/app-name.Test.Unit` are fast and isolated — no infrastructure required. Integration tests (in host test projects) require the containers to be running and the database migrated.

<!-- #else -->
Unit tests in `tests/app-name.Test.Unit` are fast and isolated — no infrastructure required.

<!-- #endif -->
---

## Adding hosts

Use the CoreEx templates to add host projects into this solution:

```bash
dotnet new coreex-api       -n app-name.Api              -o .   # HTTP API + test project
dotnet new coreex-relay     -n app-name.Relay     -o .   # Outbox relay + test project
dotnet new coreex-subscribe -n app-name.Subscribe        -o .   # Event subscriber + test project
```

Each template adds the host project, its test project, and wires both into the solution file.

---

## Coding conventions

| Rule | Detail |
|---|---|
| **Line endings** | LF everywhere (enforced by `.gitattributes` + `.editorconfig`) |
| **Indentation** | 4 spaces (C#) · 2 spaces (JSON, YAML, XML, `*.csproj`) |
| **Nullable** | Enabled — nullable warnings are treated as errors; never suppress with `!` without justification |
| **`using` statements** | One `GlobalUsing.cs` per project — never in individual source files |
| **Namespaces** | File-scoped only: `namespace Foo.Bar;` |
| **Private fields** | Prefixed `_camelCase` |
| **Generated files** | Never edit `*.g.cs`, `*.g.sql`, `*.g.pgsql` — re-run the owning generator |
| **ConfigureAwait** | Always `.ConfigureAwait(false)` in service and repository code |

Full rules are in `.editorconfig`. AI-oriented guidance is in `AGENTS.md`.
