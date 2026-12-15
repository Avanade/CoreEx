namespace CoreEx.Azure.Functions.TestApp.DurableOrchestration;

/// <summary>
/// Represents the activity-side <see cref="CoreEx.ExecutionContext"/> observed by a Durable context probe.
/// </summary>
/// <param name="Value">The business input value.</param>
/// <param name="CorrelationId">The <see cref="CoreEx.ExecutionContext.CorrelationId"/>.</param>
/// <param name="TenantId">The <see cref="CoreEx.ExecutionContext.TenantId"/>.</param>
/// <param name="UserName">The <see cref="CoreEx.ExecutionContext.User"/> user name.</param>
/// <param name="IsCurrent">Indicates whether the scoped context is the <see cref="CoreEx.ExecutionContext.Current"/>.</param>
public sealed record ContextProbe(string Value, string? CorrelationId, string? TenantId, string? UserName, bool IsCurrent)
{
    /// <summary>
    /// Creates the <see cref="ContextProbe"/> from the <paramref name="executionContext"/>.
    /// </summary>
    /// <param name="executionContext">The scoped <see cref="CoreEx.ExecutionContext"/>.</param>
    /// <param name="value">The business input value.</param>
    /// <returns>The <see cref="ContextProbe"/>.</returns>
    public static ContextProbe Create(CoreEx.ExecutionContext executionContext, string value)
        => new(value, executionContext.CorrelationId, executionContext.TenantId, executionContext.User.UserName, CoreEx.ExecutionContext.TryGetCurrent(out var current) && ReferenceEquals(current, executionContext));
}
