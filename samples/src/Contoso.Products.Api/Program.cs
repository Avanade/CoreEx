using Contoso.Products.Infrastructure.Repositories;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;

namespace Contoso.Products.Api;

public class Program
{
    private static async Task Main(string[] args)
    {
        // Create the web builder.
        var builder = WebApplication.CreateBuilder(args);

        // Add CoreEx host settings.
        builder.AddHostSettings();
        builder.Services.Configure<OpenTelemetry.Logs.OpenTelemetryLoggerOptions>(o => o.IncludeScopes = true);

        // Add CoreEx services.
        builder.Services
            .AddPrecisionTimeProvider()
            .AddExecutionContext()
            .AddReferenceDataOrchestrator()
            .AddMvcWebApi()
            .AddHttpWebApi();

        // Add all the dynamically registered services.
        builder.Services.AddDynamicServicesUsing<ReferenceDataService, ReferenceDataRepository>();

        builder.AddProductEmbeddings();

        // Add L1/L2 caching services.
        builder.Services.AddMemoryCache();              // Adds the in-memory cache - L1.
        builder.AddRedisDistributedCache("redis");      // Adds Redis as the distributed cache (using Aspire library) - L2.

        // Add and wire-up FusionCache including backplane.
        builder.Services.AddFusionCache()               
            .WithRegisteredMemoryCache()
            .WithRegisteredDistributedCache()
            .WithBackplane(sp => new RedisBackplane(new RedisBackplaneOptions { Configuration = sp.GetRequiredService<IOptions<ConfigurationOptions>>().Value.ToString() }))
            .WithSystemTextJsonSerializer(JsonDefaults.SerializerOptions);

        // Add CoreEx caching services.
        builder.Services
            .AddFusionHybridCache()                     // Adds the CoreEx.Caching.IHybridCache for FusionCache.
            .AddDefaultCacheKeyProvider()               // Adds the default CoreEx.Caching.ICacheKeyProvider.
            .AddRedisCoordination()                     // Adds Redis-backed synchronization and idempotency storage.
            .AddIdempotencyProvider();                  // Adds the ASP.NET Core idempotency integration.

        // Add the repository and related outbox services.
        builder.AddAzureNpgsqlDataSource("Postgres");   // Adds the NpgsqlDataSource (using Aspire library).
        builder.Services
            .AddPostgresDatabase()                      // Adds the PostgresDatabase.
            .AddPostgresUnitOfWork()                    // Adds the PostgresUnitOfWork for the PostgresDatabase.
            .AddEventFormatter()                        // Adds the EventFormatter to enable message formatting for publishing.
            .AddNamedDestinationProvider()                 // Adds the NamedDestinationProvider; events to the shared topic, commands to per-domain queues.
            .AddPostgresOutboxPublisher()               // Adds the PostgresOutboxPublisher/IEventPublisher.
            .AddPostgresOperationStore()                // Adds the PostgresOperationStore/IOperationStore (tracked operations; same database/transaction as the outbox).
            .AddDbContext<ProductsDbContext>()          // Adds the standard EF DbContext.
            .AddEfDb<ProductsEfDb>();                   // Adds the CoreEx extended EF service.

        // Add the tracked (asynchronous) operation type(s); the name must match the subscriber-side processing, and 'WithPreferWait' opts in to honoring a client 'Prefer: wait=N'.
        // 'AllowAnonymous(true)' is enabled only because this sample has no authentication scheme; all anonymous callers share one owner, so the operation identifier becomes a bearer capability. Remove once authentication is configured.
        builder.Services.AddCoreExOperationType<MovementRequest>(Controllers.MovementController.AdjustOperationName, o => o.WithPreferWait().AllowAnonymous(true));

        // Post-configure all health-checks; adds the standard tags.
        builder.Services.PostConfigureAllHealthChecks();

        // Add the ASP.NET Core services.
        builder.Services.AddControllers();

        // Add the CoreEx GraphQL-lite bridge, exposing "products"/"product" roots over the existing QueryAsync/GetAsync pipeline.
        builder.Services.AddCoreExGraphQLLite((o, sp) =>
        {
            o.EnableIntrospection = true; // Defaults to false (secure-by-default); enabled here so client tooling (Postman, GraphiQL, etc.) can introspect the schema.

            o.AddReferenceDataQueries(sp, ReferenceDataQueryArgsConfig.Default)
             .AddQuery<ProductLite>("products", ProductQueryArgsConfig.FromConfiguration(builder.Configuration), async (qa, pa, ct) => await CoreEx.ExecutionContext.GetRequiredService<IProductReadService>().QueryAsync(qa, pa, ct).ConfigureAwait(false))
             .AddGet<Product>("product", (args, ct) => CoreEx.ExecutionContext.GetRequiredService<IProductReadService>().GetAsync(args.GetIdentifier<string>(), ct));
        });

        // Add the OpenAPI services.
        builder.Services.AddOpenApiDocument(s =>
        {
            s.Title = builder.Environment.ApplicationName;
            s.AddCoreExConfiguration();
        });

        // Add OpenTelemetry tracing.
        builder.WithCoreExTelemetry()
            .WithCoreExPostgresTelemetry()
            .WithCoreExGraphQLTelemetry()
            .UseOtlpExporter();

        // Build the application.
        await using var app = builder.Build();

        // Configure the pipeline/middleware (order is important).
        app.UseCoreExExceptionHandler();
        app.UseHttpsRedirection();
        // app.UseAuthentication();   // TODO: register an authentication scheme (builder.Services.AddAuthentication(...)) then uncomment.
        app.UseExecutionContext((http, ec) =>
        {
            // Tracked operations are owned by the authenticated user; an anonymous caller can only publish/read operation types that explicitly 'AllowAnonymous(true)' (otherwise 401/404).
            // TODO: register an authentication scheme (see UseAuthentication() above) so that the HttpContext.User is populated.
            if (http.User.Identity?.IsAuthenticated == true && http.User.Identity.Name is { Length: > 0 } name)
                ec.User = new AuthenticationUser { Type = AuthenticationType.AccountUser, Id = name, UserName = name };
            else
                ec.User = AuthenticationUser.Anonymous;

            return Task.CompletedTask;
        });
        app.UseAuthorization();

        app.UseIdempotencyKey();
        app.MapControllers();
        app.MapCoreExOperations();   // Maps the tracked operation status, result and cancel endpoints (GET /operations/{id}, GET /operations/{id}/result, POST /operations/{id}/cancel); owner-scoped.
        app.MapCoreExGraphQLLite("/api/query" /* , configure: rb => rb.RequireAuthorization() */); // Additive GraphQL-lite bridge alongside the existing REST endpoints; unlike the REST
                                                                                                     // controllers above, this endpoint has no authorization applied by default - it can reach
                                                                                                     // the same underlying data, so uncomment 'configure' once an authentication scheme is
                                                                                                     // registered (see UseAuthentication() above).

        app.UseOpenApi();
        app.UseSwaggerUi();
        app.MapHealthChecks();   // Secure by default: detailed endpoints are disabled unless explicitly enabled (HealthCheckOptions.AreDetailedEndpointsEnabled) and secured (detailedGroupConfigure, e.g. g => g.RequireAuthorization()); basic live/startup/ready checks stay anonymous for orchestrator probes.

        // Run the application.
        await app.RunAsync().ConfigureAwait(false);
    }
}
