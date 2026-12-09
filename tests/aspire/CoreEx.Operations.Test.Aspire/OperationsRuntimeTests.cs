namespace CoreEx.Operations.Test.Aspire;

[TestFixture, NonParallelizable]
public sealed class OperationsRuntimeTests : WithAspireTester<Projects.CoreEx_Operations_Test_AppHost>
{
    private string _runId = string.Empty;
    private NpgsqlDataSource? _database;
    private ServiceBusAdministrationClient? _admin;
    private ServiceBusClient? _serviceBus;
    private HttpClient? _api;
    private HttpClient? _subscriber;
    private bool _schemaCreated;
    private bool _commandQueueCreated;
    private bool _outputQueueCreated;

    private string Schema => $"operation_proof_{_runId}";
    private string OutputQueue => $"operation-proof-{_runId}";
    private string CommandQueue => $"{OutputQueue}-proof";

    [OneTimeSetUp]
    public async Task StartAsync() => await Test.GetDistributedApplicationAsync().ConfigureAwait(false);

    protected override async Task OnBeforeStartAsync(DistributedApplication app)
    {
        var configuration = app.Services.GetRequiredService<IConfiguration>();
        _runId = configuration["Proof:RunId"] ?? throw new InvalidOperationException("The proof run identifier is missing.");
        if (!Guid.TryParseExact(_runId, "N", out _))
            throw new InvalidOperationException("The proof run identifier is invalid.");

        var connectionString = await AspireTesterBase.GetConnectionStringAsync(app, "Postgres").ConfigureAwait(false)
            ?? throw new InvalidOperationException("The proof PostgreSQL connection is missing.");
        var serviceBusConnection = await AspireTesterBase.GetConnectionStringAsync(app, "ServiceBus").ConfigureAwait(false)
            ?? throw new InvalidOperationException("The proof Service Bus connection is missing.");
        var postgres = new NpgsqlConnectionStringBuilder(connectionString);
        if (!IsLoopback(postgres.Host))
            throw new InvalidOperationException("The proof requires a local PostgreSQL connection.");

        var bus = new DbConnectionStringBuilder { ConnectionString = serviceBusConnection };
        if (!bus.TryGetValue("Endpoint", out var endpointValue) || !Uri.TryCreate(endpointValue?.ToString(), UriKind.Absolute, out var endpoint)
            || endpoint.Scheme != "sb" || !endpoint.IsLoopback || endpoint.AbsolutePath != "/"
            || !bus.TryGetValue("UseDevelopmentEmulator", out var emulatorValue) || !bool.TryParse(emulatorValue?.ToString(), out var emulator) || !emulator)
            throw new InvalidOperationException("The proof requires a local Service Bus emulator connection.");

        var adminPort = configuration.GetValue<int>("Proof:ServiceBusAdminPort");
        if (adminPort is < 1 or > 65535)
            throw new InvalidOperationException("The proof Service Bus emulator administration port is invalid.");

        _database = NpgsqlDataSource.Create(connectionString);
        _admin = new ServiceBusAdministrationClient(UnitTestExExtensions.CreateAzureServiceBusAdminConnectionString(serviceBusConnection, adminPort));
        _serviceBus = new ServiceBusClient(serviceBusConnection);

        await ExecuteAsync($"CREATE SCHEMA \"{Schema}\"").ConfigureAwait(false);
        _schemaCreated = true;
        foreach (var batch in await CoreExMigrationTestHelper.GetPostgresOperationsAsync(Schema, "operation").ConfigureAwait(false))
            await ExecuteAsync(batch).ConfigureAwait(false);

        foreach (var batch in await CoreExMigrationTestHelper.GetPostgresOutboxAsync(Schema).ConfigureAwait(false))
            await ExecuteAsync(batch).ConfigureAwait(false);

        foreach (var resource in new[] { "OutboxEnqueue.pgsql", "OutboxLeaseAcquire.pgsql", "OutboxLeaseRelease.pgsql", "OutboxBatchClaim.pgsql", "OutboxBatchComplete.pgsql", "OutboxBatchCancel.pgsql" })
            await ExecuteAsync((await ReadResourceAsync(resource).ConfigureAwait(false)).Replace("products", Schema, StringComparison.Ordinal)).ConfigureAwait(false);

        await ExecuteAsync($"CREATE TABLE \"{Schema}\".\"business\" (id uuid PRIMARY KEY)").ConfigureAwait(false);
        await _admin.CreateQueueAsync(CommandQueue).ConfigureAwait(false);
        _commandQueueCreated = true;
        await _admin.CreateQueueAsync(OutputQueue).ConfigureAwait(false);
        _outputQueueCreated = true;
    }

    protected override async Task OnAfterStartAsync(DistributedApplication app)
    {
        await app.WaitForResourceAsync(["operations-api", "operations-relay", "operations-subscribe"]).ConfigureAwait(false);
        _api = app.CreateHttpClient("operations-api", "http");
        _subscriber = app.CreateHttpClient("operations-subscribe", "http");
    }

