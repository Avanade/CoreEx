# Testing Patterns

## Core Sections (Required)

### 1) Test Stack and Commands

- Primary test framework: NUnit 4.6.1. UnitTestEx 7 detects NUnit; test projects reference `UnitTestEx` rather than `UnitTestEx.NUnit`.
- Assertions and fixtures: AwesomeAssertions, UnitTestEx, UnitTestEx.Aspire, UnitTestEx.Azure.Functions, WireMock.Net (Aspire MockHost), and [sample test helpers](../../samples/docs/testing.md).
- Commands:

```bash
dotnet test CoreEx.sln
dotnet test tests/CoreEx.Test.Unit/CoreEx.Test.Unit.csproj
dotnet test samples/tests/Contoso.Products.Test.Api/Contoso.Products.Test.Api.csproj
dotnet test CoreEx.Samples.Test.E2E.slnf   # Aspire end-to-end (net10.0; requires the docker-compose infrastructure images)
dotnet test CoreEx.Core.Test.Parallel.slnf --collect "XPlat Code Coverage" --results-directory coverage/core-unit
```

### 2) Test Layout

- Reusable library and Functions invocation tests live under `tests/`; framework host/runtime proofs live under `tests/aspire/`. Sample unit, API, relay, subscriber and common test-data projects live under `samples/tests/`, with automated cross-host tests under `samples/aspire/`.
- Naming convention: project names end in .Test.Unit, .Test.Api, .Test.Subscribe, .Test.Relay, or .Test.Common; files end in Tests.cs or split a suite into partial files like ProductMutateTests.Create.cs.
- Setup files and where they run: sample integration projects copy appsettings.unittest.json, embed Resources/**/*, and keep shared YAML test data in *.Test.Common projects; sample README describes OneTimeSetUp database migration, cache clearing, event capture, and HTTP client replacement.

### 3) Test Scope Matrix

| Scope | Covered? | Typical target | Notes |
|-------|----------|----------------|-------|
| Unit | yes | CoreEx library primitives and sample validators/domain behavior | tests/CoreEx.Test.Unit and Contoso.Products.Test.Unit are present |
| Integration | yes | Sample APIs, subscriber hosts, and relay hosts | Contoso.Products.Test.Api, Contoso.Shopping.Test.Api, Contoso.Products.Test.Subscribe, and Contoso.Products.Test.Relay are present |
| E2E | yes | Real local host wiring for Contoso, tracked operations and Azure Functions | Aspire tests use `WithAspireTester` and real local infrastructure/emulators. Contoso stubs external HTTP via MockHost. Functions Blob runtime tests simulate the notification, not cloud Event Grid delivery. |

### 4) Mocking and Isolation Strategy

- Main mocking approach: UnitTestEx tester base classes drive HTTP and generic tests; sample tests wrap outbox/service bus publishers and replace downstream HTTP clients with mocks.
- Sample integration setup provisions and reseeds its database, clears applicable cache state, and captures emitted events. Intra-domain tests mock downstream HTTP; cross-domain Aspire tests use the real domain hosts.

### 5) Coverage and Quality Signals

- [CI](../../.github/workflows/CI.yml) collects Cobertura from core unit, per-framework core infrastructure, and sample tests. ReportGenerator merges these into the `coverage-report` artifact (HTML, Cobertura and badges); the workflow does not enforce a percentage threshold.
- Aspire and Functions runtime jobs publish test results separately. Run [local infrastructure](../../samples/docs/local-dev.md) before running tests that need real backing services.

### 6) Evidence

- Directory.Packages.props
- tests/CoreEx.Test.Unit/CoreEx.Test.Unit.csproj
- tests/CoreEx.Test.Unit/ExceptionTests.cs
- samples/tests/Contoso.Products.Test.Api/Contoso.Products.Test.Api.csproj
- samples/tests/Contoso.Products.Test.Api/ProductMutateTests.Create.cs
- samples/tests/Contoso.E2E.Runner/Contoso.E2E.Runner.csproj
- samples/tests/Contoso.E2E.Runner/appsettings.json
- samples/aspire/Contoso.Test.Aspire/E2ETest.cs
- samples/README.md
