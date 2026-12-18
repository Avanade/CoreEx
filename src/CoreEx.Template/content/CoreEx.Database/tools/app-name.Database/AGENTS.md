# app-name.Database

Provider-specific database utilities for the `domain-name` domain. Add this project after `coreex` with `dotnet new coreex-database -n app-name.Database --data-provider <SqlServer|Postgres|Cosmos>`.

Relational providers use DbEx migrations, seed data, and CoreEx database code generation. Cosmos uses `CosmosDbConsole` to provision the database and containers and import seed data. Keep container declarations aligned with `src/solution-name.Infrastructure/Repositories/domain-nameCosmosDb.cs`.

Run relational migrations from this project directory with `dotnet run -- All`. For Cosmos, use `dotnet run -- All`; see `Program.cs` and `--help` for the provisioning commands. Never edit generated database code or applied migrations directly.
