namespace Contoso.Customers.Relay;

/// <summary>
/// Relays the Customers domain's committed Cosmos outbox events to Azure Service Bus.
/// </summary>
public class Program
{
    /// <summary>
    /// Configures and runs the relay host.
    /// </summary>
    private static void Main(string[] args)
    {
        // Use the live host clock, not an ambient request's frozen Runtime timestamp; existing checkpoints still take precedence.
        var startTime = TimeProvider.System.GetUtcNow().UtcDateTime;
        var builder = WebApplication.CreateBuilder(args);
        builder.AddHostSettings();
        builder.Services.Configure<OpenTelemetry.Logs.OpenTelemetryLoggerOptions>(o => o.IncludeScopes = true);
        builder.Services.AddAuthorization();

        builder.Services
            .AddPrecisionTimeProvider()
            .AddExecutionContext()
            .AddMvcWebApi()
            .AddHttpWebApi()
            .AddHostedServiceManager();

        builder.AddAzureCosmosClient("Cosmos", configureClientOptions: o =>
        {
            o.UseSystemTextJsonSerializerWithOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            if (builder.Environment.IsDevelopment())
            {
                o.ConnectionMode = ConnectionMode.Gateway;
                o.HttpClientFactory = () => new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator });
            }
        });
        builder.Services.SuppressCosmosClientBackgroundInstrumentation();

        builder.Services.AddCosmosDb("contoso").AddCosmosDbHealthCheck();
        foreach (var containerId in new[] { "customers", "ref-data" })
        {
            builder.AddCosmosDbOutboxRelayHostedService(containerId, configureOptions: (_, o) =>
            {
                o.StartTime = startTime;
                o.PollInterval = builder.Configuration.GetValue<TimeSpan?>($"CoreEx:Host:Services:CosmosOutboxRelay:{containerId}:PollInterval");
                o.BatchSize = builder.Configuration.GetValue<int?>($"CoreEx:Host:Services:CosmosOutboxRelay:{containerId}:BatchSize");
            });
        }

        builder.AddAzureServiceBusClient("ServiceBus");
        builder.Services.AddAzureServiceBusPublisher((_, o) => o.SessionIdStrategy = ServiceBusSessionStrategy.UsePartitionKeyConvertedToAnId);
        builder.Services.PostConfigureAllHealthChecks();

        builder.WithCoreExTelemetry().WithCoreExCosmosDbTelemetry().WithCoreExServiceBusTelemetry().UseOtlpExporter();

        var app = builder.Build();
        app.UseCoreExExceptionHandler();
        app.UseHttpsRedirection();
        // app.UseAuthentication();   // TODO: Before running outside Development, register an authentication scheme for the management endpoints, then uncomment this line.
        app.UseExecutionContext();
        app.UseAuthorization();
        app.MapHealthChecks();   // Basic live/startup/ready probes are anonymous; opt-in detailed endpoints require authorization unless allowed anonymously in Development (see "CoreEx:AspNetCore:HealthChecks").
        app.MapHostedServices(); // Pause/resume management endpoints require authorization unless allowed anonymously in Development (see "CoreEx:AspNetCore:HostedServices").
        app.Run();
    }
}
