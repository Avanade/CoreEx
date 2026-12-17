namespace Contoso.Products.Test.Api;

[NonParallelizable]
public class ShipmentTests : WithApiTester<Contoso.Products.Api.Program>
{
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.MigratePostgresDataAsync<TestData>(["mutate-data.seed.yaml"], DbMigration.ConfigureMigrationArgs).ConfigureAwait(false);
        await Test.ClearFusionCacheAsync().ConfigureAwait(false);

        Test.UseExpectedPostgresOutboxPublisher();
    }

    [Test]
    public void Get_Found() => Test.Http<Shipment>()
        .Run(HttpMethod.Get, $"/api/shipments/{2004.ToGuid()}")
        .AssertOK()
        .Value.Should().Match<Shipment>(x => x.StatusCode == ShipmentStatus.Dispatched && x.TrackingNumber == "TRK-2004" && x.Items!.Single().UnitOfMeasureCode == "EA");

    [Test]
    public void Get_NotFound() => Test.Http()
        .Run(HttpMethod.Get, $"/api/shipments/{404.ToGuid()}")
        .AssertNotFound();

    [Test]
    public void Query_ByStatus() => Test.Http<Shipment[]>()
        .Run(HttpMethod.Get, "/api/shipments?$filter=status eq 'D'")
        .AssertOK()
        .Value.Should().Contain(s => s.Id == 2004.ToGuid().ToString()).And.OnlyContain(s => s.StatusCode == ShipmentStatus.Dispatched);

    [Test]
    public void Dispatch_Success_RepliesViaOutbox() => Test.Http<Shipment>()
        .ExpectPostgresOutboxEvents(e => e.Assert(events =>
        {
            events.Should().HaveCount(2);
            events[0].Destination.Should().Be("contoso");
            events[0].Event.Type.Should().Be("contoso.products.shipment.dispatched.v1");

            // The deferred reply: routed to the requester, caused by the original request, with the dispatched shipment as the result.
            var reply = events[1];
            reply.Destination.Should().Be("contoso-orders");
            reply.Event.Type.Should().Be("contoso.products.shipment.request.v1.reply.succeeded");
            reply.Event["causationid"].Should().Be("req-2002");
            reply.Event["correlationid"].Should().Be("corr-2002");
            reply.Event["replyoutcome"].Should().Be("succeeded");
            reply.Event.Subject.Should().EndWith("ord-2002");
        }))
        .Run(HttpMethod.Post, $"/api/shipments/{2002.ToGuid()}/dispatch", new ShipmentDispatchRequest { TrackingNumber = "TRK-2002" })
        .AssertOK()
        .Value.Should().Match<Shipment>(x => x.StatusCode == ShipmentStatus.Dispatched && x.TrackingNumber == "TRK-2002");

    [Test]
    public void Dispatch_NoReplyRequested() => Test.Http<Shipment>()
        .ExpectPostgresOutboxEvents(e => e.Assert(events => events.Should().ContainSingle().Which.Event.Type.Should().Be("contoso.products.shipment.dispatched.v1")))
        .Run(HttpMethod.Post, $"/api/shipments/{2003.ToGuid()}/dispatch", new ShipmentDispatchRequest { TrackingNumber = "TRK-2003" })
        .AssertOK();

    [Test]
    public void Dispatch_Idempotent() => Test.Http<Shipment>()
        .ExpectNoPostgresOutboxEvents()
        .Run(HttpMethod.Post, $"/api/shipments/{2004.ToGuid()}/dispatch", new ShipmentDispatchRequest { TrackingNumber = "TRK-2004" })
        .AssertOK();

    [Test]
    public void Dispatch_NotPending() => Test.Http()
        .Run(HttpMethod.Post, $"/api/shipments/{2004.ToGuid()}/dispatch", new ShipmentDispatchRequest { TrackingNumber = "TRK-OTHER" })
        .AssertBadRequest()
        .AssertProblemDetails(p => p.Title.Should().Be("Shipment cannot be dispatched as it is not pending."));

    [Test]
    public void Dispatch_Invalid() => Test.Http()
        .Run(HttpMethod.Post, $"/api/shipments/{2003.ToGuid()}/dispatch", new ShipmentDispatchRequest())
        .AssertBadRequest()
        .AssertErrors(new ApiError("trackingNumber", "Tracking number is required."));

    [Test]
    public async Task Cancel_Success_ReturnsStockAndRepliesFailure()
    {
        var productId = 1.ToGuid().ToString();
        var onHand = await GetOnHandAsync(productId);

        Test.Http<Shipment>()
            .ExpectPostgresOutboxEvents(e => e.Assert(events =>
            {
                events.Should().HaveCount(3);
                events[0].Event.Type.Should().Be("contoso.products.movement.receive.confirmed.v1");
                events[1].Event.Type.Should().Be("contoso.products.shipment.cancelled.v1");

                var reply = events[2];
                reply.Destination.Should().Be("contoso-orders");
                reply.Event.Type.Should().Be("contoso.products.shipment.request.v1.reply.failed");
                reply.Event["causationid"].Should().Be("req-2005");
                reply.Event["replyerrorcode"].Should().Be("shipment-cancelled");
            }))
            .Run(HttpMethod.Post, $"/api/shipments/{2005.ToGuid()}/cancel", new ShipmentCancelRequest { Reason = "Item damaged in warehouse." })
            .AssertOK()
            .Value.Should().Match<Shipment>(x => x.StatusCode == ShipmentStatus.Cancelled && x.CancelReason == "Item damaged in warehouse.");

        // The goods never left the warehouse, so the issued stock is returned.
        (await GetOnHandAsync(productId)).Should().Be(onHand + 1);
    }

    /// <summary>
    /// Gets the quantity on hand for the product.
    /// </summary>
    private async Task<decimal> GetOnHandAsync(string productId)
    {
        using var scope = Test.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Contoso.Products.Application.Interfaces.IInventoryService>().GetOnHandAsync(productId);
    }
}