    [Test]
    public async Task HttpOutboxBrokerSubscriber_RedeliveryCommitsOnlyFencedSuccess()
    {
        var id = Guid.NewGuid();
        var api = _api ?? throw new InvalidOperationException("The proof API did not start.");
        using var accepted = await api.PostAsJsonAsync("/api/submit", new ProofCommand(id)).ConfigureAwait(false);
        accepted.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var location = accepted.Headers.GetValues("Operation-Location").Single();
        using var initial = JsonDocument.Parse(await accepted.Content.ReadAsStringAsync().ConfigureAwait(false));
        initial.RootElement.GetProperty("status").GetString().Should().Be("accepted");

        JsonDocument? status = null;
        try
        {
            for (var attempt = 0; attempt < 120; attempt++)
            {
                using var response = await api.GetAsync(location).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                status?.Dispose();
                status = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                var current = status.RootElement.GetProperty("status").GetString();
                if (current == "succeeded")
                    break;

                if (current is "failed" or "canceled" or "expired")
                    Assert.Fail($"The proof operation finished as {current}.");

                await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }

            status.Should().NotBeNull();
            status!.RootElement.GetProperty("status").GetString().Should().Be("succeeded");
            status.RootElement.GetProperty("message").GetString().Should().Be("completed");
            var resultLocation = status.RootElement.GetProperty("resultLocation").GetString() ?? throw new InvalidOperationException("The operation has no result location.");
            resultLocation.Should().EndWith($"/api/results/{id:D}");
            using var result = await api.GetAsync(resultLocation).ConfigureAwait(false);
            result.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            status?.Dispose();
        }

        var attempts = await _subscriber!.GetFromJsonAsync<ProofAttemptJournal.Attempt[]>($"/proof/attempts/{id:D}").ConfigureAwait(false);
        attempts.Should().NotBeNull().And.HaveCount(2);
        attempts![0].Number.Should().Be(1);
        attempts[1].Number.Should().Be(2);
        attempts[0].InProcessAttempt.Should().Be(0);
        attempts[1].InProcessAttempt.Should().Be(0);
        attempts[0].Scope.Should().NotBe(attempts[1].Scope);
        attempts[1].PriorProgress.Should().Be("first attempt");
        (await ScalarAsync($"SELECT COUNT(*)::int FROM \"{Schema}\".\"business\" WHERE id = @Id", id).ConfigureAwait(false)).Should().Be(1);
        await using var receiver = _serviceBus!.CreateReceiver(OutputQueue);
        var output = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        output.Should().NotBeNull();
        output!.Subject.Should().Be("proof.work.completed");
        output.Body.ToString().Should().Contain(id.ToString("D"));
        await receiver.CompleteMessageAsync(output).ConfigureAwait(false);
        (await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false)).Should().BeNull();
        await AssertRelayedOnceAsync(OutputQueue).ConfigureAwait(false);
        await AssertRelayedOnceAsync(CommandQueue).ConfigureAwait(false);
    }

    [OneTimeTearDown]
    public async Task TearDownAsync()
    {
        _api?.Dispose();
        _subscriber?.Dispose();
        try
        {
            await DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (_serviceBus is not null)
                    await _serviceBus.DisposeAsync().ConfigureAwait(false);

                if (_admin is not null && _commandQueueCreated)
                    await _admin.DeleteQueueAsync(CommandQueue).ConfigureAwait(false);

                if (_admin is not null && _outputQueueCreated)
                    await _admin.DeleteQueueAsync(OutputQueue).ConfigureAwait(false);
            }
            finally
            {
                if (_database is not null)
                {
                    if (_schemaCreated)
                        await ExecuteAsync($"DROP SCHEMA \"{Schema}\" CASCADE").ConfigureAwait(false);

                    await _database.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    private static bool IsLoopback(string? host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));

    private async Task AssertRelayedOnceAsync(string destination)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var completed = await ScalarAsync($"SELECT COUNT(*)::int FROM \"{Schema}\".\"outbox\" WHERE destination = @Destination AND status = 2", destination).ConfigureAwait(false);
            if (completed == 1)
            {
                (await ScalarAsync($"SELECT COUNT(*)::int FROM \"{Schema}\".\"outbox\" WHERE destination = @Destination", destination).ConfigureAwait(false)).Should().Be(1);
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
        }

        throw new TimeoutException($"The outbox did not finish relaying the message to {destination}.");
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = await _database!.OpenConnectionAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<int> ScalarAsync(string sql, object value)
    {
        await using var connection = await _database!.OpenConnectionAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(value is Guid ? "Id" : "Destination", value);
        return (int)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private static async Task<string> ReadResourceAsync(string suffix)
    {
        var assembly = typeof(OperationsRuntimeTests).Assembly;
        var name = assembly.GetManifestResourceNames().Single(x => x.EndsWith(suffix, StringComparison.Ordinal));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing resource {suffix}."));
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }
}
