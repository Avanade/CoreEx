using Contoso.Products.Application;
using Contoso.Products.Infrastructure.Repositories;
using Contoso.Products.Subscribe.Subscribers;
using CoreEx.Azure.Messaging.ServiceBus;
using CoreEx.Database.Operations;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;

namespace Contoso.Products.Subscribe;

public class Program
{
    private static void Main(string[] args)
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
            .AddHttpWebApi()
            .AddHostedServiceManager();

        // Add all the dynamically registered services.
        builder.Services.AddDynamicServicesUsing<ReservationConfirmSubscriber, ReferenceDataService, ReferenceDataRepository>();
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
        builder.AddAzureNpgsqlDataSource("Postgres");    // Adds the NpgsqlDataSource (using Aspire library).
        builder.Services
            .AddPostgresDatabase()                      // Adds the PostgresDatabase.
            .AddPostgresUnitOfWork()                    // Adds the PostgresUnitOfWork for the PostgresDatabase.
            .AddEventFormatter()                        // Adds the EventFormatter to enable message formatting for publishing.
            .AddNamedDestinationProvider()                 // Adds the NamedDestinationProvider; events to the shared topic, commands to per-domain queues.
            .AddPostgresOutboxPublisher()               // Adds the ProductsOutboxPublisher as the PostgresOutboxPublisher/IEventPublisher.
            .AddPostgresOperationStore()                // Adds the PostgresOperationStore/IOperationStore; shares the scoped PostgresDatabase with the unit of work and outbox (required by the DatabaseOperationSubscriberBehavior).
            .AddDbContext<ProductsDbContext>()          // Adds the standard EF DbContext.
            .AddEfDb<ProductsEfDb>();                   // Adds the CoreEx extended EF service.

        // Add Azure Service Bus client using Aspire.
        builder.AddAzureServiceBusClient("ServiceBus");
        builder.Services.AddAzureServiceBusPublisher((_, c) =>
        {
            c.SessionIdStrategy = ServiceBusSessionStrategy.UsePartitionKeyConvertedToAnId;
        }, addAsDefaultIEventPublisher: false);

        // Add event formatter and subscribed-manager.
        builder.Services.AddSubscribedManager((_, c) => c.AddSubscribersUsing<ReservationConfirmSubscriber>()); // Adds the SubscribedManager and dynamically links to the individual Subscribers.

        // Builds and creates the Azure Service Bus receiving services; each receiver (and subscriber/hosted service) requires its own service key.
        // Receiver 1: the shared 'contoso' topic 'products' subscription (events).
        builder.Services.AzureServiceBusReceiving()                                      
            .WithSessionReceiver(_ =>
            {                                                                                          // Adds the service bus receiver to pump messages to the subscriber.
                var o = ServiceBusSessionReceiverOptions.CreateForTopicSubscription();                 // Set the topic and subscription from configuration. 
                o.SessionProcessorOptions.MaxConcurrentSessions = 4;                                   // Set the maximum number of concurrent sessions to process.
                return o;
            }, "receiver-events")
            .WithKeyedSubscribedSubscriber("subscriber-events")                                        // Adds the service bus subscriber using the ^ SubscribedManager.
            .WithHostedService("hosted-subscriber-events")                                                        // Adds the ^ service bus receiver as a hosted service.
            .Build();                                                                                  // Builds all the ^ services and adds to the service collection.

        // Receiver 2: the 'contoso-products' command queue (commands are addressed to a single consuming domain via the NamedDestinationProvider).
        builder.Services.AzureServiceBusReceiving()
            .WithSessionReceiver(_ =>
            {
                var o = ServiceBusSessionReceiverOptions.CreateForQueue("contoso-products");           // Set the queue name; this must match the NamedDestinationProvider command destination.
                o.SessionProcessorOptions.MaxConcurrentSessions = 4;
                o.MaxDeliveryCount = 10;                                                                // Matches the queue's maximum delivery count; the final delivery is dead-lettered by the receiver so a failure reply is sent.
                return o;
            }, "receiver-commands")
            .WithKeyedSubscribedSubscriber("subscriber-commands", (sp, s) =>
            {
                s.Behaviors.Add(new ReplyToSubscriberBehavior(sp.GetRequiredService<IEventReplyPublisher>()));
                s.Behaviors.Add(new DatabaseOperationSubscriberBehavior());
            })   // Tracked commands (e.g. inventory.adjust) complete atomically with the business transaction; observational behaviors may wrap this outside, but transaction-sensitive behaviors must be inside.
            .WithHostedService("hosted-subscriber-commands")
            .Build();

        // Post-configure all health-checks; adds the standard tags.
        builder.Services.PostConfigureAllHealthChecks();

        // Add the ASP.NET Core services.
        builder.Services.AddControllers();

        // Add the OpenAPI services.
        builder.Services.AddOpenApiDocument(s =>
        {
            s.Title = builder.Environment.ApplicationName;
            s.AddCoreExConfiguration();
        });

        // Add OpenTelemetry tracing.
#if NET8_0
        // Workaround: net8.0's regex automata cap is too low for the combined ActivitySource patterns below; remove once net8.0 support is dropped.
        AppContext.SetData("REGEX_NONBACKTRACKING_MAX_AUTOMATA_SIZE", 10_000);
#endif
        builder.WithCoreExTelemetry()
            .WithCoreExServiceBusTelemetry()
            .WithCoreExPostgresTelemetry()
            .UseOtlpExporter();

        // Build the application.
        var app = builder.Build();

        // Configure the pipeline/middleware (order is important).
        app.UseCoreExExceptionHandler();
        app.UseHttpsRedirection();
        // app.UseAuthentication();   // TODO: register an authentication scheme (builder.Services.AddAuthentication(...)) then uncomment.
        app.UseExecutionContext();
        app.UseAuthorization();
        app.MapControllers();

        app.UseOpenApi();
        app.UseSwaggerUi();
        app.MapHealthChecks();   // Secure by default: detailed endpoints are disabled unless explicitly enabled (HealthCheckOptions.AreDetailedEndpointsEnabled) and secured (detailedGroupConfigure, e.g. g => g.RequireAuthorization()); basic live/startup/ready checks stay anonymous for orchestrator probes.
        app.MapHostedServices(/* groupConfigure: g => g.RequireAuthorization() */);         // Pause/resume management endpoints are admin-only and must be secured.

        // Run the application.
        app.Run();
    }
}
