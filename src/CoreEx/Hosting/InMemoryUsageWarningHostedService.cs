namespace CoreEx.Hosting;

/// <summary>
/// Logs a warning at host start-up for each registered <see cref="InMemoryUsageWarning"/> so that process-local (in-memory) capabilities are never silently relied upon for cross-process guarantees.
/// </summary>
/// <param name="warnings">The registered <see cref="InMemoryUsageWarning"/> instances.</param>
/// <param name="logger">The <see cref="ILogger"/>.</param>
public sealed class InMemoryUsageWarningHostedService(IEnumerable<InMemoryUsageWarning> warnings, ILogger<InMemoryUsageWarningHostedService> logger) : IHostedService
{
    private readonly IEnumerable<InMemoryUsageWarning> _warnings = warnings.ThrowIfNull();
    private readonly ILogger _logger = logger.ThrowIfNull();

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_logger.IsEnabled(LogLevel.Warning))
            return Task.CompletedTask;

        foreach (var warning in _warnings.DistinctBy(x => x.Capability))
        {
            _logger.LogWarning("In-memory {Capability} is registered; usage is limited: {Limitation}", warning.Capability, warning.Limitation);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
