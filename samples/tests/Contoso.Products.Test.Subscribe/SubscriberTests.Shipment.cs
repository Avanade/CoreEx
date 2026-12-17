namespace Contoso.Products.Test.Subscribe;

public partial class SubscriberTests
{
    [Test]
    public void ShipmentRequest_DefersReply() => Test.Scoped(async test =>
    {
        var id = Guid.NewGuid().ToString();
        var ed = CreateShipmentRequestCommand(id, "orders");

        // The shipment is recorded as pending; only the 'requested' event is published, the reply is deferred (not sent).
        test.ExpectPostgresOutboxEvents(e => e.Assert(events =>
            {
                var de = events.Should().ContainSingle().Subject;
                de.Destination.Should().Be("contoso");
                de.Event.Type.Should().Be("contoso.products.shipment.requested.v1");
            }))
            .Run(_ => ReceiveCommandAsync(test, Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage())).AssertSuccess();

        // The reply context is persisted with the pending shipment.
        var (shipment, replyContext) = await test.Services.GetRequiredService<IShipmentRepository>().GetWithReplyContextAsync(id);
        shipment.Should().NotBeNull();
        shipment!.StatusCode.Should().Be(ShipmentStatus.Pending);
        shipment.Items.Should().ContainSingle().Which.ProductId.Should().Be(28.ToGuid().ToString());
        replyContext.Should().NotBeNull();
        replyContext!.ReplyTo.Should().Be("orders");
        replyContext.RequestId.Should().Be(ed.Id);
        replyContext.RequestKey.Should().Be(id);
        replyContext.CorrelationId.Should().Be(ed.CorrelationId);

        // A redelivered request is idempotent: nothing further is published (a new scope, as an outbox publisher is single-use).
        Test.Scoped(test2 => test2.ExpectNoPostgresOutboxEvents()
            .Run(_ => ReceiveCommandAsync(test2, Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage())).AssertSuccess());
    });

    [Test]
    public void ShipmentRequest_AlreadyDispatched_RepliesAgain() => Test.Scoped(test =>
    {
        var id = 2004.ToGuid().ToString();
        var ed = CreateShipmentRequestCommand(id, "orders");

        // The shipment has already been dispatched, so the (possibly lost) succeeded reply is sent again via the outbox.
        test.ExpectPostgresOutboxEvents(e => e.Assert(events =>
            {
                var de = events.Should().ContainSingle().Subject;
                de.Destination.Should().Be("contoso-orders");
                de.Event.Type.Should().Be("contoso.products.shipment.request.v1.reply.succeeded");
                de.Event["causationid"].Should().Be(ed.Id);
            }))
            .Run(_ => ReceiveCommandAsync(test, Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage())).AssertSuccess();
    });

    [Test]
    public void StockReturn_Confirmed_Receipts() => Test.Scoped(async test =>
    {
        var referenceId = 2000.ToGuid().ToString();
        var productId = 24.ToGuid().ToString();
        var qs = test.Services.GetRequiredService<IInventoryService>();
        var onHand = await qs.GetOnHandAsync(productId);

        test.ExpectPostgresOutboxEvents(e => e.AssertCount(1))
            .Run(_ => ReceiveCommandAsync(test, Test.CreateCloudEventFrom(EventData.CreateCommand("products", "stock", "return").WithKey(referenceId)).ToServiceBusReceivedMessage())).AssertSuccess();

        var returned = await test.Services.GetRequiredService<IMovementReadService>().GetAsync(IMovementService.GetReturnReferenceId(referenceId));
        returned.Should().ContainSingle().Which.Should().Match<Movement>(m => m.KindCode == MovementKind.Receive && m.StatusCode == MovementStatus.Confirmed && m.Quantity == 1 && m.ProductId == productId);
        (await qs.GetOnHandAsync(productId)).Should().Be(onHand + 1);

        // A redelivered command is idempotent: the stock is not returned twice (a new scope, as an outbox publisher is single-use).
        Test.Scoped(test2 => test2.ExpectNoPostgresOutboxEvents()
            .Run(_ => ReceiveCommandAsync(test2, Test.CreateCloudEventFrom(EventData.CreateCommand("products", "stock", "return").WithKey(referenceId)).ToServiceBusReceivedMessage())).AssertSuccess());

        (await qs.GetOnHandAsync(productId)).Should().Be(onHand + 1);
    });

    [Test]
    public void StockReturn_Pending_CancelsReservation() => Test.Scoped(async test =>
    {
        // The reservation confirmation has not yet been processed (a race with the checkout's own confirm command); the pending reservation is cancelled instead.
        var referenceId = 2001.ToGuid().ToString();

        test.ExpectPostgresOutboxEvents(e => e.AssertCount(1))
            .Run(_ => ReceiveCommandAsync(test, Test.CreateCloudEventFrom(EventData.CreateCommand("products", "stock", "return").WithKey(referenceId)).ToServiceBusReceivedMessage())).AssertSuccess();

        var movements = await test.Services.GetRequiredService<IMovementReadService>().GetAsync(referenceId);
        movements.Should().ContainSingle().Which.StatusCode.Should().Be(MovementStatus.Canceled);
        (await test.Services.GetRequiredService<IMovementReadService>().GetAsync(IMovementService.GetReturnReferenceId(referenceId))).Should().BeEmpty();
    });

    /// <summary>
    /// Receives the command message using the command subscriber, asserting success (reporting the failure where not).
    /// </summary>
    private static async Task ReceiveCommandAsync(UnitTestEx.Hosting.ScopedTypeTester<CoreEx.ExecutionContext> test, Azure.Messaging.ServiceBus.ServiceBusReceivedMessage message)
    {
        var r = await test.Services.GetRequiredKeyedService<ServiceBusSubscribedSubscriber>("subscriber-commands").ReceiveAsync(message);
        if (r.IsFailure)
            Assert.Fail(r.Error.ToString());
    }

    /// <summary>
    /// Creates a <c>shipment.request</c> command requesting a reply.
    /// </summary>
    internal static EventData CreateShipmentRequestCommand(string id, string? replyTo, ShipmentRequest? request = null)
    {
        request ??= new ShipmentRequest
        {
            Id = id,
            ShippingAddress = new ShipmentAddress { Street1 = "1 Queen St", City = "Auckland", PostCode = "1010" },
            Items = [new ShipmentItem { ProductId = 28.ToGuid().ToString(), Quantity = 1, UnitOfMeasureCode = "EA" }]
        };

        var ed = EventData.CreateCommand("products", "shipment", "request").WithKey(id).WithValue(request);
        ed.Id = Guid.NewGuid().ToString("D");
        ed.PartitionKey = id;
        ed.ReplyTo = replyTo;
        ed.CorrelationId = Guid.NewGuid().ToString("D");
        return ed;
    }
}
