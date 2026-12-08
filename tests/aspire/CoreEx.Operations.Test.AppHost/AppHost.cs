var builder = DistributedApplication.CreateBuilder(args);
if (!builder.ExecutionContext.IsRunMode)
    throw new NotSupportedException("This AppHost is only for local runtime tests.");

var runId = Guid.NewGuid().ToString("N");
builder.Configuration["Proof:RunId"] = runId;

var postgres = builder.AddExternalConnectionString("Postgres");
var serviceBus = builder.AddExternalConnectionString("ServiceBus");
foreach (var role in new[] { "api", "relay", "subscribe" })
{
    builder.AddProject<Projects.CoreEx_Operations_Test_Host>($"operations-{role}", options => options.ExcludeLaunchProfile = true)
        .WithHttpEndpoint(name: "http")
        .WithReference(postgres)
        .WithReference(serviceBus)
        .WithEnvironment("Proof__RunId", runId)
        .WithEnvironment("Proof__Role", role)
        .WithEnvironment("CoreEx__Host__SolutionName", "Proof")
        .WithEnvironment("CoreEx__Host__DomainName", "Proof");
}

builder.Build().Run();
