namespace Contoso.Orders.Orchestrator;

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
            .AddReferenceDataOrchestrator();

        builder.Services.AddAuthorization();

        // Add all the dynamically registered services.
        builder.Services.AddDynamicServicesUsing<ReferenceDataProvider, ReferenceDataRepository>();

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
            .AddEventFormatter()                        // Adds the EventFormatter to enable message formatting for publishing.
            .AddNamedDestinationProvider()              // Adds the NamedDestinationProvider; events to the shared topic, commands to per-domain queues.
            .AddSqlServerOutboxPublisher<OrdersOutboxPublisher>()   // Adds the OrdersOutboxPublisher as the SqlServerOutboxPublisher/IEventPublisher.
            .AddDbContext<OrdersDbContext>()            // Adds the standard EF DbContext.
            .AddEfDb<OrdersEfDb>();                     // Adds the CoreEx extended EF service.

        // Add the Durable Task worker (hosts the orchestrators and activities) and client (required by the dynamically registered order processing adapter).
        var durableTaskScheduler = builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler");
        builder.Services.AddDurableTaskExceptionPropertiesProvider();
        builder.Services.AddDurableTaskWorker().AddTasks(OrderTasks.Register).UseDurableTaskScheduler(durableTaskScheduler);
        builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(durableTaskScheduler));

        // Add the external payment gateway typed HTTP client (used by the payment adapter); includes base address configuration, service discovery and standard resilience.
        builder.AddTypedHttpClient<PaymentsHttpClient>("PaymentsApi");

        // Post-configure all health-checks; adds the standard tags.
        builder.Services.PostConfigureAllHealthChecks();

        // Add OpenTelemetry tracing.
        builder.WithCoreExTelemetry()
            .WithCoreExSqlServerTelemetry()
            .WithCoreExDurableTaskTelemetry()
            .UseOtlpExporter();

        // Build the application.
        var app = builder.Build();

        // Configure the pipeline/middleware (order is important).
        app.UseHttpsRedirection();
        // app.UseAuthentication();   // TODO: If detailed health endpoints are enabled outside Development, register an authentication scheme and uncomment this line.
        app.UseAuthorization();
        app.MapHealthChecks();   // Basic live/startup/ready probes are anonymous; opt-in detailed endpoints require authorization unless allowed anonymously in Development (see "CoreEx:AspNetCore:HealthChecks").

        // Run the application.
        app.Run();
    }
}
