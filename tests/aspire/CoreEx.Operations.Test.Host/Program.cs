namespace CoreEx.Operations.Test.Host;

/// <summary>Runs a test-only API, relay or subscriber role.</summary>
public static class Program
{
    /// <summary>Configures the selected host role.</summary>
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var runId = builder.Configuration["Proof:RunId"];
        if (!Guid.TryParseExact(runId, "N", out _))
            throw new InvalidOperationException("Proof:RunId must be a GUID in N format.");

        var schema = $"operation_proof_{runId}";
        var destination = $"operation-proof-{runId}";
        var role = builder.Configuration["Proof:Role"];
        builder.AddHostSettings();
        builder.AddAzureNpgsqlDataSource("Postgres");
        builder.Services.AddExecutionContext().AddHttpWebApi().AddHostedServiceManager();
        builder.Services.AddPostgresDatabase().AddPostgresUnitOfWork().AddPostgresOperationStore(schema: schema);
        builder.Services.AddEventFormatter().AddNamedDestinationProvider(destination);

        if (role == "relay")
        {
            builder.AddAzureServiceBusClient("ServiceBus");
            builder.Services.AddAzureServiceBusPublisher().AddPostgresOutboxRelay((_, relay) => relay.SetStatementsByConvention(schema));
            builder.AddPostgresOutboxRelayHostedService(servicesCount: 1, configure: (_, relay) => relay.ExecutionContextConfigure = context => context.TenantId = "proof-tenant");
        }
        else
        {
            builder.Services.AddPostgresOutboxPublisher((_, publisher) => publisher.SetStatementByConvention(schema));
            if (role == "api")
                builder.Services.AddCoreExOperationType<ProofCommand>("proof-submit");
            else if (role == "subscribe")
            {
                builder.AddAzureServiceBusClient("ServiceBus");
                builder.Services.AddSingleton<ProofAttemptJournal>().AddScoped<ProofAttemptScope>().AddScoped<ProofSubscriber>();
                builder.Services.AddSubscribedManager((_, manager) => manager.AddSubscriber<ProofSubscriber>());
                builder.Services.AzureServiceBusReceiving()
                    .WithReceiver(_ =>
                    {
                        var options = ServiceBusReceiverOptions.CreateForQueue($"{destination}-proof");
                        options.ExecutionContextConfigure = context => context.TenantId = "proof-tenant";
                        options.MessageResiliency = ServiceBusReceiverResiliency.CreateMessageRetryResiliency(TimeSpan.FromMilliseconds(100), 2);
                        return options;
                    })
                    .WithSubscribedSubscriber((_, subscriber) => subscriber.Behaviors.Add(new DatabaseOperationSubscriberBehavior()))
                    .WithHostedService()
                    .Build();
            }
            else
                throw new InvalidOperationException("Proof:Role must be api, relay or subscribe.");
        }

        var app = builder.Build();
        app.UseCoreExExceptionHandler();
        app.UseExecutionContext((_, context) =>
        {
            context.TenantId = "proof-tenant";
            context.User = new AuthenticationUser { Type = AuthenticationType.AccountUser, Id = "proof-user", UserName = "proof-user" };
            return Task.CompletedTask;
        });
        app.MapGet("/health", () => HttpResults.Ok());

        if (role == "api")
        {
            app.MapPost("/api/submit", (HttpRequest request, WebApi webApi, CancellationToken cancellationToken) =>
                webApi.PublishAsync(request, WebApiPublishOptions.Create<ProofCommand>()
                    .WithEventFactory(value => EventData.CreateCommandWith("Proof", value, "submit").WithTitle("proof.command.submit").WithSource(new Uri("urn:proof")).WithKey(value.Id.ToString("D"))),
                    cancellationToken)).WithPublishTracking();

            app.MapCoreExOperations();
            app.MapGet("/api/results/{id:guid}", async (Guid id, PostgresDatabase database, CancellationToken cancellationToken) =>
            {
                var count = await database.Statement($"SELECT COUNT(*)::int FROM \"{schema}\".\"business\" WHERE id = @Id").Param("Id", id, DbType.Guid).ScalarAsync<int>(cancellationToken).ConfigureAwait(false);
                return count == 1 ? HttpResults.Ok(new { id }) : HttpResults.NotFound();
            });
        }
        else if (role == "subscribe")
            app.MapGet("/proof/attempts/{id:guid}", (Guid id, ProofAttemptJournal journal) => journal.Get(id));

        await app.RunAsync().ConfigureAwait(false);
    }
}
