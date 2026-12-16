# External Integrations

## Core Sections (Required)

### 1) Integration Inventory

| System | Type (API/DB/Queue/etc) | Purpose | Auth model | Criticality | Evidence |
|--------|---------------------------|---------|------------|-------------|----------|
| SQL Server | DB | Shopping persistence and relational outbox | Connection string-based locally | High | docker-compose.yml; samples/src/Contoso.Shopping.Database/Program.cs |
| PostgreSQL | DB | Products persistence, relational outbox and operation store | Connection string-based locally | High | docker-compose.yml; samples/src/Contoso.Products.Database/Program.cs; samples/src/Contoso.Products.Api/Program.cs |
| Azure Cosmos DB | DB | Customers persistence and partition-local outbox | Connection string-based locally | High | docker-compose.yml; samples/src/Contoso.Customers.Database/Program.cs |
| Redis | Cache and coordination | FusionCache L2/backplane; separate CoreEx.Redis leases and retained HTTP idempotency outcomes | Connection configured through Aspire/registered ConfigurationOptions | Medium | docker-compose.yml; samples/src/Contoso.Products.Api/Program.cs; samples/src/Contoso.Shopping.Api/Program.cs |
| Azure Service Bus | Queue/topic broker | Async event publishing (shared `contoso` topic), per-domain command queues (`contoso-products`), relay, and subscriber processing | Connection configured through Aspire/host config; emulator config committed for local use | High | servicebus/Config.json; samples/src/Contoso.Products.Relay/Program.cs; samples/src/Contoso.Products.Subscribe/Program.cs |
| Products API from Shopping | Internal HTTP API | Real-time inventory reservation during checkout | [TODO] no explicit auth configuration was found in the inspected Shopping client code | High | samples/src/Contoso.Shopping.Infrastructure/Clients/ProductsHttpClient.cs; samples/src/Contoso.Shopping.Infrastructure/Adapters/ProductAdapter.cs |
| SendGrid | Third-party HTTP API | Checkout-confirmation email sent by the Shopping Subscribe host (`BasketCheckedOutSubscriber` via `INotificationAdapter`); stubbed by the Aspire `MockHost` in E2E tests | API key (`SendGridOptions.ApiKey`) applied as the Authorization header on the typed HttpClient | Low | samples/src/Contoso.Shopping.Infrastructure/Clients/SendGrid/SendGridHttpClient.cs; samples/src/Contoso.Shopping.Infrastructure/Adapters/Notifications/NotificationAdapter.cs; samples/src/Contoso.Shopping.Subscribe/Subscribers/BasketCheckedOutSubscriber.cs; samples/aspire/Contoso.Aspire.MockHost/Program.cs |
| OTLP / Aspire dashboard | Observability endpoint | Export traces from sample hosts and inspect them locally | No auth found in local compose config; dashboard is configured for anonymous local access | Medium | docker-compose.yml; samples/src/Contoso.Products.Api/Program.cs; samples/src/Contoso.Products.Relay/Program.cs |
| Durable Task Scheduler | Workflow runtime | Orders orchestration sample (`CoreEx.DurableTask`) | `ConnectionStrings:DurableTaskScheduler` (endpoint, task hub and authentication) | Medium | samples/src/Contoso.Orders.Orchestrator/Program.cs |

### 2) Data Stores

| Store | Role | Access layer | Key risk | Evidence |
|-------|------|--------------|----------|----------|
| SQL Server and PostgreSQL | Transactional domain storage, relational outboxes and operation stores | EF-backed repositories; DbEx and CoreEx.CodeGen for relational provisioning | Store, unit of work and outbox must share a transaction for atomic tracked work | src/CoreEx.Database/README.md; samples/src/Contoso.Shopping.Database/Program.cs; samples/src/Contoso.Products.Database/Program.cs |
| Azure Cosmos DB | Typed document storage and change-feed outbox | CoreEx.Cosmos over the Azure SDK; CosmosDbConsole for provisioning | Transactional writes must share a container and logical partition | src/CoreEx.Cosmos/README.md; samples/src/Contoso.Customers.Database/Program.cs |
| Redis | Hybrid cache/backplane, coordination and HTTP replay | FusionCache and CoreEx.Redis share the configured client | Cache eviction/failover can invalidate retained coordination or replay state; use deployment policies appropriate to each workload | src/CoreEx.Redis/README.md; samples/src/Contoso.Products.Api/Program.cs |

### 3) Secrets and Credentials Handling

- Credential sources: docker-compose environment variables, appsettings.json for samples/E2E runner, UserSecretsId in the Aspire host, and runtime configuration/environment variables in the workflow worker.
- Hardcoding checks: committed sample credentials and connection strings are present in docker-compose.yml, samples/src/Contoso.Products.Database/Program.cs, and samples/tests/Contoso.E2E.Runner/appsettings.json.
- Rotation or lifecycle notes: [TODO] no secret-rotation guidance or secret-manager policy file was found.

### 4) Reliability and Failure Behavior

- Retry/backoff behavior: Products and Shopping use relational outbox relays; Customers uses the Cosmos change feed. Relational operations can opt into transient retries with `DatabaseArgsBase.RetryOnTransient`. CoreEx's typed HTTP client registration uses the standard .NET resilience handler; host configuration and any overrides determine its effective policies.
- Circuit-breaker or fallback behavior: Shopping checkout falls back to direct broker publication for reservation cancellation if the transactional path fails; Service Bus subscriber sessions set MaxConcurrentSessions and emulator MaxDeliveryCount is configured.

### 5) Observability for Integrations

- Logging around external calls: yes, host-level logging is configured via appsettings and the checkout failure path logs an error before sending a direct cancellation command.
- Metrics/tracing coverage: yes, sample APIs, relays, subscribers, and the workflow worker all add OpenTelemetry tracing and OTLP export.
- Missing visibility gaps: [TODO] no committed alerting, dashboard provisioning, or SLO configuration was found beyond the local Aspire dashboard container.

### 6) Evidence

- docker-compose.yml
- servicebus/Config.json
- samples/aspire/Contoso.Aspire/Contoso.Aspire.csproj
- samples/aspire/Contoso.Aspire.MockHost/Program.cs
- samples/src/Contoso.Products.Api/Program.cs
- samples/src/Contoso.Shopping.Api/Program.cs
- samples/src/Contoso.Products.Relay/Program.cs
- samples/src/Contoso.Products.Subscribe/Program.cs
- samples/src/Contoso.Shopping.Infrastructure/Clients/ProductsHttpClient.cs
- samples/src/Contoso.Shopping.Infrastructure/Adapters/ProductAdapter.cs
- samples/src/Contoso.Orders.Orchestrator/Program.cs
- samples/src/Contoso.Products.Database/Program.cs
- samples/tests/Contoso.E2E.Runner/appsettings.json
