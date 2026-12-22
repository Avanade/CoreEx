namespace Contoso.Products.Test.Api;

/// <summary>
/// Tests the tracked (asynchronous) inventory adjustment: the API only accepts and publishes the command; the Subscribe host performs the adjustment.
/// </summary>
public class MovementTrackedTests : WithApiTester<Contoso.Products.Api.Program>
{
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.MigratePostgresDataAsync<TestData>(["mutate-data.seed.yaml"], DbMigration.ConfigureMigrationArgs).ConfigureAwait(false);
        await Test.ClearFusionCacheAsync().ConfigureAwait(false);

        Test.UseExpectedPostgresOutboxPublisher();
    }

    private static MovementRequest CreateRequest(int id) => new()
    {
        Id = id.ToGuid().ToString(),
        Products = new() { { 28.ToGuid().ToString(), new MovementRequestProduct { Quantity = 5, UnitOfMeasureCode = "EA" } } }
    };

    [Test]
    public void AdjustTracked_Accepted_And_Status()
    {
        var req = CreateRequest(880001);
        string? operationId = null;

        // Act - the command is written to the outbox in the same transaction as the operation; the on-hand quantity is unchanged until the subscriber processes it.
        var r = Test.Http()
            .WithUser("alice")
            .ExpectPostgresOutboxEvents(e => e.Assert(events =>
            {
                var ce = events.Should().ContainSingle().Subject.Event;
                ce.Type.Should().Be("contoso.products.inventory.adjust.v1");
                operationId = ce["operationid"].Should().BeOfType<string>().Subject;
                ce["operationname"].Should().Be(Contoso.Products.Api.Controllers.MovementController.AdjustOperationName);
            }))
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", req, requestModifier: rm => rm.WithIdempotencyKey(Guid.NewGuid().ToString()))
            .AssertAccepted();

        var location = r.Response.Headers.GetValues("Operation-Location").Should().ContainSingle().Subject;
        location.Should().Be($"/operations/{operationId}");

        // Assert - the owner can read the status; it remains accepted as no subscriber is running.
        var status = Test.Http<CoreEx.AspNetCore.Operations.OperationStatus>()
            .WithUser("alice")
            .Run(HttpMethod.Get, location)
            .AssertOK()
            .RequiredValue;

        status.Id.Should().Be(operationId);
        status.Status.Should().Be("accepted");

        // Assert - another user (or an anonymous caller) can not discover an authenticated user's operation.
        Test.Http()
            .WithUser("bob")
            .Run(HttpMethod.Get, location)
            .AssertNotFound();

        Test.Http()
            .WithUser(string.Empty)
            .Run(HttpMethod.Get, location)
            .AssertNotFound();
    }

    [Test]
    public void AdjustTracked_Anonymous_AllowedAndIsolated()
    {
        // Act - the operation type opts in to anonymous ownership (sample has no authentication scheme).
        var r = Test.Http()
            .WithUser(string.Empty)
            .ExpectPostgresOutboxEvents(e => e.Assert(events => events.Should().ContainSingle()))
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", CreateRequest(880002), requestModifier: rm => rm.WithIdempotencyKey(Guid.NewGuid().ToString()))
            .AssertAccepted();

        var location = r.Response.Headers.GetValues("Operation-Location").Should().ContainSingle().Subject;

        // Assert - an anonymous caller can read it; an authenticated user can not.
        Test.Http<CoreEx.AspNetCore.Operations.OperationStatus>()
            .WithUser(string.Empty)
            .Run(HttpMethod.Get, location)
            .AssertOK();

        Test.Http()
            .WithUser("alice")
            .Run(HttpMethod.Get, location)
            .AssertNotFound();
    }

    [Test]
    public void AdjustTracked_Validation_Error()
        => Test.Http()
            .WithUser("alice")
            .ExpectNoPostgresOutboxEvents()
            .Run(HttpMethod.Post, "/api/inventory/adjust/async", new MovementRequest { Id = 880003.ToGuid().ToString() }, requestModifier: rm => rm.WithIdempotencyKey(Guid.NewGuid().ToString()))
            .AssertBadRequest();
}
