# Aspire & End-to-End

## Overview

[.NET Aspire](https://learn.microsoft.com/en-us/dotnet/aspire/get-started/aspire-overview) is the local orchestration layer for the Contoso samples. It starts and manages all domain hosts simultaneously as a single distributed application, wires their OpenTelemetry signals into a central dashboard, and exposes health, log, trace, and metric views across every process in one place.

Aspire is the required foundation for any activity that involves **cross-domain interaction** — because that interaction only exists when all hosts are running together. The intra-domain host tests (`*.Test.Api`, `*.Test.Subscribe`, `*.Test.Relay`) run in isolation and do not need Aspire; the E2E Runner does.

---

## What Aspire orchestrates

The `Contoso.Aspire` AppHost (`samples/aspire/Contoso.Aspire/AppHost.cs`) registers all six Products/Shopping hosts, the Customers API and Cosmos relay, the four Orders hosts (API, Relay, Subscribe and Durable Task Orchestrator), and a WireMock.Net stub host:

| Resource name | Host project | Endpoints exposed |
|---|---|---|
| `mock-host` | `Contoso.Aspire.MockHost` | WireMock.Net stub server (see [MockHost](#mockhost-stubbing-external-dependencies) below) |
| `customers-api` | `Contoso.Customers.Api` | HTTP + `/health/ready/detailed` (called by `shopping-api` and `shopping-subscribe`) |
| `customers-relay` | `Contoso.Customers.Relay` | Cosmos + Service Bus; HTTP + `/health/ready/detailed` + hosted-service controls |
| `products-api` | `Contoso.Products.Api` | HTTP + `/health/ready/detailed` |
| `products-relay` | `Contoso.Products.Relay` | HTTP + `/health/ready/detailed` + hosted-service controls |
| `products-subscribe` | `Contoso.Products.Subscribe` | HTTP + `/health/ready/detailed` + hosted-service controls |
| `shopping-api` | `Contoso.Shopping.Api` | HTTP + `/health/ready/detailed` |
| `contoso-mcp` | `Contoso.Mcp` | Streamable HTTP MCP at `/mcp` + `/health` (Products and Shopping API calls) |
| `shopping-relay` | `Contoso.Shopping.Relay` | HTTP + `/health/ready/detailed` + hosted-service controls |
| `shopping-subscribe` | `Contoso.Shopping.Subscribe` | HTTP + `/health/ready/detailed` + hosted-service controls |
| `orders-api` | `Contoso.Orders.Api` | HTTP + `/health/ready/detailed` |
| `orders-relay` | `Contoso.Orders.Relay` | HTTP + `/health/ready/detailed` + hosted-service controls |
| `orders-subscribe` | `Contoso.Orders.Subscribe` | HTTP + `/health/ready/detailed` + hosted-service controls (`contoso-orders` command queue) |
| `orders-orchestrator` | `Contoso.Orders.Orchestrator` | Durable Task worker; HTTP + `/health/ready/detailed` + DTS Dashboard link |

The `/health/ready/detailed` links work because each host's `appsettings.Development.json` sets `CoreEx:AspNetCore:HealthChecks:AreDetailedEndpointsEnabled` and `CoreEx:AspNetCore:HealthChecks:AllowAnonymousInDevelopment` to `true`. Detailed endpoints are disabled by default as they expose the full health report; when enabled they require authorization unless anonymous access is allowed within the `Development` environment. Outside Development only the basic `/health/live`, `/health/startup` and `/health/ready` probes are mapped. See the [configuration reference](../../docs/configuration.md#aspnet-core-endpoints).

The `AddEndpoints(...)`/`AddHostedServiceSupport()`/`DisableHttpCertificateValidation()`/`AddMockHostProject<...>(...)` calls used to wire up the resources above are extension methods on `IDistributedApplicationBuilder`/`IResourceBuilder<ProjectResource>` provided by the `CoreEx.UnitTesting` package's Aspire support (`<Using Include="UnitTestEx.Aspire" />` in `Contoso.Aspire.csproj`) — there is no local `Extensions.cs`.

`AddExternalConnectionString(...)` is also provided by `CoreEx.UnitTesting` (`UnitTestEx` namespace), in `UnitTestExExtensions.Aspire.cs`; AppHosts should not maintain their own copies.

Hosted-service resources (outbox relays and subscribers) also get **Pause all services** and **Resume all services** commands surfaced as buttons in the Aspire Dashboard, backed by the `/hosted-services/all/pause` and `/hosted-services/all/resume` management endpoints. This allows controlled simulation of relay downtime or subscriber lag without restarting the process.

Customers API uses Cosmos DB and Redis-backed FusionCache (L1 memory, L2 Redis, and a Redis backplane), matching the relational APIs' caching configuration. Its readiness check probes both Cosmos and Redis. The API enables `Azure.Experimental.EnableActivitySource` in its runtime configuration so Cosmos SDK operations appear as dependency spans; missing spans do not imply that readiness skipped the database check. Shopping and Orders use SQL Server, while Products uses PostgreSQL; dashboard peer labels are inferred from endpoint attributes, not from the domain's database provider.

External infrastructure is represented by visible **connection-string resources** (`Postgres`, `SqlServer`, `redis`, `ServiceBus`, `Cosmos`, and `DurableTaskScheduler`), so the Graph view includes these nodes and their host dependencies. Each wraps a secret parameter backed by the existing `ConnectionStrings` configuration; parameters alone are excluded from Aspire 13.5.4's Graph and Table views. Compose still owns the actual infrastructure processes, and host readiness checks remain responsible for probing them; a running connection-string resource only means its configuration resolved. Cosmos additionally exposes the configured `AccountEndpoint` as a resource URL because the dashboard's connection-string parser does not recognise that key, preventing correct HTTP peer attribution otherwise.

### MockHost — stubbing external dependencies

`Contoso.Aspire.MockHost` (`samples/aspire/Contoso.Aspire.MockHost/Program.cs`) is a plain console host that starts a [WireMock.Net](https://github.com/WireMock-Net/WireMock.Net) server and keeps it running for the lifetime of the AppHost:

```csharp
await WireMockConsole.RunAsync(settings => WireMockServer.Start(settings));
```

`WireMockConsole.RunAsync` (from `UnitTestEx.Aspire`) wires up graceful shutdown and console logging around the server; `WireMockServer.Start(settings)` is WireMock.Net's own entry point. It is registered in `AppHost.cs` via `builder.AddMockHostProject<Projects.Contoso_Aspire_MockHost>("mock-host")` so it shows up as a normal resource in the dashboard. It stubs *third-party* HTTP dependencies (something outside the AppHost, unlike Products/Shopping which are real intra-repo domains): `shopping-subscribe` is pointed at it for SendGrid, and the Orders Orchestrator's payment client is pointed at it for authorize/capture/void. `Contoso.Test.Aspire` registers the routes in `OnAfterStartAsync` with `app.HttpMock("mock-host", "http").Request(...)`. The Orders capture and void tests instead use the shared `PaymentGatewayMock.MockPaymentLifecycleAsync` (in `Contoso.Orders.Test.Common`), a UnitTestEx stateful scenario (authorized → captured or voided) that the in-memory `Contoso.Orders.Test.Orchestrator` tests also use; see the `coreex-aspire` skill's stateful lifecycle guidance. Domains that *are* in the AppHost are called for real via `WithReference` — never stub those.

---

## Starting Aspire

### Prerequisites

Before starting Aspire, infrastructure containers must be running:

```bash
podman compose -f docker-compose.yml up -d
```

And databases must have been migrated and seeded at least once (see [tooling.md — Database Management](tooling.md#database-management-database)):

```bash
dotnet run --project samples/src/Contoso.Products.Database -- all
dotnet run --project samples/src/Contoso.Shopping.Database -- all
dotnet run --project samples/src/Contoso.Customers.Database -f net10.0 -- All
```

### Start all hosts

```bash
# From repo root — using the Aspire CLI
aspire run

# Or using dotnet run directly
dotnet run --project samples/aspire/Contoso.Aspire
```

Both commands start the AppHost, which in turn launches all registered projects as child processes. The Aspire Dashboard opens automatically in the browser.

### Contoso MCP demo

`Contoso.Mcp` is a local-development sample: it has no authentication and must not be exposed to an untrusted network. It is a cross-domain HTTP facade over the real Products and Shopping APIs. Aspire wires both API references through service discovery; it does not add MCP endpoints to either domain API. The server uses stateless Streamable HTTP at `/mcp` (not stdio). Copy the `contoso-mcp` HTTP endpoint from the Aspire Dashboard and append `/mcp`; the port can vary between runs.

The tools support product search/detail and the complete basket lifecycle: list/create baskets, read a basket, add/update/remove items, apply `SAVE10`, update the shipping address, and checkout. Successful calls return typed structured data with a tool output schema; errors are reported as MCP tool errors, not success-shaped strings. The ordinary development database seed does not include customer or product test data. For an interactive basket demo, explicitly run the E2E Runner's **Database Migration and Base Data Refresh** followed by **Data Seeding for E2E Testing**. The [shared demo bootstrap](#shared-demo-catalog-bootstrap) loads the expanded catalog, synchronizes Shopping and prepares real-model search; the full setup also seeds Customers (including `16.ToGuid()` with an address). Review the destructive-reset cautions below first. Basket creation requires an existing Customers-domain ID. Checkout is consequential: it reserves stock and triggers asynchronous confirmation through the existing outbox, relay, Service Bus, and Products subscriber.

To connect GitHub Copilot CLI while Aspire is running, register that endpoint from a terminal:

```powershell
copilot mcp add --transport http coreex-contoso "http://localhost:<contoso-mcp-port>/mcp"
```

Replace the URL with the `contoso-mcp` HTTP URL shown in the dashboard, including `/mcp`. In Copilot CLI, use `/mcp` to see the connected server and its tools. After completing the E2E setup above, ask it to search for a product, create a basket for customer `16.ToGuid()`, add an item, and inspect the basket. Treat checkout as a separate explicit step because it changes inventory and starts asynchronous processing. When finished, remove the connection with `copilot mcp remove coreex-contoso`.

For protocol-level testing without Copilot CLI, run `npx @modelcontextprotocol/inspector`, choose Streamable HTTP, and enter the same `/mcp` URL. The Aspire E2E test exercises discovery and every lifecycle tool through the MCP client SDK:

```powershell
dotnet test samples/aspire/Contoso.Test.Aspire --filter "FullyQualifiedName~Contoso_Mcp_FullBasketLifecycle"
```

This sample and test validate the local HTTP server and MCP protocol flow; they do not establish compatibility with Copilot App Sessions or provide a stdio transport.

### Aspire Dashboard

The dashboard (default: `http://localhost:15174`) provides:

- **Resources** — live status, health endpoint results, and URLs for every host.
- **Console logs** — per-resource structured log stream.
- **Structured logs** — searchable across all resources by severity, trace ID, or message content.
- **Traces** — distributed trace views showing cross-domain request flows (e.g. Shopping checkout → Products inventory reserve, then the async reservation confirm path).
- **Metrics** — runtime and custom metrics per resource.

The hosted-service command buttons (Pause / Resume) are also surfaced here, making it easy to pause the outbox relay on one domain and observe the effect on the other.

---

## Contoso.Test.Aspire — automated smoke test

`Contoso.Test.Aspire` (`samples/aspire/Contoso.Test.Aspire/E2ETest.cs`) is an NUnit project that provides an **automated, CI-friendly** counterpart to the interactive E2E Runner described below. Unlike the E2E Runner, it does not require Aspire to already be running — its single test class derives from `WithAspireTester<Projects.Contoso_Aspire>` (from `CoreEx.UnitTesting`'s Aspire support), which starts the whole `Contoso.Aspire` AppHost itself for the duration of the test run.

Its `OnBeforeStartAsync` override migrates and seeds the Products (PostgreSQL), Shopping and Orders (SQL Server), and Customers (Cosmos DB) databases, clears Redis, and resets Service Bus to the topology defined in the `ServiceBus` class. `OnAfterStartAsync` waits for the relevant hosts and registers the local SendGrid and payment-gateway stubs. The basket-lifecycle test covers checkout, async inventory confirmation, and the stubbed SendGrid email. `Contoso_Mcp_FullBasketLifecycle` drives the same lifecycle through the cross-domain MCP facade and verifies structured outputs and their schemas.

The [Orders saga](https://github.com/Avanade/CoreEx/blob/main/docs/orchestration.md#project-layout) starts after checkout has already reserved stock. The tests verify that dispatch produces a deferred reply and payment capture, payment decline cancels the order and releases or reverses the checkout reservation, and warehouse cancellation after authorization also voids the payment. The capture-failure test observes `paymentcapturefailed` on a test-only subscription and verifies that the order stays dispatched with its tracking number.

Asynchronous effects are awaited with UnitTestEx `Test.EventuallyAsync`. Inventory confirmation uses bounded one-second polling to accommodate relay contention and lease recovery on slower CI runners; failure messages identify the last observed state and expected message path.

Run just the Orders end-to-end paths with:

```bash
dotnet test samples/aspire/Contoso.Test.Aspire --framework net10.0 --filter "FullyQualifiedName~Orders_Checkout"
```

`Customers_Api_Outbox_Relay_PublishesEvents` additionally drives customer create/update/delete and reference-data create/update/activate/deactivate/delete through the real Customers API. It receives the resulting events on the isolated, session-enabled `customers-relay` subscription using the Service Bus SDK and the AppHost's resolved connection string. Bounded polling correlates messages to this test's entity identifiers and event types; it does not drain Products/Shopping subscriptions or assume exactly-once delivery. No Customers subscriber or replication flow is introduced.

Use `Contoso.Test.Aspire` when you want a single deterministic pass/fail signal (e.g. in CI, or as a quick local smoke test after a change) — `dotnet test samples/aspire/Contoso.Test.Aspire`. Use the E2E Runner (below) when you want to explore interactively, run load simulations, or watch traces build up live in the Aspire Dashboard against a long-running AppHost.

---

## The Aspire + E2E pairing

Aspire provides the running environment; the **E2E Runner** provides the workload.

```
  ┌─────────────────────────────────────────────────────────────┐
  │  Aspire (running)                                           │
  │  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐       │
  │  │ Products API │  │Products Relay│  │Products Sub  │  ...  │
  │  └──────┬───────┘  └──────────────┘  └──────┬───────┘       │
  │         │  (real HTTP + Service Bus + DB)    │              │
  │  ┌──────┴───────┐  ┌──────────────┐  ┌──────┴───────┐       │
  │  │ Shopping API │  │Shopping Relay│  │Shopping Sub  │  ...  │
  │  └──────────────┘  └──────────────┘  └──────────────┘       │
  └──────────────────────────┬──────────────────────────────────┘
                             │  real HTTP calls
                    ┌────────┴────────┐
                    │  E2E Runner     │
                    │  (workload)     │
                    └─────────────────┘
```

The E2E Runner calls the live APIs over real HTTP. No mocks. Cross-domain flows execute fully: Shopping checkout calls Products inventory, the outbox relay forwards events to Service Bus, the subscriber processes them, state is updated. The Aspire Dashboard shows the full distributed trace of each operation.

---

## E2E Runner

`Contoso.E2E.Runner` is a single-target .NET 10 interactive console application (`samples/tests/Contoso.E2E.Runner`) that drives cross-domain scenarios against the running APIs. It stays with the sample tests, but explicitly clears inherited multi-targeting like the Aspire tests, avoiding older-framework dependency-version conflicts. It serves two purposes:

1. **Functional validation** — verify that the end-to-end flows work correctly against real infrastructure, catching issues that intra-domain tests cannot (network timeouts, Service Bus lag, cross-domain state consistency).
2. **Load simulation** — run all scenarios in parallel workers to exercise the system under realistic concurrency, surfacing performance issues and race conditions.

### Starting the runner

From the repo root:

```bash
dotnet run --project samples/tests/Contoso.E2E.Runner
```

On startup, the runner checks `/health/ready` on all APIs and displays their status. Press `ESC` to skip the health check if a domain is intentionally down.

### Configuration

Default endpoints and simulation parameters are defined in the runner's `appsettings.json` (copied as `e2e-settings.json`); Products embedding defaults are linked from its API's development settings as `products-settings.json`. Both files are resolved relative to the executable, not the current directory. Override with environment variables using `__` as the separator:

```bash
E2E__Products__BaseAddress=https://localhost:7200
E2E__Shopping__BaseAddress=https://localhost:7219
```

Per-scenario simulation parallelism and delay bounds are also configurable:

```json
"Simulations": {
  "Shopping-Basket": {
    "Parallelism": 3,
    "MinDelayMilliseconds": 250,
    "MaxDelayMilliseconds": 750
  }
}
```

### Interactive Product Search

The Aspire demo selects **Hybrid** search for both Products API and Products Subscribe. Set `Products:Search:Mode` on the AppHost to override this with `Semantic` or `FullText`; the same setting is forwarded to both hosts. Standalone hosts retain their existing Semantic default. After restarting with a different mode, exit and re-enter the runner's Product Search operation to refresh its session-cached mode.

Select **Interactive operations → Product Search** to search the configured Products REST API. Enter search text to request `/api/products?$search=<URL-encoded text>&$take=10`. Results appear in server rank order with **Rank**, **SKU**, **Product (Text)** and **Price (USD)** columns, without repeating the entered text. The runner reads the server's **Semantic**, **FullText** or **Hybrid** mode from `/api/products/$query` on the first search and caches it until returning to the menu; re-enter Product Search to refresh the displayed mode after changing server configuration. Failed schema lookups are retried on the next search. This lookup discovers the configured mode, not products, and never overrides it. Loading messages identify mode discovery and search; the result summary shows mode, returned rows and total elapsed time including any schema lookup and response decoding. No total-match count is requested or inferred (Hybrid uses bounded candidate pools).

Enter another query to repeat, or submit blank input or `/back` to return to the main menu. **Ctrl+C** cancels the operation, including an in-flight HTTP request, and returns to the menu. Only Products needs to be available: this operation is not gated on Shopping or the other APIs. API, schema, timeout and model/index readiness failures are displayed explicitly; there is no fallback, implicit reset, seeding or index rebuild. Prepare the demo catalog separately if needed, observing the reset cautions below. Product Search is not a scenario and is never included in **Run all scenarios as simulation** or automated scenario discovery.

### Scenarios

#### Set-Up (run once)

| Scenario | What it does |
|---|---|
| Database Migration and Base Data Refresh | Resets/migrates Products and Shopping, loads the shared demo catalog, syncs Shopping through its adapter before baskets, and rebuilds/verifies both search projections. Also resets/provisions Customers and Orders using their existing domain setup. |
| Data Seeding for E2E Testing | Calls `POST /api/inventory/adjust` to set on-hand quantity to 1 000 units for every active, stocked product. Required before basket scenarios to ensure stock is available. |

#### Functional scenarios (repeatable)

| Scenario | Cross-domain? | What it exercises |
|---|---|---|
| Product Query Lifecycle | No | Queries products with randomised filters (category, brand, text). |
| Product Update Lifecycle | No | Fetches a random product, toggles a description suffix, PUTs the update. |
| Product Quantity Lifecycle | No | Queries on-hand inventory for a random product. |
| Shopping Basket Lifecycle | **Yes** | Creates a basket, adds 1–4 random items, optionally applies the `SAVE10` coupon, checks out. Triggers the full cross-domain flow: synchronous inventory reservation (Shopping → Products HTTP), transactional outbox publish, relay forwarding, and async reservation confirmation (Service Bus → Products Subscribe). |
| Warehouse Shipment Fulfilment | **Yes** | Picks a random pending Products shipment (requested by Orders after payment authorization) and dispatches it, or cancels it ~10% of the time. Dispatch commits a deferred reply via the outbox; Orders records dispatch before attempting payment capture. Cancellation voids the authorization, releases or reverses the checkout reservation, and cancels the order. Run alongside Shopping Basket Lifecycle so shipments keep arriving. |

Shopping Basket Lifecycle exercises checkout and supplies the orders. Run it with Warehouse Shipment Fulfilment to exercise the post-checkout saga through dispatch or cancellation.

### Shared demo catalog bootstrap

Setup reports each real stage: Products migration/reset and catalog load, Shopping migration/reset, current-product synchronization, basket load, targeted cache invalidation, lexical rebuild, document loading, semantic embedding, index publication and final verification. Embedding counts advance only after a valid model response (reported at 0, 1, every 10 products and the final count); reaching N/N is not overall completion, which requires successful publication and verification. Each completed stage and the successful bootstrap show elapsed seconds. Durable progress lines also work when output is redirected and do not overwrite warnings. Only bootstrap-created hosts filter routine reference-data, HTTP-client and Polly information logs; warnings/errors, including FusionCache serializer warnings, remain visible. Ctrl+C cancels setup; failures and cancellation never print bootstrap success, and incomplete setup must be rerun before starting hosts.

[`samples/data/demo-catalog.seed.yaml`](../data/demo-catalog.seed.yaml) is the single catalog source for interactive demo/MCP, `DatabaseMigrationSetup`, and search relevance evaluation. It is linked/embedded in `Contoso.Products.Database`, so the runner needs neither a repository checkout nor cwd-relative seed paths. Research provenance is in [`demo-catalog.sources.json`](../data/demo-catalog.sources.json). Ordinary Products/Shopping API, subscriber and automated Aspire test catalogs are deliberately unchanged.

The snapshot has 174 source rows: 170 active MTB products, two inactive MTB products, one logically deleted product, and the original non-stocked `LABOR` service. Original deterministic `^1`–`^32` IDs are preserved. The **173 non-deleted** rows are read through Products' CoreEx accessor/mapping (inactive rows are retained), serialized across the same JSON contract boundary used by events, and passed to Shopping's normal `IProductSyncAdapter.ModifyAsync`/`DeleteAsync`. Existing Shopping mapping/upsert owns persistence. There is no second Shopping catalog and no cross-database SQL between PostgreSQL and SQL Server. Only this setup composition directly resolves both domains; business services still use adapters/HTTP/events. The domains have separate DI/execution scopes and fresh local reference-data caches. Added Products brands/subcategories live in Products' normal reference seed; Shopping only loads its own reference data.

Shopping's product-free [`demo-baskets.seed.yaml`](../tests/Contoso.E2E.Runner/Data/demo-baskets.seed.yaml) is loaded **after** product synchronization, retaining the original basket/item IDs and scenario state. Setup verifies all replica IDs/SKUs/text/units/prices/activity/non-stocked flags, absence of stale/deleted replicas, domain reference-data availability and basket/item references. It builds both lexical and semantic projections using `AddProductEmbeddings` and the configured real provider/profile, verifies readiness and query inference, and fails visibly if migrations, mappings, inference or integrity checks fail. It evicts only the affected domains' reference-data collection keys through the normal Redis/FusionCache backplane, waiting for distributed operations and surfacing failures; it never flushes shared Redis.

**Snapshot bootstrap is not replication evidence.** It does not publish historical events or exercise outbox/relay/broker delivery. Subsequent E2E product-change and basket scenarios continue exercising those paths. Run setup with writers/relays/subscribers stopped, then restart the hosts; never use it to reconcile a live catalog while scenarios are writing. Restart/clear serving hosts' reference-data caches after resetting data.

For Products/Shopping-only maintenance (no API health checks, Customers/Cosmos or Orders reset):

```powershell
$env:CoreExLocalTargetFramework = 'net10.0'
# Review/override E2E__Products__ConnectionString and E2E__Shopping__ConnectionString first.
# Ollama__BaseAddress selects the same real provider used by Products; the model must already be installed.
dotnet run --project samples\tests\Contoso.E2E.Runner -- --demo-catalog-only --accept-demo-reset
```

**Destructive:** the command resets demo data and runs migrations in the configured Products/Shopping databases. The explicit flag acknowledges that reset; never target another person's shared databases without agreement. The full interactive migration option additionally resets Customers and Orders. A model failure may leave a partially prepared database; fix the reported cause and rerun the complete bootstrap before starting hosts. `Data Seeding for E2E Testing` still performs stock adjustments through the API after hosts are running; the base snapshot's inventory is intentionally small.

The opt-in `DemoCatalogBootstrapTests` fixture lives in the single-target `Contoso.Test.Aspire` project, but directly exercises setup composition without starting AppHost or the ordinary smoke fixtures. It refuses to run unless E2E connections target exactly `contoso_search_eval` and `Contoso_demo_eval`, and its Redis connection must use `defaultDatabase=14`. With existing PostgreSQL/SQL Server/Redis/Ollama infrastructure, set the two database overrides and run:

```powershell
$env:CoreExLocalTargetFramework = 'net10.0'
$settings = Get-Content samples\tests\Contoso.E2E.Runner\appsettings.json -Raw | ConvertFrom-Json
$env:E2E__Products__ConnectionString = $settings.E2E.Products.ConnectionString -replace 'Database=contoso;', 'Database=contoso_search_eval;'
$env:E2E__Shopping__ConnectionString = $settings.E2E.Shopping.ConnectionString -replace 'Initial Catalog=Contoso;', 'Initial Catalog=Contoso_demo_eval;'
$env:Aspire__StackExchange__Redis__ConnectionString = 'localhost:6379,defaultDatabase=14'
dotnet test samples\aspire\Contoso.Test.Aspire --framework net10.0 --filter 'FullyQualifiedName~DemoCatalogBootstrapTests'
```

It exercises actual source/replica agreement, flags/soft deletion, stale removal, basket integrity, repeatable reconciliation/reset, cancellation and explicit real-provider failure. It does not touch Cosmos.

#### Load simulation

Selecting **Run all scenarios as simulation** starts all four scenarios simultaneously in parallel worker pools. Each scenario runs its own workers concurrently with configurable parallelism and randomised per-step delays (to simulate realistic user behavior rather than a hammer load).

The live dashboard shows:
- Per-scenario iteration count, success count, error count, and success rate.
- Total throughput across all scenarios.
- A rolling buffer of recent events (step completions and errors) with timestamps.
- A spinner indicating the simulation is still running.

Press `ESC` to stop gracefully. Errors are written to `logs/load-simulation-errors.log` alongside the executable.

### Recommended first-run order

1. Start infrastructure: `podman compose -f docker-compose.yml up -d`
2. Migrate and seed: `dotnet run --project samples/src/Contoso.Products.Database` (and Shopping, Orders)
3. Start Aspire: `aspire run`
4. Start the runner: `dotnet run --project samples/tests/Contoso.E2E.Runner`
5. Stop writers/relays/subscribers before **Database Migration and Base Data Refresh**; review all connection strings and its destructive resets. Skip startup health checks with ESC when hosts are stopped, then restart hosts after setup (including their reference-data caches).
6. Run **Data Seeding for E2E Testing** (stocks inventory for basket scenarios)
7. Run individual scenarios, or select **Run all scenarios as simulation** for load testing
8. Observe distributed traces, logs, and metrics in the Aspire Dashboard while the runner executes

---

## Relationship to the testing strategy

| Layer | Aspire needed? | E2E Runner needed? |
|---|---|---|
| Unit tests (`*.Test.Unit`) | No | No |
| Intra-domain host tests (`*.Test.Api`, `*.Test.Subscribe`, `*.Test.Relay`) | No | No |
| Automated cross-domain smoke test (`Contoso.Test.Aspire`) | Self-hosted (`WithAspireTester`) | No |
| Cross-domain functional validation (interactive) | Yes (already running) | Yes |
| Load / concurrency simulation | Yes (already running) | Yes |

See [testing.md](testing.md) for the intra-domain testing guide. `Contoso.Test.Aspire` and the E2E Runner are both complements to that guide — they cover the inter-domain surface that intra-domain tests deliberately leave mocked, one as an automated pass/fail test and the other as an interactive/load-simulation tool.
