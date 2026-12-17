var builder = DistributedApplication.CreateBuilder(args);

// dotnet dev-certs https --trust is not fully supported on Linux, so the ASP.NET Core dev cert used by each
// project resource's https endpoint is not OS-trusted on Linux CI runners. Both the health check probes (via
// AddEndpoints) and AspireTesterBase's CreateHttpClient() resolve their HttpClient via this same DI container's
// IHttpClientFactory, so disabling certificate validation here (dev/test-only AppHost, never shipped) covers both.
builder.DisableHttpCertificateValidation();

// IsRunMode: never surface this test-only resource in a published manifest (per the self-hosted WireMock.Net housekeeping note - see AppHost.cs's header comment).
var mockhost = builder.AddMockHostProject<Projects.Contoso_Aspire_MockHost>("mock-host");

// Compose owns the infrastructure lifecycle; visible connection-string resources expose graph dependencies.
// The secret parameters retain the existing ConnectionStrings configuration and are not graph nodes.
var postgres = builder.AddExternalConnectionString("Postgres").WithIconName("DatabaseMultiple");
var sqlServer = builder.AddExternalConnectionString("SqlServer").WithIconName("DatabaseMultiple");
var redis = builder.AddExternalConnectionString("redis").WithIconName("Database");
var serviceBus = builder.AddExternalConnectionString("ServiceBus").WithIconName("MailMultiple");
var durableTask = builder.AddExternalConnectionString("DurableTaskScheduler").WithIconName("Flow");
var cosmos = builder.AddExternalConnectionString("Cosmos", endpointKey: "AccountEndpoint").WithIconName("DatabaseMultiple");
var ollama = builder.AddExternalService("ollama", builder.Configuration["Ollama:BaseAddress"].ThrowIfNullOrEmpty()).WithHttpHealthCheck("/api/tags");

// Customers domain.
var customersApi = builder.AddProject<Projects.Contoso_Customers_Api>("customers-api").WithReference(cosmos).WithReference(redis).AddEndpoints("/health/ready/detailed");
builder.AddProject<Projects.Contoso_Customers_Relay>("customers-relay").WithReference(cosmos).WithReference(serviceBus).AddEndpoints("/health/ready/detailed").AddHostedServiceSupport();

// Products domain.
var productSearchMode = builder.Configuration["Products:Search:Mode"] ?? "Hybrid";

var productsApi = builder.AddProject<Projects.Contoso_Products_Api>("products-api").WithReference(postgres).WithReference(redis).AddEndpoints("/health/ready/detailed");
productsApi.WithEnvironment("Products__Search__Mode", productSearchMode);
productsApi.WithReference(ollama).WithEnvironment("Ollama__BaseAddress", "http://ollama").WaitFor(ollama);

builder.AddProject<Projects.Contoso_Products_Relay>("products-relay").WithReference(postgres).WithReference(serviceBus).AddEndpoints("/health/ready/detailed").AddHostedServiceSupport();

var productsSubscribe = builder.AddProject<Projects.Contoso_Products_Subscribe>("products-subscribe").WithReference(postgres).WithReference(redis).WithReference(serviceBus).AddEndpoints("/health/ready/detailed").AddHostedServiceSupport();
productsSubscribe.WithEnvironment("Products__Search__Mode", productSearchMode);
productsSubscribe.WithReference(ollama).WithEnvironment("Ollama__BaseAddress", "http://ollama");

foreach (var setting in builder.Configuration.GetSection("Ollama:Resilience").AsEnumerable().Where(x => x.Value is not null))
{
    productsApi.WithEnvironment(setting.Key.Replace(":", "__"), setting.Value.ThrowIfNull());
    productsSubscribe.WithEnvironment(setting.Key.Replace(":", "__"), setting.Value.ThrowIfNull());
}

