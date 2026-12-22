namespace CoreEx.Hosting;

/// <summary>
/// Describes a registered process-local (in-memory) capability whose usage limitations are logged as a warning at host start-up.
/// </summary>
/// <param name="Capability">The capability name (for example the implementation type name).</param>
/// <param name="Limitation">The explanation of why usage is limited and what to use instead.</param>
/// <remarks>Registered by in-memory registrations such as <see cref="Microsoft.Extensions.DependencyInjection.CoreExExtensions.AddMemoryOnlyHybridCache"/> and <see cref="Microsoft.Extensions.DependencyInjection.CoreExExtensions.AddInMemoryCoordination"/>; see <see cref="InMemoryUsageWarningHostedService"/>.</remarks>
public sealed record InMemoryUsageWarning(string Capability, string Limitation);
