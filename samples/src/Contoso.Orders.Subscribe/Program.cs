namespace Contoso.Orders.Subscribe;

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
            .AddReferenceDataOrchestrator<ReferenceDataService>()
            .AddMvcWebApi()
            .AddHttpWebApi()
            .AddHostedServiceManager();

        // Add all the dynamically registered services.
        builder.Services.AddDynamicServicesUsing<OrderProcessSubscriber, ReferenceDataService, ReferenceDataRepository>();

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
            .AddDefaultCacheKeyProvider();              // Adds the default CoreEx.Caching.ICacheKeyProvider.

        // Add the repository and related outbox services.
        builder.AddSqlServerClient("SqlServer");        // Adds the SqlServerClient (using Aspire library).
        builder.Services
            .AddSqlServerDatabase()                     // Adds the SqlServerDatabase.
            .AddSqlServerUnitOfWork()                   // Adds the SqlServerUnitOfWork for the SqlServerDatabase.
            .AddEventFormatter()                        // Adds the EventFormatter to enable message parsing and formatting.
            .AddNamedDestinationProvider()              // Adds the NamedDestinationProvider; events to the shared topic, commands to per-domain queues.
            .AddSqlServerOutboxPublisher<OrdersOutboxPublisher>()   // Adds the OrdersOutboxPublisher as the SqlServerOutboxPublisher/IEventPublisher.
            .AddDbContext<OrdersDbContext>()            // Adds the standard EF DbContext.
            .AddEfDb<OrdersEfDb>();                     // Adds the CoreEx extended EF service.

        // Add the Durable Task client; used by the order processing adapter to start the orchestration.
        builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler")));

        // Add Azure Service Bus client using Aspire.
        builder.AddAzureServiceBusClient("ServiceBus");

        // Add the subscribed-manager; dynamically links to the individual subscribers.
        builder.Services.AddSubscribedManager((_, c) => c.AddSubscribersUsing<OrderProcessSubscriber>());

        // Builds and creates the Azure Service Bus receiving services for the 'contoso-orders' command queue (commands are addressed to a single consuming domain via the NamedDestinationProvider).
        builder.Services.AzureServiceBusReceiving()
            .WithSessionReceiver(_ =>
            {
                var o = ServiceBusSessionReceiverOptions.CreateForQueue("contoso-orders");             // Set the queue name; this must match the NamedDestinationProvider command destination.
                o.SessionProcessorOptions.MaxConcurrentSessions = 4;                                   // Set the maximum number of concurrent sessions to process.
                o.MaxDeliveryCount = 10;                                                                // Matches the queue's maximum delivery count.
                return o;
            })
            .WithSubscribedSubscriber()                                                                // Adds the service bus subscriber using the ^ SubscribedManager.
            .WithHostedService()                                                                       // Adds the ^ service bus receiver as a hosted service.
            .Build();                                                                                  // Builds all the ^ services and adds to the service collection.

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
        builder.WithCoreExTelemetry()
            .WithCoreExServiceBusTelemetry()
            .WithCoreExSqlServerTelemetry()
            .WithCoreExDurableTaskTelemetry()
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
