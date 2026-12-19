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

        var durableTaskScheduler = builder.Configuration.GetConnectionString("DurableTaskScheduler").ThrowIfNullOrEmpty("ConnectionStrings:DurableTaskScheduler");
        builder.Services.AddDurableTaskExceptionPropertiesProvider();
        builder.Services.AddDurableTaskWorker().AddTasks(ExampleTasks.Register).UseDurableTaskScheduler(durableTaskScheduler);
        builder.Services.AddDurableTaskClient(b => b.UseDurableTaskScheduler(durableTaskScheduler));

        builder.Services.PostConfigureAllHealthChecks();
        builder.WithCoreExTelemetry()
            .WithCoreExDurableTaskTelemetry()
            .UseOtlpExporter();

        var app = builder.Build();
        app.MapHealthChecks();
        app.Run();
    }
}
