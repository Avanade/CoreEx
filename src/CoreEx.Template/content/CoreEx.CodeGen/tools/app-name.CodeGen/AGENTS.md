# app-name.CodeGen

This is a non-packable, design-time CoreEx.CodeGen console. It does not reference or deploy with a runtime host. Package versions follow the repository's effective central/inline policy.

When adding this project to an existing CoreEx domain that uses SQL Server, PostgreSQL or Cosmos, pass `--refdata-enabled true` and the domain's `--data-provider` to include a `ref-data.yaml` definition. With `--data-provider None` (the default) the template never emits `ref-data.yaml`, even with `--refdata-enabled true`, because the generated reference-data layer needs a repository; such a domain supplies its own `IReferenceDataProvider` instead. Without a reference-data definition, the project is a file-generation-only console with no database or reference-data scaffold.

Use `/coreex-file` for checked-in top-level `*-file.yaml` definitions. Their `runtimeProjectPath` targets an existing project referencing CoreEx.IO and CoreEx.Validation; it does not require a database, reference data or new business-layer projects. Generation owns `.g.cs` output; handwritten handler starters are create-only and must be preserved.

Run commands from this project directory, because `dotnet run --project` does not change the working directory used for definition discovery:

```powershell
dotnet run -- file --validate
dotnet run -- file
dotnet run -- file --expect-no-changes
```

Run `dotnet run -- file --expect-no-changes` (and `dotnet run -- refdata --expect-no-changes` once `ref-data.yaml` exists) in CI as the drift gate: it fails when committed generated output no longer matches the tooling version, for example after a CoreEx upgrade without regeneration.

The console's unchanged default command is RefData and requires an authored `ref-data.yaml`. No dummy definition is supplied. Do not run bare `dotnet run` expecting File generation, and do not claim an empty console proves a file integration.
