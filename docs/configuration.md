# CoreEx configuration reference

This is the single reference for the configuration settings that CoreEx reads. All CoreEx-owned settings live under the hierarchical `CoreEx` section, so in JSON they nest as objects (`"CoreEx": { "AspNetCore": { "HealthChecks": { ... } } }`) and in environment variables they use double underscores (`CoreEx__AspNetCore__HealthChecks__AreDetailedEndpointsEnabled`). Key lookup is case-insensitive.

Code-specified values generally act as defaults that configuration can override; where that differs, the setting says so. Settings marked _per service_ resolve the service-specific key first and fall back to the shared key.

## Contents

- [Host](#host)
- [ASP.NET Core endpoints](#aspnet-core-endpoints)
- [Hosted services](#hosted-services)
- [Transactional outbox](#transactional-outbox)
- [Events and Service Bus](#events-and-service-bus)
- [Caching](#caching)
- [Exceptions and problem details](#exceptions-and-problem-details)
- [Diagnostics](#diagnostics)
- [Data, entities and validation](#data-entities-and-validation)
- [Operations](#operations)
- [Other configuration consumed by CoreEx](#other-configuration-consumed-by-coreex)

## Host

Read by `builder.AddHostSettings()` / `HostSettings.Create(...)`.

| Key | Default | Description |
|---|---|---|
| `CoreEx:Host:SolutionName` | _required_ | Solution (area) name, for example `contoso`. Startup fails where neither specified in code nor configured. |
| `CoreEx:Host:DomainName` | _required_ | Domain name, for example `products`. Startup fails where neither specified in code nor configured. |
| `CoreEx:Host:Source` | _none_ | Optional event source `Uri`, for example `urn:contoso:products`. |
| `CoreEx:Host:EnvironmentName` | host environment | Overrides the CoreEx environment name; otherwise the `COREEX_ENVIRONMENT` setting or environment variable is used, then the host environment name. |

## ASP.NET Core endpoints

Bound by `app.MapHealthChecks()` and `app.MapHostedServices()` (`CoreEx.AspNetCore`). Configuration values override the options supplied in code.

The detailed health and hosted-service management endpoints are administrative surfaces, so they share one **secure-by-default** rule:

- They allow anonymous access only where the matching `AllowAnonymousInDevelopment` setting is `true` **and** the host environment is `Development`; a warning is logged at startup.
- Otherwise `RequireAuthorization()` is applied, and startup fails with an `InvalidOperationException` when no authentication scheme is registered. `AllowAnonymousInDevelopment` outside `Development` is ignored with a warning; custom environment names (for example `Local`) are not treated as Development.
- The optional `detailedGroupConfigure` / `groupConfigure` delegates are trusted code that run after this rule. Use them to add specific policies, for example `g => g.RequireAuthorization("ops-admin")`. They can also override the rule: ASP.NET Core honours `AllowAnonymous()` over any authorization requirement, so calling it in a delegate exposes the endpoints anonymously in every environment. CoreEx does not prevent this; treat such a call as a deliberate, reviewed decision.

The `dotnet new coreex*` host templates set the `AllowAnonymousInDevelopment` settings (and `AreDetailedEndpointsEnabled`) in `appsettings.Development.json` only, so a new host runs immediately without authentication; `appsettings.json` sets none of them.

### Health checks — `CoreEx:AspNetCore:HealthChecks`

| Key | Default | Description |
|---|---|---|
| `IsLiveEndpointEnabled` | `true` | Maps the anonymous _live_ endpoint. |
| `IsStartupEndpointEnabled` | `true` | Maps the anonymous _startup_ endpoint. |
| `IsReadyEndpointEnabled` | `true` | Maps the anonymous _ready_ endpoint. |
| `AreDetailedEndpointsEnabled` | `false` | Maps a `/detailed` endpoint for each enabled endpoint, emitting the full health report. |
| `AllowAnonymousInDevelopment` | `false` | Allows anonymous access to the detailed endpoints within the `Development` environment only. |
| `LivePath` | `/health/live` | Live endpoint path. |
| `StartupPath` | `/health/startup` | Startup endpoint path. |
| `ReadyPath` | `/health/ready` | Ready endpoint path. |
| `DetailedPathSuffix` | `detailed` | Suffix appended to each path for the detailed endpoint. |
| `LiveTags` / `StartupTags` / `ReadyTags` | `Live` / `Startup` / `Ready` | Health check registration tags included per endpoint. |
| `PrettyPrint` | `true` | Indents the detailed JSON response. |

### Hosted-service management — `CoreEx:AspNetCore:HostedServices`

Calling `app.MapHostedServices()` is the opt-in; there is no enable flag.

| Key | Default | Description |
|---|---|---|
| `AllowAnonymousInDevelopment` | `false` | Allows anonymous access to the `/hosted-services` status, pause and resume endpoints within the `Development` environment only. |

## Hosted services

Timer-based hosted services (`TimerHostedServiceBase`, including outbox relays). `{service}` is the service's configuration section name, which defaults to the type name. All keys are _per service_: `CoreEx:Host:Services:{service}:{key}` falls back to `CoreEx:Host:Services:{key}`. Defaults are defined by each service.

| Key | Description |
|---|---|
| `Interval` | Interval between executions; must be greater than zero. |
| `FirstInterval` | Delay before the first execution; defaults to `Interval`. |
| `OnUnhandledInterval` | Delay after an unhandled exception; defaults to `Interval`. |
| `PauseOnUnhandledException` | Pauses the service after an unhandled exception. |
| `MaxConsecutiveExecutions` | Maximum consecutive executions while work remains before waiting for the next interval. |

## Transactional outbox

### Relational (`CoreEx.Database.SqlServer` / `CoreEx.Database.Postgres`)

| Key | Default | Description |
|---|---|---|
| `CoreEx:Host:Outbox:PartitionSize` | `4` | Outbox partition count (`1`–`256`). Writers and relays must use the same value. The legacy per-service `OutboxRelay:PartitionSize` key is rejected. |
| `CoreEx:Host:Services:OutboxRelay:ServicesCount` | `4` | Number of relay hosted service instances registered. |
| `CoreEx:Host:Services[:{service}]:OutboxRelay:BatchSize` | `25` | _Per service_. Events dequeued per batch. |
| `CoreEx:Host:Services[:{service}]:OutboxRelay:LeaseDuration` | `00:05:00` | _Per service_. Partition lease duration. |
| `CoreEx:Host:Services[:{service}]:OutboxRelay:BackOffDuration` | `00:00:05` | _Per service_. Back-off after a failed send. |
| `CoreEx:Host:Services[:{service}]:OutboxRelay:PerWorkerPartitionCount` | smaller of `6` and the partition size | _Per service_. Partitions a worker processes per execution. |

### Cosmos DB (`CoreEx.Cosmos`)

| Key | Default | Description |
|---|---|---|
| `CoreEx:Host:Services:CosmosOutboxRelay:{containerId}:ServicesCount` | `4` | Change Feed Processor relay instances for the container. |

## Events and Service Bus

| Key | Default | Description |
|---|---|---|
| `CoreEx:Events:Destination` | `default` | Base destination (topic) used by the fixed and named destination providers. |
| `CoreEx:Host:ServiceBus:SessionIdPartitionSize` | `4` | Session-id bucketing for partition-key-derived session ids. Independent of the outbox partition size. |
| `CoreEx:Host:ServiceBus:Destinations:{destination}:SessionIdPartitionSize` | shared value | Per-destination override of the session-id partition size. |
| `CoreEx:Host:ServiceBus:Destinations:{destination}:SessionIdStrategy` | publisher strategy | Per-destination session-id strategy. |

## Caching

| Key | Default | Description |
|---|---|---|
| `CoreEx:Caching:DefaultStrategy` | `Hybrid` | Default cache strategy. |
| `CoreEx:Caching:DefaultLocalExpiration` | `00:05:00` | Default local (L1) expiration. |
| `CoreEx:Caching:DefaultDistributedExpiration` | `00:05:00` | Default distributed (L2) expiration. |
| `CoreEx:Caching:{name}:Strategy` | default strategy | Named cache entry strategy. |
| `CoreEx:Caching:{name}:LocalExpiration` | default local expiration | Named cache entry local expiration. |
| `CoreEx:Caching:{name}:DistributedExpiration` | default distributed expiration | Named cache entry distributed expiration. |

## Exceptions and problem details

| Key | Default | Description |
|---|---|---|
| `CoreEx:IncludeExceptionInProblemDetails` | `false` | Includes exception details in problem-details responses (MVC, HTTP and GraphQL). Development only. |
| `CoreEx:Exception:{ExceptionTypeName}:StatusCode` | exception default | Overrides the HTTP status code of a CoreEx exception type (short type name, for example `NotFoundException`). |
| `CoreEx:Exceptions:{ExceptionTypeName}:LoggingEnabled` | exception default | Per-type logging override; falls back to `CoreEx:Exceptions:LoggingEnabled`. |

## Diagnostics

| Key | Default | Description |
|---|---|---|
| `CoreEx:Correlation:Enabled` | `true` | Enables automatic correlation-id propagation. |
| `CoreEx:Invokers[:{InvokerFullTypeName}]:TracingEnabled` | `true` | _Per invoker_ (full type name). Enables invoker tracing. |
| `CoreEx:Invokers[:{InvokerFullTypeName}]:LoggingEnabled` | `true` | _Per invoker_ (full type name). Enables invoker logging. |
| `CoreEx:Runtime:Metadata:SlidingExpirationTimespan` | `00:30:00` | Sliding expiration for cached runtime metadata. |

## Data, entities and validation

| Key | Default | Description |
|---|---|---|
| `CoreEx:Data:PagingArgs:DefaultTake` | `25` | Default page size. |
| `CoreEx:Data:PagingArgs:MaximumTake` | `1000` | Maximum page size. |
| `CoreEx:Entities:Cleaner:DefaultStringTrim` | `End` | Default string trimming. |
| `CoreEx:Entities:Cleaner:DefaultStringTransform` | `EmptyToNull` | Default string transformation. |
| `CoreEx:Entities:Cleaner:DefaultStringCase` | `None` | Default string casing. |
| `CoreEx:Entities:Cleaner:DefaultDateTimeTransform` | `DateTimeUtc` | Default date/time transformation. |
| `CoreEx:Entities:Cleaner:DefaultCleanOption` | `Clean` | Default clean option. |
| `CoreEx:Validation:DefaultUseJsonNames` | `true` | Uses JSON property names in validation messages. |

## Operations

| Key | Default | Description |
|---|---|---|
| `CoreEx:Operations:InactivityTimeout` | `24:00:00` | Inactivity period after which a non-terminal operation is considered abandoned. |
| `CoreEx:Operations:TerminalRetention` | `24:00:00` | Retention period for terminal operations. |

## Other configuration consumed by CoreEx

These are not CoreEx-owned sections, but CoreEx reads them:

- **Typed and named HTTP clients** (`AddTypedHttpClient<TClient>("Name")` / `AddNamedHttpClient("Name")`): `{Name}:BaseAddress` and `{Name}:Resilience`.
- **Service Bus receiver entity names**: values prefixed `config:`/`^`, or wrapped as `%key%`, are resolved from configuration; Azure Functions also resolves `%key%` within entity paths.
- **Aspire client integrations**: connection strings under `ConnectionStrings:{name}` and client settings under `Aspire:*` (owned by the respective Aspire integration).
- **`CoreEx.UnitTesting`**: reads `ConnectionStrings:{name}`, falling back to `Aspire:Azure:Messaging:ServiceBus:ConnectionString` for Service Bus.
- **Command line**: `--no-op-hosted-services` makes `HostedServiceBase` services execute as no-ops (for example, within tests).
- **Logging categories**: CoreEx logs under dotted category names, for example `Logging:LogLevel:CoreEx.Azure.Messaging.ServiceBus`; these are logger categories, not configuration sections, so the dots are correct.
