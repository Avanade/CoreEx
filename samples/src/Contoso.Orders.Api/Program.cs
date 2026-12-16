using Contoso.Orders.Infrastructure.Repositories;
using Microsoft.DurableTask.Client;
using Microsoft.DurableTask.Client.AzureManaged;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Backplane.StackExchangeRedis;

namespace Contoso.Orders.Api;

public class Program
{
    private static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddHostSettings();
        builder.Services.Configure<OpenTelemetry.Logs.OpenTelemetryLoggerOptions>(o => o.IncludeScopes = true);

        builder.Services
            .AddExecutionContext()
            .AddReferenceDataOrchestrator<ReferenceDataService>()
            .AddMvcWebApi()
            .AddHttpWebApi();

        builder.Services.AddDynamicServicesUsing<ReferenceDataService, ReferenceDataRepository>();

        builder.Services.AddMemoryCache();
        builder.AddRedisDistributedCache("redis");

        builder.Services.AddFusionCache()
            .WithRegisteredMemoryCache()
            .WithRegisteredDistributedCache()
            .WithBackplane(sp => new RedisBackplane(new RedisBackplaneOptions { Configuration = sp.GetRequiredService<IOptions<ConfigurationOptions>>().Value.ToString() }))
            .WithSystemTextJsonSerializer(JsonDefaults.SerializerOptions);

        builder.Services
            .AddFusionHybridCache()
            .AddDefaultCacheKeyProvider()
            .AddRedisCoordination()
            .AddIdempotencyProvider();

        builder.AddSqlServerClient("SqlServer");
        builder.Services
            .AddSqlServerDatabase()
            .AddSqlServerUnitOfWork()
            .AddEventFormatter()
            .AddNamedDestinationProvider()                 // Adds the NamedDestinationProvider; events to the shared topic, commands to per-domain queues.
            .AddSqlServerOutboxPublisher<OrdersOutboxPublisher>()
            .AddDbContext<OrdersDbContext>()
            .AddEfDb<OrdersEfDb>();

        builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler")));   // Used by the order processing adapter (Subscribe host); registered here as Infrastructure services are dynamically registered.

        builder.Services.PostConfigureAllHealthChecks();

        builder.Services.AddControllers();

        builder.Services.AddOpenApiDocument(s =>
        {
            s.Title = builder.Environment.ApplicationName;
            s.AddCoreExConfiguration();
        });

        builder.WithCoreExTelemetry()
            .WithCoreExSqlServerTelemetry()
            .UseOtlpExporter();

        var app = builder.Build();

        app.UseCoreExExceptionHandler();
        app.UseHttpsRedirection();
        app.UseExecutionContext();
        app.UseAuthorization();
        app.UseIdempotencyKey();
        app.MapControllers();

        app.UseOpenApi();
        app.UseSwaggerUi();
        app.MapHealthChecks();   // Secure by default: detailed endpoints are disabled unless explicitly enabled (HealthCheckOptions.AreDetailedEndpointsEnabled) and secured (detailedGroupConfigure, e.g. g => g.RequireAuthorization()); basic live/startup/ready checks stay anonymous for orchestrator probes.

        app.Run();
    }
}
