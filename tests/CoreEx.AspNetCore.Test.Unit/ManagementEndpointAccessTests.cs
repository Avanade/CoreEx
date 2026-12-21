namespace CoreEx.AspNetCore.Test.Unit;

public class ManagementEndpointAccessTests
{
    [TestCase("Development", "/health/live/detailed")]
    [TestCase("Development", "/hosted-services/all/status")]
    public async Task AnonymousInDevelopment_WhenAllowed(string environment, string path)
    {
        await using var app = await StartAsync(environment, allowAnonymous: true, authenticate: false);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task Startup_Throws_WhenAuthorizationRequiredWithoutScheme(bool hostedServices, bool allowAnonymousOutsideDevelopment)
    {
        var environment = allowAnonymousOutsideDevelopment ? "Production" : "Development";
        var act = async () => await StartAsync(environment, allowAnonymous: allowAnonymousOutsideDevelopment, authenticate: false, mapHealth: !hostedServices, mapHostedServices: hostedServices);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*require authorization, but no authentication scheme is registered*");
    }

    [TestCase("Production", true, "/health/live/detailed")]
    [TestCase("Production", true, "/hosted-services/all/status")]
    [TestCase("Development", false, "/health/live/detailed")]
    [TestCase("Development", false, "/hosted-services/all/status")]
    public async Task RequiresAuthorization_WhenNotAnonymous(string environment, bool allowAnonymous, string path)
    {
        await using var app = await StartAsync(environment, allowAnonymous, authenticate: true);
        using var client = app.GetTestClient();

        using var unauthenticated = await client.GetAsync(path);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(TestAuthenticationHandler.HeaderName, "admin");
        using var authenticated = await client.SendAsync(request);
        authenticated.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestCase("/health/live")]
    [TestCase("/health/startup")]
    [TestCase("/health/ready")]
    public async Task BasicHealthChecks_AlwaysAnonymous_WithFallbackPolicy(string path)
    {
        await using var app = await StartAsync("Production", allowAnonymous: false, authenticate: true, fallbackPolicy: true);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestCase("/health/live/detailed")]
    [TestCase("/hosted-services/all/status")]
    public async Task ConfigureDelegate_AppliedAfterDefault(string path)
    {
        await using var app = await StartAsync("Production", allowAnonymous: false, authenticate: true, configure: b => b.RequireAuthorization(p => p.RequireUserName("admin")));
        using var client = app.GetTestClient();

        using var forbidden = new HttpRequestMessage(HttpMethod.Get, path);
        forbidden.Headers.Add(TestAuthenticationHandler.HeaderName, "reader");
        using var forbiddenResponse = await client.SendAsync(forbidden);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var allowed = new HttpRequestMessage(HttpMethod.Get, path);
        allowed.Headers.Add(TestAuthenticationHandler.HeaderName, "admin");
        using var allowedResponse = await client.SendAsync(allowed);
        allowedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task Configuration_UsesHierarchicalSection()
    {
        await using var app = await StartAsync("Development", allowAnonymous: true, authenticate: false, detailedViaConfiguration: true);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/health/live/detailed");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// Builds and starts a test host with the management endpoints mapped.
    /// </summary>
    private static async Task<WebApplication> StartAsync(string environment, bool allowAnonymous, bool authenticate, bool mapHealth = true, bool mapHostedServices = true, Action<IEndpointConventionBuilder>? configure = null, bool detailedViaConfiguration = false, bool fallbackPolicy = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CoreEx:AspNetCore:HealthChecks:AllowAnonymousInDevelopment"] = allowAnonymous.ToString(),
            ["CoreEx:AspNetCore:HostedServices:AllowAnonymousInDevelopment"] = allowAnonymous.ToString()
        });

        if (detailedViaConfiguration)
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["CoreEx:AspNetCore:HealthChecks:AreDetailedEndpointsEnabled"] = "true" });

        builder.Services.AddExecutionContext().AddHttpWebApi().AddHostedServiceManager();
        builder.Services.AddHealthChecks().AddCheck("test", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy(), [nameof(CoreEx.HealthChecks.HealthCheckTags.Live)]);
        builder.Services.AddAuthorization(options =>
        {
            if (fallbackPolicy)
                options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        });
        if (authenticate)
            builder.Services.AddAuthentication(TestAuthenticationHandler.SchemeName).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(TestAuthenticationHandler.SchemeName, null);

        var app = builder.Build();
        if (authenticate)
            app.UseAuthentication();

        app.UseAuthorization();

        if (mapHealth)
            app.MapHealthChecks(detailedViaConfiguration ? null : new AspNetCore.HealthChecks.HealthCheckOptions { AreDetailedEndpointsEnabled = true }, configure);

        if (mapHostedServices)
            app.MapHostedServices(groupConfigure: configure);

        await app.StartAsync();
        return app;
    }

    /// <summary>
    /// Authenticates requests using the user name supplied within a test header.
    /// </summary>
    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        /// <summary>
        /// Gets the authentication scheme name.
        /// </summary>
        public const string SchemeName = "Test";

        /// <summary>
        /// Gets the header name containing the user name.
        /// </summary>
        public const string HeaderName = "X-Test-User";

        /// <inheritdoc/>
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(HeaderName, out var user))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Name, user.ToString())], SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new System.Security.Claims.ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
