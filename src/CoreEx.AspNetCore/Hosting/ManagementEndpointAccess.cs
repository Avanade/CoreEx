namespace CoreEx.AspNetCore.Hosting;

/// <summary>
/// Applies the consistent access rules for administrative and diagnostic endpoints.
/// </summary>
/// <remarks>Endpoints allow anonymous access only where explicitly configured and the host environment is <c>Development</c>; otherwise, they require authorization and an authentication scheme must be registered.</remarks>
internal static class ManagementEndpointAccess
{
    /// <summary>
    /// Determines whether the endpoints allow anonymous access; otherwise, ensures that an authentication scheme is available to secure them.
    /// </summary>
    /// <param name="services">The <see cref="IServiceProvider"/>.</param>
    /// <param name="loggerCategory">The logger category name.</param>
    /// <param name="description">The endpoints description used for logging and errors.</param>
    /// <param name="settingName">The fully-qualified configuration setting name.</param>
    /// <param name="allowAnonymousInDevelopment">Indicates whether anonymous access has been requested for the <c>Development</c> environment.</param>
    /// <returns><see langword="true"/> where anonymous access is allowed; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown where authorization is required and no authentication scheme is registered.</exception>
    public static bool AllowsAnonymous(IServiceProvider services, string loggerCategory, string description, string settingName, bool allowAnonymousInDevelopment)
    {
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger(loggerCategory);
        var isDevelopment = services.GetService<IHostEnvironment>()?.IsDevelopment() ?? false;

        if (allowAnonymousInDevelopment && isDevelopment)
        {
            logger?.LogWarning("The {Endpoints} allow anonymous access as '{Setting}' is enabled within the Development environment.", description, settingName);
            return true;
        }

        if (allowAnonymousInDevelopment)
            logger?.LogWarning("The '{Setting}' setting is ignored as the environment is not Development; the {Endpoints} require authorization.", settingName, description);

        if (!HasAuthenticationScheme(services))
            throw new InvalidOperationException($"The {description} require authorization, but no authentication scheme is registered. Register an authentication scheme (for example, using 'AddAuthentication'); or, for local development only, set '{settingName}' to true within the Development environment.");

        return false;
    }

    /// <summary>
    /// Applies either anonymous access or the default authorization requirement to the <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">The <see cref="IEndpointConventionBuilder"/>.</param>
    /// <param name="allowAnonymous">Indicates whether anonymous access is allowed.</param>
    public static void Apply(IEndpointConventionBuilder builder, bool allowAnonymous)
    {
        if (allowAnonymous)
            builder.AllowAnonymous();
        else
            builder.RequireAuthorization();
    }

    /// <summary>
    /// Indicates whether at least one authentication scheme is registered.
    /// </summary>
    private static bool HasAuthenticationScheme(IServiceProvider services)
        => services.GetService<IAuthenticationSchemeProvider>() is { } provider && provider.GetAllSchemesAsync().GetAwaiter().GetResult().Any();
}
