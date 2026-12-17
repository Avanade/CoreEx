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
        var service = scope.ServiceProvider.GetRequiredService<IOrderService>();
        var confirmed = (await service.GetAsync("ORD-2002"))!;
        confirmed.StatusCode.Should().Be("C");
        (await CountOutboxEventsAsync("contoso.orders.order.confirmed.v1", "ORD-2002")).Should().Be(1);

        // A redelivered confirmation (e.g. the activity re-executes after its commit but before Durable Task records completion) is a no-op: no update and no further event.
        var reconfirmed = await service.ConfirmAsync("ORD-2002");
        reconfirmed.StatusCode.Should().Be("C");
        reconfirmed.ETag.Should().Be(confirmed.ETag);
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
        // The activity delegates to the real application service (counting the attempts) so the genuine business failure is classified by the retry policy.
        var attempts = 0;
        await using var run = await Test.DurableTask().ConfigureRegistry(registry => registry.AddOrchestrator<OrderProcessOrchestrator>())
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
            .Activity<DurableInput<string>, string?>(nameof(ConfirmOrderActivity), async (_, input) =>
            {
                Interlocked.Increment(ref attempts);
                using var scope = Test.Services.CreateScope();
                return (await scope.ServiceProvider.GetRequiredService<IOrderService>().ConfirmAsync(input.Value!)).StatusCode;
            })
            .StartAsync(CreateInput("ORD-1001"));

        // A business failure is deterministic; the orchestration fails after a single attempt (it is not retried).
        var result = await run.WaitForCompletionAsync();
        result.AssertFailed().AssertFailureCausedBy<BusinessException>();
        attempts.Should().Be(1);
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
