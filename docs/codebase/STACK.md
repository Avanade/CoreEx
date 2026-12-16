# Technology Stack

## Core Sections (Required)

### 1) Runtime Summary

| Area | Value | Evidence |
|------|-------|----------|
| Primary language | C# | src/Directory.Build.props; CoreEx.sln |
| Runtime + version | Libraries target .NET 10–11; Aspire and Functions runtime examples use .NET 10; the generator targets .NET Standard 2.0. Use the .NET 11 SDK for a full build. | src/Directory.Build.props; samples/aspire/Contoso.Aspire/Contoso.Aspire.csproj; tests/CoreEx.Azure.Functions.TestApp/CoreEx.Azure.Functions.TestApp.csproj; gen/CoreEx.Generator/CoreEx.Generator.csproj |
| Package manager | NuGet with Central Package Management | Directory.Packages.props |
| Module/build system | MSBuild project/solution build with SDK-style .csproj files | CoreEx.sln; src/CoreEx/CoreEx.csproj |

### 2) Production Frameworks and Dependencies

| Dependency | Version | Role in system | Evidence |
|------------|---------|----------------|----------|
| ASP.NET Core + NSwag | ASP.NET Core follows the target framework; NSwag 14.7.1 | Web API hosting, controllers and OpenAPI generation | src/CoreEx.AspNetCore/CoreEx.AspNetCore.csproj; samples/src/Contoso.Products.Api/Program.cs |
| Entity Framework Core | 8.0.34 / 9.0.23 / 10.0.16 / 10.0.16 in target order | Shopping and Products persistence. .NET 11 uses the EF Core and Npgsql provider 10.x lines. | Directory.Packages.props |
| Microsoft.Data.SqlClient / Azure Cosmos SDK | 7.1.1 / 3.63.2 | Shopping uses SQL Server; Customers uses the Cosmos SDK directly, without EF Core | samples/src/Contoso.Shopping.Infrastructure; samples/src/Contoso.Customers.Infrastructure |
| Aspire | AppHost SDK 13.6.5; client integrations 13.6.5 | Test and local orchestration; client wiring for Service Bus, databases, Redis and Blob Storage | Directory.Packages.props; samples/aspire/Contoso.Aspire/Contoso.Aspire.csproj |
| OpenTelemetry | 1.19.x | Tracing and OTLP export | Directory.Packages.props; samples/src/Contoso.Products.Api/Program.cs |
| FusionCache / StackExchange.Redis | 2.9.0 / 2.10.1 | FusionCache with Redis backplane for ordinary caching; separate CoreEx.Redis coordination and idempotency | src/CoreEx.Caching.FusionCache; src/CoreEx.Redis |
| CloudNative.CloudEvents.SystemTextJson | 2.9.0 | CloudEvent interoperability | Directory.Packages.props |
| Microsoft.DurableTask.* | 1.26.0 | Order workflow sample orchestration and worker runtime | samples/src/Contoso.Order.Workflow.Worker/Program.cs |
| DbEx.SqlServer / DbEx.Postgres / YamlDotNet | 3.6.0 / 3.6.0 / 18.1.1 | Relational migration and seeding; CoreEx.CodeGen supplies EF templates and outbox/operations migrations | Directory.Packages.props; samples/src/Contoso.Products.Database/Program.cs |

[Directory.Packages.props](../../Directory.Packages.props) is the source of truth for exact package versions, including target-specific dependencies.

### 3) Development Toolchain

| Tool | Purpose | Evidence |
|------|---------|----------|
| NUnit | Test framework | Directory.Packages.props; tests/CoreEx.Test.Unit/CoreEx.Test.Unit.csproj |
| AwesomeAssertions | Assertions | Directory.Packages.props; tests/CoreEx.Test.Unit/CoreEx.Test.Unit.csproj |
| coverlet.collector | Test coverage collection | Directory.Packages.props; tests/CoreEx.Test.Unit/CoreEx.Test.Unit.csproj |
| UnitTestEx | API and integration-style test helpers; NUnit is detected automatically | Directory.Packages.props; samples/tests/Contoso.Products.Test.Api/Contoso.Products.Test.Api.csproj |
| CoreEx.Generator | Roslyn analyzer/source generator packaged as an analyzer | gen/CoreEx.Generator/CoreEx.Generator.csproj; tests/CoreEx.Test.Unit/CoreEx.Test.Unit.csproj |
| .editorconfig | Formatting baseline | .editorconfig |

### 4) Key Commands

```bash
dotnet build CoreEx.sln
dotnet test CoreEx.sln
dotnet run --project samples/aspire/Contoso.Aspire
dotnet test CoreEx.Samples.Test.E2E.slnf   # Aspire end-to-end tests (net10.0)
docker compose up -d
```

### 5) Environment and Config

- Configuration comes from sample appsettings, Compose, the Service Bus emulator configuration, central MSBuild props and host-specific overrides. See [local setup](../../samples/docs/local-dev.md) for connection names, ports and startup order.
- Products uses PostgreSQL, Shopping uses SQL Server and Customers uses Cosmos DB. Start the infrastructure required by the host or test before running it; the full sample topology also uses Redis and the Service Bus and Durable Task Scheduler emulators.

### 6) Evidence

- Directory.Packages.props
- src/Directory.Build.props
- CoreEx.sln
- src/CoreEx/CoreEx.csproj
- src/CoreEx.Database.SqlServer/CoreEx.Database.SqlServer.csproj
- src/CoreEx.Azure.Messaging.ServiceBus/CoreEx.Azure.Messaging.ServiceBus.csproj
- src/CoreEx.Caching.FusionCache/CoreEx.Caching.FusionCache.csproj
- samples/aspire/Contoso.Aspire/Contoso.Aspire.csproj
- samples/src/Contoso.Products.Api/Program.cs
- samples/src/Contoso.Shopping.Api/Program.cs
- samples/src/Contoso.Order.Workflow.Worker/Program.cs
- docker-compose.yml
