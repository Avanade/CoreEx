[assembly: OneOffTestSetUp(typeof(Contoso.Products.Test.Api.TestUserSetUp))]

namespace Contoso.Products.Test.Api;

/// <summary>
/// Authenticates each API test request as the UnitTestEx test user (<c>Test.Http().WithUser(...)</c>, otherwise <see cref="TestSetUp.DefaultUserName"/>); stands in for real host authentication, which the sample does not register.
/// </summary>
/// <remarks>An empty user name (<c>WithUser(string.Empty)</c>) results in an anonymous request.</remarks>
public class TestUserSetUp : OneOffTestSetUpBase
{
    /// <summary>
    /// Gets the request header that names the authenticated test user.
    /// </summary>
    public const string HeaderName = "X-Test-User";

    /// <inheritdoc/>
    public override void SetUp()
    {
        TestSetUp.Default.OnBeforeHttpRequestMessageSendAsync = (request, user, _) =>
        {
            if (!string.IsNullOrEmpty(user))
                request.Headers.Add(HeaderName, user);

            return Task.CompletedTask;
        };

        TestSetUp.Extensions.Add(new TestUserExtension());
    }

    /// <summary>
    /// Registers the <see cref="TestUserStartupFilter"/> with every tester host.
    /// </summary>
    private sealed class TestUserExtension : TesterExtensionsConfig
    {
        /// <inheritdoc/>
        public override void ConfigureServices(TesterBase owner, IServiceCollection services) => services.AddTransient<IStartupFilter, TestUserStartupFilter>();
    }

    /// <summary>
    /// Sets the <see cref="Microsoft.AspNetCore.Http.HttpContext.User"/> from the <see cref="HeaderName"/> request header.
    /// </summary>
    private sealed class TestUserStartupFilter : IStartupFilter
    {
        /// <inheritdoc/>
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(HeaderName, out var user) && !string.IsNullOrWhiteSpace(user))
                    context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, user.ToString())], "Test"));

                return nextMiddleware(context);
            });

            next(app);
        };
    }
}
