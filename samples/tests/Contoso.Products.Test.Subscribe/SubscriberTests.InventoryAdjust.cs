namespace Contoso.Products.Test.Subscribe;

public partial class SubscriberTests
{
    private const string AdjustOperationName = "inventory-adjust";

    private static MovementRequest CreateAdjustRequest(int id) => new()
    {
        Id = id.ToGuid().ToString(),
        Products = new() { { 28.ToGuid().ToString(), new MovementRequestProduct { Quantity = 5, UnitOfMeasureCode = "EA" } } }
    };

    [Test]
    public void InventoryAdjust_Tracked_Success() => Test.Scoped(async test =>
    {
        // Arrange - create the operation as the API would have when accepting the request.
        var req = CreateAdjustRequest(890001);
        var store = test.Services.GetRequiredService<IOperationStore>();
        var created = await store.CreateAsync(AdjustOperationName, new CompositeKey(req.Id), "alice");
        var operationId = created.State.OperationId;

        // Act - receive the tracked command; the adjustment, its events and the operation completion commit together.
        test.ExpectPostgresOutboxEvents(e => e.AssertCount(1))
            .Run(async _ =>
            {
                var ed = EventData.CreateSelfCommand("inventory", "adjust").WithValue(req);
                ed.OperationId = operationId.ToString("D");
                ed.OperationName = AdjustOperationName;
                var sbm = Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage();

                var sbs = test.Services.GetRequiredKeyedService<ServiceBusSubscribedSubscriber>("subscriber-commands");
                var r = await sbs.ReceiveAsync(sbm);
                r.IsSuccess.Should().BeTrue();
            }).AssertSuccess();

        // Assert - the operation succeeded with the created movements as its result data.
        var state = await store.GetByIdAsync(operationId);
        state.Should().NotBeNull();
        state.Status.Should().Be(OperationStatus.Succeeded);
        state.ResultData.Should().NotBeNullOrEmpty();

        var movements = await test.Services.GetRequiredService<IMovementReadService>().GetAsync(req.Id!);
        movements.Should().ContainSingle().Which.Quantity.Should().Be(5);

        var resultMovements = JsonSerializer.Deserialize<Movement[]>(state.ResultData!, JsonDefaults.SerializerOptions);
        resultMovements.Should().NotBeNull();
        resultMovements!.Select(m => new { m.Id, m.ReferenceId, m.ProductId, m.Quantity, m.StatusCode, m.UnitOfMeasureCode })
            .Should().BeEquivalentTo(movements.Select(m => new { m.Id, m.ReferenceId, m.ProductId, m.Quantity, m.StatusCode, m.UnitOfMeasureCode }));
    });

    [Test]
    public void InventoryAdjust_Untracked_DeadLetter() => Test.Scoped(async test =>
    {
        // An untracked adjust command is rejected before any work; nothing is persisted or published.
        var req = CreateAdjustRequest(890002);
        var ed = EventData.CreateSelfCommand("inventory", "adjust").WithValue(req);
        var sbm = Test.CreateCloudEventFrom(ed).ToServiceBusReceivedMessage();

        test.ExpectNoPostgresOutboxEvents()
            .Run(async _ =>
            {
                var sbs = test.Services.GetRequiredKeyedService<ServiceBusSubscribedSubscriber>("subscriber-commands");
                var r = await sbs.ReceiveAsync(sbm);
                r.IsFailure.Should().BeTrue();
                r.Error.Should().BeOfType<EventSubscriberDeadLetterException>();
            }).AssertSuccess();

        var movements = await test.Services.GetRequiredService<IMovementReadService>().GetAsync(req.Id!);
        movements.Should().BeEmpty();
    });
}
