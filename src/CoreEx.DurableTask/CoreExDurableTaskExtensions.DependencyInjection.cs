#pragma warning disable IDE0130 // Namespace does not match folder structure - this is by design.
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides <see cref="CoreEx.DurableTask"/> dependency injection extensions.
/// </summary>
public static class CoreExDurableTaskExtensions
{
    /// <summary>
    /// Adds a <b>singleton</b> service for the <see cref="CoreExExceptionPropertiesProvider"/> as the <see cref="IExceptionPropertiesProvider"/> where not already registered.
    /// </summary>
    /// <param name="services">The <see cref="IServiceCollection"/>.</param>
    /// <returns>The <see cref="IServiceCollection"/> for fluent-style method-chaining.</returns>
    /// <remarks>Enables <see cref="DurableRetry.CreateOptions"/> to classify failures using the CoreEx <see cref="IExtendedException.IsTransient"/> and <see cref="IExtendedException.IsError"/> flags.</remarks>
    public static IServiceCollection AddDurableTaskExceptionPropertiesProvider(this IServiceCollection services)
    {
        services.ThrowIfNull().TryAddSingleton<IExceptionPropertiesProvider, CoreExExceptionPropertiesProvider>();
        return services;
    }
}
