var builder = DistributedApplication.CreateBuilder(args);

// Test.Aspire reaches HTTPS project endpoints through the AppHost's HttpClientFactory. Linux CI may not trust the ASP.NET Core dev certificate. This is AppHost-only development/test behavior; never use it in a production host.
if (builder.Environment.IsDevelopment())
    builder.DisableHttpCertificateValidation();

// IsRunMode: never surface this test-only resource in a published manifest (per the self-hosted WireMock.Net housekeeping note - see AppHost.cs's header comment).
//var mockhost = builder.AddMockHostProject<Projects.solution-name-underscore_Aspire_MockHost>("mock-host");

// Compose owns the infrastructure lifecycle; visible connection-string resources expose graph dependencies. Secret parameters retain the existing ConnectionStrings configuration and are not graph nodes.
// #if implement-postgres
var db = builder.AddExternalConnectionString("Postgres").WithIconName("DatabaseMultiple");
// #elif implement-cosmos
var db = builder.AddExternalConnectionString("Cosmos", endpointKey: "AccountEndpoint").WithIconName("DatabaseMultiple");
// #elif implement-sqlserver
var db = builder.AddExternalConnectionString("SqlServer").WithIconName("DatabaseMultiple");
// #endif
// #if implement-redis
var redis = builder.AddExternalConnectionString("redis").WithIconName("Database");
// #endif
// #if implement-servicebus
var serviceBus = builder.AddExternalConnectionString("ServiceBus").WithIconName("MailMultiple");
// #endif
// #if has-orchestrator
var durableTaskScheduler = builder.AddExternalConnectionString("DurableTaskScheduler").WithIconName("Flow");
// #endif

// === domain-name domain. ===
// #if has-api

builder.AddProject<Projects.solution-name-underscore_Api>("domain-name-lower-api")
// #if has-data-provider
    .WithReference(db)
// #endif
// #if implement-redis
    .WithReference(redis)
// #endif
    .AddEndpoints("/health/ready/detailed");
// #endif
// #if has-relay

builder.AddProject<Projects.solution-name-underscore_Relay>("domain-name-lower-relay")
// #if has-data-provider
    .WithReference(db)
// #endif
// #if implement-servicebus
    .WithReference(serviceBus)
// #endif
    .AddEndpoints("/health/ready/detailed")
    .AddHostedServiceSupport();
// #endif
// #if has-subscribe

builder.AddProject<Projects.solution-name-underscore_Subscribe>("domain-name-lower-subscribe")
// #if has-data-provider
    .WithReference(db)
// #endif
// #if implement-redis
    .WithReference(redis)
// #endif
// #if implement-servicebus
    .WithReference(serviceBus)
// #endif
    .AddEndpoints("/health/ready/detailed")
    .AddHostedServiceSupport();
// #endif
// #if has-orchestrator

builder.AddProject<Projects.solution-name-underscore_Orchestrator>("domain-name-lower-orchestrator")
    .WithHttpEndpoint(name: "http")
    .WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithReference(durableTaskScheduler)
    .AddEndpoints("/health/ready/detailed");
// #endif

builder.Build().Run();
