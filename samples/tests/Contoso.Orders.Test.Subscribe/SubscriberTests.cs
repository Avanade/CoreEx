namespace Contoso.Orders.Test.Subscribe;

/// <summary>
/// NOTE: Using the ServiceBusSubscribedSubscriber bypasses the need to actually send a message to the Service Bus, instead it simulates the receive of a message.
/// The orchestration start is real (an intra-domain dependency) against the Durable Task Scheduler emulator; no worker runs, so the started instance remains pending and is purged.
/// </summary>
public class SubscriberTests : WithApiTester<Contoso.Orders.Subscribe.Program>
{
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.MigrateSqlServerDataAsync<TestData>(DbMigration.ConfigureMigrationArgs).ConfigureAwait(false);
        await Test.ClearFusionCacheAsync().ConfigureAwait(false);
        await Test.ResetAzureServiceBusAsync(Common.ServiceBus.GetQueues(), Common.ServiceBus.GetTopicsAndSubscriptions()).ConfigureAwait(false);
        Test.UseExpectedSqlServerOutboxPublisher();
    }

    [Test]
    public void OrderProcess_Submitted_Starts() => Test.Scoped(async test =>
    {
        var client = test.Services.GetRequiredService<DurableTaskClient>();
        await PurgeAsync(client, "ORD-2001");

        try
        {
            // Receive the 'process' command for a submitted order; the orchestration should be started using the order identifier as the instance identifier.
            await ReceiveAsync(test.Services, "ORD-2001");

            var instance = await client.GetInstanceAsync("ORD-2001");
            instance.Should().NotBeNull();
            instance!.Name.Should().Be(Contoso.Orders.Infrastructure.Adapters.Processing.OrderProcessAdapter.OrchestratorName);

            // A redelivered command is idempotent; the existing instance is retained.
            await ReceiveAsync(test.Services, "ORD-2001");
            (await client.GetInstanceAsync("ORD-2001"))!.CreatedAt.Should().Be(instance.CreatedAt);
        }
        finally
        {
            await PurgeAsync(client, "ORD-2001");
        }
    });

    [Test]
    public void OrderProcess_NotSubmitted_Ignored() => Test.Scoped(async test =>
    {
        // A command for an order that is not (or no longer) submitted is ignored; no orchestration is started.
        var client = test.Services.GetRequiredService<DurableTaskClient>();
        await ReceiveAsync(test.Services, "ORD-1001");
        await ReceiveAsync(test.Services, "ORD-3001");
        await ReceiveAsync(test.Services, "ORD-404");

        (await client.GetInstanceAsync("ORD-1001")).Should().BeNull();
        (await client.GetInstanceAsync("ORD-3001")).Should().BeNull();
        (await client.GetInstanceAsync("ORD-404")).Should().BeNull();
    });

    [Test]
    public void Unsubscribed_Error() => Test.Scoped(test =>
    {
        var sbm = Test.CreateCloudEventFrom(EventData.CreateCommand("orders", "order", "unknown").WithKey("abc")).ToServiceBusReceivedMessage();

        test.Run(async _ =>
        {
            var r = await test.Services.GetRequiredService<ServiceBusSubscribedSubscriber>().ReceiveAsync(sbm);
            r.IsFailure.Should().BeTrue();
            r.Error.Should().BeOfType<EventSubscriberHandledException>().Subject.ErrorHandling.Should().Be(ErrorHandling.CompleteAsSilent);
        }).AssertSuccess();
    });

    /// <summary>
    /// Simulates the receipt of the 'process' command for the specified order.
    /// </summary>
    private async Task ReceiveAsync(IServiceProvider services, string orderId)
    {
        var sbm = Test.CreateCloudEventFrom(EventData.CreateCommand("orders", "order", "process").WithKey(orderId)).ToServiceBusReceivedMessage();
        var r = await services.GetRequiredService<ServiceBusSubscribedSubscriber>().ReceiveAsync(sbm);
        r.IsSuccess.Should().BeTrue();
    }

    /// <summary>
    /// Terminates and purges the orchestration instance where it exists.
    /// </summary>
    private static async Task PurgeAsync(DurableTaskClient client, string instanceId)
    {
        var instance = await client.GetInstanceAsync(instanceId);
        if (instance is null)
            return;

        if (!instance.IsCompleted)
        {
            await client.TerminateInstanceAsync(instanceId);
            await client.WaitForInstanceCompletionAsync(instanceId);
        }

        await client.PurgeInstanceAsync(instanceId);
    }
}
