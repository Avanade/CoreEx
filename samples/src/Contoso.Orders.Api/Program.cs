using Contoso.Orders.Infrastructure.Clients.Payments;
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
            .AddReferenceDataOrchestrator()
            .AddMvcWebApi()
            .AddHttpWebApi();

        builder.Services.AddDynamicServicesUsing<ReferenceDataProvider, ReferenceDataRepository>();

        builder.Services.AddMemoryCache();
        builder.AddRedisDistributedCache("redis");

        builder.Services.AddFusionCache()
            .WithRegisteredMemoryCache()
            .WithRegisteredDistributedCache()
            .WithBackplane(sp => new RedisBackplane(new RedisBackplaneOptions { Configuration = sp.GetRequiredService<IOptions<ConfigurationOptions>>().Value.ToString() }))
            .WithSystemTextJsonSerializer(JsonDefaults.SerializerOptions);

        builder.Services
            .AddFusionHybridCache()
            .AddDefaultCacheKeyProvider();

        builder.AddSqlServerClient("SqlServer");
        builder.Services
            .AddSqlServerDatabase()
            .AddSqlServerUnitOfWork()
            .AddEventFormatter()
            .AddNamedDestinationProvider()                 // Adds the NamedDestinationProvider; events to the shared topic, commands to per-domain queues.
            .AddSqlServerOutboxPublisher<OrdersOutboxPublisher>()
            .AddDbContext<OrdersDbContext>()
            .AddEfDb<OrdersEfDb>();

        builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler")));   // Used by the order process adapter (Subscribe host); registered here as Infrastructure services are dynamically registered.
        builder.AddTypedHttpClient<PaymentsHttpClient>("PaymentsApi");   // Used by the payment adapter (Orchestrator host); registered here as Infrastructure services are dynamically registered.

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
        // app.UseAuthentication();   // TODO: Register an authentication scheme before protecting API routes or enabling detailed health endpoints outside Development, then uncomment this line.
        app.UseExecutionContext();
        app.UseAuthorization();
        app.MapControllers();

        app.UseOpenApi();
        app.UseSwaggerUi();
        app.MapHealthChecks();   // Basic live/startup/ready probes are anonymous; opt-in detailed endpoints require authorization unless allowed anonymously in Development (see "CoreEx:AspNetCore:HealthChecks").

        app.Run();
    }
}
