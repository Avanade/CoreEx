namespace CoreEx.Test.Unit.Hosting;

[TestFixture]
public class InMemoryUsageWarningHostedServiceTests
{
    [Test]
    public async Task InMemoryRegistrations_LogOneWarningPerCapabilityAtStartup()
    {
        var provider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(provider));
        services.AddMemoryOnlyHybridCache().AddInMemoryCoordination().AddInMemoryCoordination();

        using var sp = services.BuildServiceProvider();
        var hostedServices = sp.GetServices<IHostedService>().ToArray();
        hostedServices.OfType<InMemoryUsageWarningHostedService>().Should().ContainSingle();

        foreach (var hs in hostedServices)
        {
            await hs.StartAsync(CancellationToken.None);
        }

        provider.Messages.Should().HaveCount(2);
        provider.Messages.Should().ContainSingle(m => m.Level == LogLevel.Warning && m.Message.Contains(nameof(CoreEx.Caching.MemoryOnlyHybridCache)) && m.Message.Contains("not shared"));
        provider.Messages.Should().ContainSingle(m => m.Level == LogLevel.Warning && m.Message.Contains(nameof(InMemoryCoordination)) && m.Message.Contains("duplicate execution"));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, string Message)> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose() { }
    }

    private sealed class CapturingLogger(List<(LogLevel Level, string Message)> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => messages.Add((logLevel, formatter(state, exception)));
    }
}
