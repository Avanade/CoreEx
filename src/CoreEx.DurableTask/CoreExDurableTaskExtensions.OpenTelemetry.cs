#pragma warning disable IDE0130 // Namespace does not match folder structure; by design.
namespace OpenTelemetry.Trace;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides <see cref="CoreEx.DurableTask"/> OpenTelemetry extensions.
/// </summary>
public static class CoreExDurableTaskExtensions
{
    /// <summary>
    /// The Durable Task SDK <see cref="System.Diagnostics.ActivitySource"/> name.
    /// </summary>
    internal const string DurableTaskSourceName = "Microsoft.DurableTask";

    /// <summary>
    /// Enables <i>CoreEx</i> Durable Task OpenTelemetry instrumentation; adds the Durable Task SDK orchestration, activity and client spans.
    /// </summary>
    /// <param name="builder">The <see cref="OpenTelemetryBuilder"/>.</param>
    /// <returns>The <paramref name="builder"/> to support fluent-style method-chaining.</returns>
    /// <remarks>Use in worker hosts and in any host that schedules or raises events through the <see cref="DurableTaskClient"/>.</remarks>
    public static OpenTelemetryBuilder WithCoreExDurableTaskTelemetry(this OpenTelemetryBuilder builder) => builder.ThrowIfNull()
        .WithTracing(t => t.AddSource(DurableTaskSourceName));
}
