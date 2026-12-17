namespace Contoso.Orders.Test.Subscribe;

/// <summary>
/// NOTE: Using the ServiceBusSubscribedSubscriber bypasses the need to actually send a message to the Service Bus, instead it simulates the receive of a message.
/// The orchestration start is real (an intra-domain dependency) against the Durable Task Scheduler emulator; no worker runs, so a started instance remains pending and is purged.
/// </summary>
[NonParallelizable]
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
    public void BasketCheckedOut_PlacesOrder() => Test.Scoped(async test =>
    {
        var id = Guid.NewGuid().ToString();
        var ed = CreateCheckedOutEvent(id);

        // The order is placed; the 'placed' event (to the shared topic) and the self-addressed 'process' command (which starts the saga) are published atomically via the outbox.
        test.ExpectSqlServerOutboxEvents(e => e.Assert(events =>
            {
                events.Should().HaveCount(2);
                events.Should().ContainSingle(x => x.Destination == "contoso" && x.Event.Type == "contoso.orders.order.placed.v1");
                events.Should().ContainSingle(x => x.Destination == Common.ServiceBus.CommandQueue && x.Event.Type == "contoso.orders.order.process");
            }))
            .Run(_ => ReceiveAsync(test.Services, "subscriber-events", ed)).AssertSuccess();

        var order = await test.Services.GetRequiredService<IOrderService>().GetAsync(id);
        order.Should().NotBeNull();
        order!.StatusCode.Should().Be(OrderStatus.Placed);
        order.CustomerId.Should().Be("CUST-9001");
        order.Total.Should().Be(258m);
        order.ShippingAddress!.City.Should().Be("Sydney");
        order.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new OrderItem { Id = $"{id}-1", ProductId = "PROD-19", Sku = "SHIMANO-XT-M8100-RD", Text = "Shimano Deore XT M8100 Rear Derailleur", Quantity = 2, UnitOfMeasureCode = "EA", UnitPrice = 129, Total = 258 });

        // A redelivered (duplicate) event is a no-op; nothing further is published (a new scope, as an outbox publisher is single-use).
        Test.Scoped(test2 => test2.ExpectNoSqlServerOutboxEvents().Run(_ => ReceiveAsync(test2.Services, "subscriber-events", ed)).AssertSuccess());
    });

    [Test]
    public void BasketCheckedOut_Invalid_DeadLettered() => Test.Scoped(test =>
    {
        var ed = new EventData().WithTitle("contoso.shopping.basket.checkedout.v1").WithKey("BSK-INVALID").WithValue(new Basket { Id = "BSK-INVALID" });
        var sbm = Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage();

        test.ExpectNoSqlServerOutboxEvents().Run(async _ =>
        {
            var r = await test.Services.GetRequiredKeyedService<ServiceBusSubscribedSubscriber>("subscriber-events").ReceiveAsync(sbm);
            r.IsFailure.Should().BeTrue();
            r.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
        }).AssertSuccess();
    });

    [Test]
    public void OrderProcess_Placed_Starts() => Test.Scoped(async test =>
    {
        var client = test.Services.GetRequiredService<DurableTaskClient>();
        await PurgeAsync(client, "ORD-2001");

        try
        {
            // Receive the 'process' command for a placed order; the saga is started using the order identifier as the instance identifier.
            await ReceiveAsync(test.Services, "subscriber-commands", CreateProcessCommand("ORD-2001"));

            var instance = await client.GetInstanceAsync("ORD-2001");
            instance.Should().NotBeNull();
            instance!.Name.Should().Be(Contoso.Orders.Infrastructure.Adapters.Processing.OrderProcessAdapter.OrchestratorName);

            // A redelivered command is idempotent; the existing instance is retained.
            await ReceiveAsync(test.Services, "subscriber-commands", CreateProcessCommand("ORD-2001"));
            (await client.GetInstanceAsync("ORD-2001"))!.CreatedAt.Should().Be(instance.CreatedAt);
        }
        finally
        {
            await PurgeAsync(client, "ORD-2001");
        }
    });

    [Test]
    public void OrderProcess_NotPlaced_Ignored() => Test.Scoped(async test =>
    {
        // A command for an order that is not (or no longer) placed is ignored; no saga is started.
        var client = test.Services.GetRequiredService<DurableTaskClient>();
        foreach (var id in new[] { "ORD-3001", "ORD-4001", "ORD-404" })
        {
            await ReceiveAsync(test.Services, "subscriber-commands", CreateProcessCommand(id));
            (await client.GetInstanceAsync(id)).Should().BeNull();
        }
    });

    [Test]
    public void ShipmentReply_NoInstance_Completed() => Test.Scoped(async test =>
    {
        // A (late or duplicate) reply for an order whose saga does not exist is completed (and logged), not failed.
        await ReceiveAsync(test.Services, "subscriber-commands", CreateShipmentReply("ORD-404"));
    });

    [Test]
    public void ShipmentReply_Pending_Raised() => Test.Scoped(async test =>
    {
        var client = test.Services.GetRequiredService<DurableTaskClient>();
        var id = Guid.NewGuid().ToString();

        try
        {
            // The reply is raised as an external event on the awaiting (here, pending) saga instance.
            await client.ScheduleNewOrchestrationInstanceAsync(Contoso.Orders.Infrastructure.Adapters.Processing.OrderProcessAdapter.OrchestratorName, new Microsoft.DurableTask.StartOrchestrationOptions(id));
            await ReceiveAsync(test.Services, "subscriber-commands", CreateShipmentReply(id));
        }
        finally
        {
            await PurgeAsync(client, id);
        }
    });

    [Test]
    public void Unsubscribed_Error() => Test.Scoped(test =>
    {
        var sbm = Test.CreateCloudEventFrom(EventData.CreateCommand("orders", "order", "unknown").WithKey("abc")).ToServiceBusReceivedMessage();

        test.Run(async _ =>
        {
            var r = await test.Services.GetRequiredKeyedService<ServiceBusSubscribedSubscriber>("subscriber-commands").ReceiveAsync(sbm);
            r.IsFailure.Should().BeTrue();
            r.Error.Should().BeOfType<EventSubscriberHandledException>().Subject.ErrorHandling.Should().Be(ErrorHandling.CompleteAsSilent);
        }).AssertSuccess();
    });

    /// <summary>
    /// Creates the <c>Shopping</c> checked-out basket event.
    /// </summary>
    private static EventData CreateCheckedOutEvent(string id) => new EventData().WithTitle("contoso.shopping.basket.checkedout.v1").WithKey(id).WithValue(new Basket
    {
        Id = id,
        CustomerId = "CUST-9001",
        Items = [new BasketItem { Id = $"{id}-1", ProductId = "PROD-19", Sku = "SHIMANO-XT-M8100-RD", Text = "Shimano Deore XT M8100 Rear Derailleur", Quantity = 2, UnitOfMeasureCode = "EA", UnitPrice = 129, Total = 258 }],
        Pricing = new BasketPricing { Total = 258 },
        ShippingAddress = new Address { Street1 = "1 Dispatch Way", City = "Sydney", State = "NSW", PostCode = "2000" }
    });

    /// <summary>
    /// Creates the self-addressed order 'process' command.
    /// </summary>
    private static EventData CreateProcessCommand(string orderId) => EventData.CreateCommand("orders", "order", "process").WithKey(orderId);

    /// <summary>
    /// Creates the <c>Products</c> warehouse succeeded reply to the 'shipment.request' command for the specified order.
    /// </summary>
    private static EventData CreateShipmentReply(string orderId) => EventData.CreateReply(new EventReplyContext
    {
        ReplyTo = "orders",
        RequestId = Guid.NewGuid().ToString(),
        RequestTitle = "contoso.products.shipment.request.v1",
        RequestKey = orderId,
        PartitionKey = orderId
    }).WithValue(new { trackingNumber = "TRK-1" });

    /// <summary>
    /// Simulates the receipt of the event by the keyed subscriber and asserts success.
    /// </summary>
    private async Task ReceiveAsync(IServiceProvider services, string key, EventData ed)
    {
        var r = await services.GetRequiredKeyedService<ServiceBusSubscribedSubscriber>(key).ReceiveAsync(Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage());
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