namespace Contoso.Products.Test.Subscribe;

[NonParallelizable]
public sealed class SubscriberReplyTests : WithApiTester<Contoso.Products.Subscribe.Program>
{
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.ResetAzureServiceBusAsync(Common.ServiceBus.GetQueues(), Common.ServiceBus.GetTopicsAndSubscriptions()).ConfigureAwait(false);
        await Test.MigratePostgresDataAsync<TestData>(["mutate-data.seed.yaml"], DbMigration.ConfigureMigrationArgs).ConfigureAwait(false);
        await Test.ClearFusionCacheAsync().ConfigureAwait(false);
    }

    [Test]
    public void Confirm_WithReply_PublishesSuccess() => Test.Scoped(async test =>
    {
        var command = CreateConfirmCommand(1002, "shopping");
        var reply = await test.SendAndReceiveAzureServiceBusReplyAsync(command).ConfigureAwait(false);

        reply.Title.Should().Be($"{command.Title}.reply.succeeded");
        reply.MessageType.Should().Be(CoreEx.Events.MessageType.ReplyTo);
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Succeeded);
        reply.ReplyErrorCode.Should().BeNull();
        reply.CorrelationId.Should().Be(command.CorrelationId);
        reply.CausationId.Should().Be(command.Id);
        reply.Data.Should().NotBeNull();

        var movements = await test.Services.GetRequiredService<IMovementReadService>().GetAsync(command.Key!).ConfigureAwait(false);
        movements.Should().HaveCount(1).And.OnlyContain(m => m.StatusCode == MovementStatus.Confirmed);

        var replyMovements = reply.ToObjectFromJson<Movement[]>();
        replyMovements.Should().NotBeNull();
        replyMovements!.Select(m => new { m.Id, m.ReferenceId, m.ProductId, m.Quantity, m.StatusCode, m.UnitOfMeasureCode })
            .Should().BeEquivalentTo(movements.Select(m => new { m.Id, m.ReferenceId, m.ProductId, m.Quantity, m.StatusCode, m.UnitOfMeasureCode }));
    });

    [Test]
    public void Confirm_NotFound_PublishesFailure() => Test.Scoped(async test =>
    {
        var command = CreateConfirmCommand(1999, "shopping");
        var reply = await test.SendAndReceiveAzureServiceBusReplyAsync(command).ConfigureAwait(false);

        reply.Title.Should().Be($"{command.Title}.reply.failed");
        reply.MessageType.Should().Be(CoreEx.Events.MessageType.ReplyTo);
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Failed);
        reply.ReplyErrorCode.Should().Be("pending-reservation-not-found");
        reply.CorrelationId.Should().Be(command.CorrelationId);
        reply.CausationId.Should().Be(command.Id);

        var details = reply.ToObjectFromJson<CoreEx.Http.Abstractions.ProblemDetails>();
        details.Should().NotBeNull();
        details!.Status.Should().Be(404);
        details.ErrorCode.Should().Be("pending-reservation-not-found");
    });

    [Test]
    public void ShipmentRequest_Invalid_PublishesAutomaticFailure() => Test.Scoped(async test =>
    {
        // The request is invalid, so the deferral does not stand: the automatic failure reply is sent (the reply context was never persisted).
        var id = Guid.NewGuid().ToString();
        var command = SubscriberTests.CreateShipmentRequestCommand(id, "orders", new ShipmentRequest { Id = id });
        var reply = await test.SendAndReceiveAzureServiceBusReplyAsync(command).ConfigureAwait(false);

        reply.Title.Should().Be($"{command.Title}.reply.failed");
        reply.ReplyOutcome.Should().Be(EventReplyOutcome.Failed);
        reply.ReplyErrorCode.Should().Be(EventReplyExtensions.FailedErrorCode);
        reply.CausationId.Should().Be(command.Id);
        reply.Key.Should().Be(id);

        (await test.Services.GetRequiredService<IShipmentReadService>().GetAsync(id).ConfigureAwait(false)).Should().BeNull();
    });

    /// <summary>
    /// Creates a uniquely identified reservation-confirm command for the seeded test data.
    /// </summary>
    private static EventData CreateConfirmCommand(int id, string replyTo)
    {
        var referenceId = id.ToGuid().ToString();
        var @event = EventData.CreateCommand("products", "reservation", "confirm").WithKey(referenceId);
        @event.Id = Guid.NewGuid().ToString("D");
        @event.PartitionKey = referenceId;
        @event.ReplyTo = replyTo;
        @event.CorrelationId = Guid.NewGuid().ToString("D");
        return @event;
    }
}
