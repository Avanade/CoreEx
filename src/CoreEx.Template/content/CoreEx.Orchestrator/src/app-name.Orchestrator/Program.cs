namespace app-name.Orchestrator;

/// <summary>
/// Configures the Durable Task worker host.
/// </summary>
public class Program
{
    /// <summary>
    /// Runs the worker host.
    /// </summary>
    private static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddHostSettings();
        builder.Services.Configure<OpenTelemetry.Logs.OpenTelemetryLoggerOptions>(o => o.IncludeScopes = true);
        builder.Services.AddExecutionContext();
        builder.Services.AddHealthChecks();
        builder.Services.AddAuthorization();

        var durableTaskScheduler = builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler");
        builder.Services.AddDurableTaskExceptionPropertiesProvider();
        builder.Services.AddDurableTaskWorker().AddTasks(ExampleTasks.Register).UseDurableTaskScheduler(durableTaskScheduler);
        builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(durableTaskScheduler));

        builder.Services.PostConfigureAllHealthChecks();
        builder.WithCoreExTelemetry()
            .WithCoreExDurableTaskTelemetry()
            .UseOtlpExporter();

        var app = builder.Build();
        // app.UseAuthentication();   // TODO: If detailed health endpoints are enabled outside Development, register an authentication scheme and uncomment this line.
        app.UseAuthorization();
        app.MapHealthChecks();   // Basic live/startup/ready probes are anonymous; opt-in detailed endpoints require authorization unless allowed anonymously in Development (see "CoreEx:AspNetCore:HealthChecks").
        app.Run();
    }
}
