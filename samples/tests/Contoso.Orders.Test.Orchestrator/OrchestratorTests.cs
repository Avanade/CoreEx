namespace Contoso.Orders.Test.Orchestrator;

/// <summary>
/// Executes the real orchestrator and activities (registered via <see cref="OrderTasks.Register"/>) using the UnitTestEx in-memory Durable Task host; activities use the host's application services against the real database.
/// </summary>
public class OrchestratorTests : WithApiTester<Contoso.Orders.Orchestrator.Program>
{
    private const string SqlConnectionString = "Data Source=127.0.0.1,1433;Initial Catalog=Contoso;User id=sa;Password=yourStrong(!)Password;TrustServerCertificate=true";

    /// <inheritdoc/>
    /// <remarks>Removes the host's Durable Task Scheduler worker before the host is built; the in-memory host executes the orchestrations instead.</remarks>
    protected override void OnConfiguration() => Test.UseDurableTask();

    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.MigrateSqlServerDataAsync<TestData>(DbMigration.ConfigureMigrationArgs, SqlConnectionString).ConfigureAwait(false);
        await Test.ClearFusionCacheAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task OrderProcess_Confirms()
    {
        await using var run = await Test.DurableTask().ConfigureRegistryFromHost()
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
            .StartAsync(CreateInput("ORD-2002"));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be("C");

        // The order is confirmed and the 'confirmed' event is enqueued to the outbox within the same transaction.
        using var scope = Test.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IOrderService>().GetAsync("ORD-2002"))!.StatusCode.Should().Be("C");
        (await CountOutboxEventsAsync("contoso.orders.order.confirmed.v1", "ORD-2002")).Should().Be(1);
    }

    [Test]
    public async Task OrderProcess_RetriesAfterTransientFailure()
    {
        var attempts = 0;
        await using var run = await Test.DurableTask().ConfigureRegistry(registry => registry.AddOrchestrator<OrderProcessOrchestrator>())
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
            .Activity<DurableInput<string>, string?>(nameof(ConfirmOrderActivity), (_, _) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    throw new TransientException();

                return "C";
            })
            .StartAsync(CreateInput("ORD-2001"));

        var result = await run.WaitForCompletionAsync(TimeSpan.FromSeconds(30));
        result.AssertCompleted();
        result.Output.Should().Be("C");
        attempts.Should().Be(2);
    }

    [Test]
    public async Task OrderProcess_NotSubmitted_FailsWithoutRetry()
    {
        var sw = Stopwatch.StartNew();
        await using var run = await Test.DurableTask().ConfigureRegistryFromHost()
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
            .StartAsync(CreateInput("ORD-1001"));

        // A business failure is deterministic; it is not retried (the first retry interval is five seconds).
        var result = await run.WaitForCompletionAsync();
        result.AssertFailed().AssertFailureCausedBy<BusinessException>();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Creates the orchestration input (as the order processing adapter would).
    /// </summary>
    private static DurableInput<OrderProcessRequest> CreateInput(string orderId) => new() { Context = new DurableContext { CorrelationId = Guid.NewGuid().ToString() }, Value = new OrderProcessRequest(orderId) };

    /// <summary>
    /// Counts the outbox events for the specified title and key.
    /// </summary>
    private static async Task<int> CountOutboxEventsAsync(string title, string key)
    {
        await using var conn = new SqlConnection(SqlConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT COUNT(*) FROM [Orders].[Outbox] WHERE [Event] LIKE @title AND [Event] LIKE @key", conn);
        cmd.Parameters.AddWithValue("@title", $"%\"{title}\"%");
        cmd.Parameters.AddWithValue("@key", $"%\"{key}\"%");
        return (int)(await cmd.ExecuteScalarAsync())!;
    }
}