// Shopping domain.
// Note: shopping-api and shopping-subscribe call Products and Customers synchronously (see ProductsHttpClient and CustomersHttpClient). The appsettings default is the standalone
// "https://localhost:7200" (Products) / "https://localhost:7320" (Customers); here the logical "https+http://products-api" / "https+http://customers-api" is injected instead, and WithReference populates the
// "Services:products-api:*" / "Services:customers-api:*" configuration used by CoreEx's service-discovery-aware AddTypedHttpClient, so the resolved address
// always matches whichever endpoint/port the target actually binds to (regardless of launch profile), rather than a static guess.
var shoppingApi = builder.AddProject<Projects.Contoso_Shopping_Api>("shopping-api")
    .WithReference(sqlServer)
    .WithReference(redis)
    .WithReference(serviceBus)
    .WithReference(productsApi)
    .WithEnvironment("ProductsApi__BaseAddress", "https+http://products-api")
    .WithReference(customersApi)
    .WithEnvironment("CustomersApi__BaseAddress", "https+http://customers-api")
    .AddEndpoints("/health/ready/detailed");

builder.AddProject<Projects.Contoso_Shopping_Relay>("shopping-relay").WithReference(sqlServer).WithReference(serviceBus).AddEndpoints("/health/ready/detailed").AddHostedServiceSupport();

builder.AddProject<Projects.Contoso_Shopping_Subscribe>("shopping-subscribe")
    .WithReference(sqlServer)
    .WithReference(redis)
    .WithReference(serviceBus)
    .WithReference(productsApi)
    .WithEnvironment("ProductsApi__BaseAddress", "https+http://products-api")
    .WithReference(customersApi)
    .WithEnvironment("CustomersApi__BaseAddress", "https+http://customers-api")
    .AddEndpoints("/health/ready/detailed")
    .AddHostedServiceSupport()
    .WithMockHostEnvironment("SendGrid__BaseAddress", mockhost, "http");

builder.AddProject<Projects.Contoso_Mcp>("contoso-mcp")
    .WithReference(productsApi)
    .WithEnvironment("ProductsApi__BaseAddress", "https+http://products-api")
    .WithReference(shoppingApi)
    .WithEnvironment("ShoppingApi__BaseAddress", "https+http://shopping-api")
    .AddEndpoints("/health");

// Orders domain.
builder.AddProject<Projects.Contoso_Orders_Api>("orders-api").WithReference(sqlServer).WithReference(redis).WithReference(durableTask).AddEndpoints("/health/ready/detailed");
builder.AddProject<Projects.Contoso_Orders_Relay>("orders-relay").WithReference(sqlServer).WithReference(serviceBus).AddEndpoints("/health/ready/detailed").AddHostedServiceSupport();
builder.AddProject<Projects.Contoso_Orders_Subscribe>("orders-subscribe").WithReference(sqlServer).WithReference(redis).WithReference(serviceBus).WithReference(durableTask).AddEndpoints("/health/ready/detailed").AddHostedServiceSupport();
builder.AddProject<Projects.Contoso_Orders_Orchestrator>("orders-orchestrator").WithReference(sqlServer).WithReference(redis).WithReference(durableTask).AddEndpoints("/health/ready/detailed")
    .WithMockHostEnvironment("PaymentsApi__BaseAddress", mockhost, "http")
    .WithUrlForEndpoint("https", ep => { ep.Url = "http://localhost:8082"; ep.DisplayText = "DTS Dashboard"; });

// Run host.
var app = builder.Build();
await app.StartAsync();

await app.HttpMock("mock-host", "http")
    .Request(HttpMethod.Post, "v3/mail/send").WithAnyBody().Respond.WithAsync(HttpStatusCode.Accepted);

// Stand-in payment gateway (used by the Orders fulfilment saga); every payment is approved, captured and voidable.
await app.HttpMock("mock-host", "http")
    .Request(HttpMethod.Post, "api/payments/authorizations").WithAnyBody().Respond.WithJsonAsync(new { id = "AUTH-DEMO", status = "approved" });

await app.HttpMock("mock-host", "http")
    .Request(HttpMethod.Post, "api/payments/authorizations/AUTH-DEMO/capture").WithAnyBody().Respond.WithAsync(HttpStatusCode.OK);

await app.HttpMock("mock-host", "http")
    .Request(HttpMethod.Post, "api/payments/authorizations/AUTH-DEMO/void").WithNoBody().Respond.WithAsync(HttpStatusCode.OK);

await app.WaitForShutdownAsync();
