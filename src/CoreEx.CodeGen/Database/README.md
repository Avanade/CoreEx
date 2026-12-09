# Relational database tooling

`CoreEx.CodeGen` extends DbEx's relational `*.Database` code generation with CoreEx's EF model templates, outbox and asynchronous operations migrations, and the six outbox stored procedures or functions. DbEx remains the generic migration and code-generation tool, and Cosmos provisioning is unchanged.

## Configuration

Reference `CoreEx.CodeGen` at the same version as the CoreEx runtime packages in every relational Database project. Register it in `ConfigureMigrationArgs` with `AddCoreExAssemblies<Program>()`, which adds the required CoreEx assemblies (an internal detail that may change between releases) followed by the application assembly so its resources take precedence; `AddCoreExAssemblies()` followed by `AddAssembly<Program>()` is equivalent. This makes CoreEx's EF templates and migration generators available, while feature enablement remains in `dbex.yaml`:

```csharp
args.AddCoreExAssemblies<Program>();
```

Set the feature switches in `dbex.yaml`. DbEx defaults the root `schema` from the domain name using provider-specific casing; set it explicitly only to override that convention. `outboxSchema` and `operationsSchema` default to the resolved root schema and can place infrastructure tables in separate schemas. Table names use provider defaults unless explicitly overridden:

```yaml
schema: products
outbox: true
outboxSchema: coreex
operations: true
operationsSchema: coreex
```

When omitted, each feature schema uses the root `schema` value. The outbox defaults to `Outbox` for SQL Server and `outbox` for PostgreSQL; the operations table defaults to `Operation` for SQL Server and `operation` for PostgreSQL. Override schemas or names only when the runtime store or an existing database requires a non-default value, and keep the migration values aligned with runtime configuration. All configured schema and table names must be simple SQL identifiers. `outbox: false` or omission disables both outbox migrations and routine generation; `operations: false` or omission disables the operations migration.

The full `dbex.yaml` configuration reference, covering the CoreEx settings plus the inherited DbEx settings, is generated from the configuration classes: [`CodeGeneration`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.CodeGen/Database/docs/CodeGeneration.md), [`Table`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.CodeGen/Database/docs/Table.md) and [`Column`](https://github.com/Avanade/CoreEx/blob/main/src/CoreEx.CodeGen/Database/docs/Column.md). Installed AI bundles include them alongside this guide in `/.github/docs/coreex/database/`, with the YAML schema in `/.github/docs/coreex/schema/coreex-dbex.json`.

## Generation and migration lifecycle

Run `dotnet run -- All` from the Database project. DbEx executes its normal `Create` and `Migrate` phases before CodeGen. If CodeGen writes a new CoreEx migration into `Migrations/`, DbEx stops the command and reports that the migration has not yet been applied. Rerunning without a rebuild fails during `Migrate`: DbEx lists on-disk migrations missing from the embedded resources and does not execute them from disk. Rebuild the Database project to embed the new file, then run `dotnet run -- All` again. This applies and journals it during `Migrate`, CodeGen skips regenerating it through OnRamp's gen-once pattern, and `Schema` deploys the outbox routines.

CoreEx migration files use the ordinary UTC timestamp plus a descriptive suffix, for example `20261208-150000-coreex-create-outbox-tables.pgsql`. They are generated once and must remain immutable after application. A later CoreEx table or index change is delivered as a distinct migration template with its own descriptive suffix and gen-once pattern; the timestamp orders it after earlier scripts without a version number in the filename.

The create migrations are idempotent so they can coexist with previously exported outbox/operations migrations: SQL Server checks for each schema/table/index, and PostgreSQL uses `IF NOT EXISTS`. If a legacy installation used a non-default table name, specify that name in `dbex.yaml`; CoreEx no longer attempts to resolve or infer names from old migration filenames. Changes to the configured schema or name after provisioning require an explicit migration and matching runtime store configuration.

## Outbox routines

Setting `outbox: true` also generates the six SQL Server procedures or PostgreSQL functions under `Schema/`. DbEx deploys them in the `Schema` phase. The generated routines are definition-only, so DbEx can skip that phase on unchanged reruns when the other schema scripts are also eligible. Use `dotnet run -- Schema --force-schema` to redeploy unchanged definitions, for example after schema changes made outside DbEx. `outboxName` and `outboxSchema` are used consistently for the table migration and routine names; `outboxSchema` defaults to the root `schema`.

A local `Scripts/Database.yaml` must inherit `Database.yaml` to retain the CoreEx and provider generators. A replacement script without inheritance deliberately replaces that pipeline. Filesystem overrides resolve from the process working directory, not merely `--project` or the output-directory option.

## Existing applications

Keep existing outbox and operations migrations in the application so DbEx's journal remains intact. On the first upgraded run, CodeGen creates the new convention-based CoreEx migration; after rebuild, DbEx executes it after the legacy timestamped script. The CoreEx migration sees that the table already exists and skips its creation, then gets journaled under its own migration name. Existing installations with non-default table or schema names should set the matching `outboxName` / `outboxSchema` or `operationsName` / `operationsSchema` values explicitly.

Do not delete the old migration from an application until all deployed environments have applied and journaled the new CoreEx migration. Applications with a non-standard table shape must retain their custom migrations and should not enable the matching CoreEx migration unless the default SQL is compatible.
