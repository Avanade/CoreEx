namespace CoreEx.AspNetCore.Hosting;

/// <summary>
/// Provides configuration options for the <see cref="HostedServiceBase"/> management endpoints.
/// </summary>
/// <remarks>Bound from the <see cref="ConfigurationSectionName"/> configuration section when the endpoints are mapped using <c>MapHostedServices</c>; configuration takes precedence over code-specified values.</remarks>
public class HostedServiceEndpointOptions
{
    /// <summary>
    /// Gets the configuration section name used to bind the options.
    /// </summary>
    public const string ConfigurationSectionName = "CoreEx:AspNetCore:HostedServices";

    /// <summary>
    /// Indicates whether the endpoints allow anonymous access when the host environment is <c>Development</c>.
    /// </summary>
    /// <remarks>Defaults to <see langword="false"/>; the endpoints then require authorization. The setting is ignored (with a warning) outside of the <c>Development</c> environment.</remarks>
    public bool AllowAnonymousInDevelopment { get; set; }
}
