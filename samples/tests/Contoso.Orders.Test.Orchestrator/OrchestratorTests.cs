namespace Contoso.Orders.Test.Orchestrator;

/// <summary>
/// Executes the real order process saga and activities (registered via <see cref="OrderTasks.Register"/>) using the UnitTestEx in-memory Durable Task host; activities use the host's application services against the real database.
/// </summary>
/// <remarks>The external payment gateway (an inter-domain dependency) is mocked. The <c>Products</c> warehouse reply is simulated by raising it on the awaiting instance, using the request identifier of the <c>shipment.request</c> command enqueued to the outbox.</remarks>
[NonParallelizable]
public class OrchestratorTests : WithApiTester<Contoso.Orders.Orchestrator.Program>
{
    private const string SqlConnectionString = "Data Source=127.0.0.1,1433;Initial Catalog=Contoso;User id=sa;Password=yourStrong(!)Password;TrustServerCertificate=true";
    private UnitTestEx.Mocking.MockHttpClient _payments = null!;

    /// <inheritdoc/>
    /// <remarks>Removes the host's Durable Task Scheduler worker before the host is built; the in-memory host executes the orchestrations instead.</remarks>
    protected override void OnConfiguration() => Test.UseDurableTask();

    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        await Test.MigrateSqlServerDataAsync<TestData>(DbMigration.ConfigureMigrationArgs, SqlConnectionString).ConfigureAwait(false);
        await Test.ClearFusionCacheAsync().ConfigureAwait(false);

        var mcf = MockHttpClientFactory.Create();
        _payments = mcf.CreateClient("PaymentsApi").WithHttpMessageHandlers();
        Test.ReplaceHttpClientFactory(mcf);
    }

    [Test]
    public async Task OrderProcess_Dispatched()
    {
        var authorize = MockAuthorize("approved", "AUTH-5001");
        var capture = MockCapture("AUTH-5001", HttpStatusCode.OK);

        await using var run = await StartAsync("ORD-5001");

        // The payment is authorized and the shipment requested; the warehouse later dispatches and (deferred) replies with the tracking number.
        var requestId = await WaitForShipmentRequestAsync("ORD-5001");
        await RaiseReplyAsync(run, EventData.CreateReply(CreateReplyContext("ORD-5001", requestId)).WithValue(new DispatchedShipment("TRK-5001")));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(OrderStatus.Dispatched);

        var order = await GetOrderAsync("ORD-5001");
        order.StatusCode.Should().Be(OrderStatus.Dispatched);
        order.PaymentAuthorizationId.Should().Be("AUTH-5001");
        order.TrackingNumber.Should().Be("TRK-5001");

        authorize.Verify();
        capture.Verify();
        (await GetOutboxEventTypesAsync("ORD-5001")).Should().BeEquivalentTo(["contoso.orders.order.authorized.v1", "contoso.products.shipment.request.v1", "contoso.orders.order.dispatched.v1"]);

        // A redelivered dispatch completion (e.g. the activity re-executes after its commit) is a no-op: no update and no further event.
        using var scope = Test.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IOrderFulfilmentService>().CompleteDispatchAsync("ORD-5001", "TRK-5001");
        (await GetOrderAsync("ORD-5001")).ETag.Should().Be(order.ETag);
        (await GetOutboxEventTypesAsync("ORD-5001")).Should().HaveCount(3);
    }

    [Test]
    public async Task OrderProcess_PaymentDeclined_Cancelled()
    {
        MockAuthorize("declined", "AUTH-5002", "Insufficient funds");

        await using var run = await StartAsync("ORD-5002");

        // A declined payment cancels the order (returning the stock); the shipment is never requested.
        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(OrderStatus.Cancelled);

        var order = await GetOrderAsync("ORD-5002");
        order.StatusCode.Should().Be(OrderStatus.Cancelled);
        order.CancelReason.Should().Be("Payment declined: Insufficient funds.");
        (await GetOutboxEventTypesAsync("ORD-5002")).Should().BeEquivalentTo(["contoso.orders.order.cancelled.v1", "contoso.products.stock.return"]);
    }

    [Test]
    public async Task OrderProcess_ShipmentCancelled_Compensates()
    {
        MockAuthorize("approved", "AUTH-5003");
        var @void = MockVoid("AUTH-5003");
        var warehouseReason = new string('x', 600);

        await using var run = await StartAsync("ORD-5003");

        // The warehouse cancels the shipment (a failed deferred reply); the saga compensates: void the payment, return the stock and cancel the order.
        var requestId = await WaitForShipmentRequestAsync("ORD-5003");
        await RaiseReplyAsync(run, EventData.CreateFailedReply(CreateReplyContext("ORD-5003", requestId), new CoreEx.Http.Abstractions.ProblemDetails { Title = "Shipment cancelled.", Detail = warehouseReason, ErrorCode = "shipment-cancelled" }));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(OrderStatus.Cancelled);

        var order = await GetOrderAsync("ORD-5003");
        order.StatusCode.Should().Be(OrderStatus.Cancelled);
        order.CancelReason.Should().StartWith("Shipment cancelled by the warehouse: ");
        order.CancelReason!.Length.Should().Be(500);

        @void.Verify();
        (await GetOutboxEventTypesAsync("ORD-5003")).Should().BeEquivalentTo(["contoso.orders.order.authorized.v1", "contoso.products.shipment.request.v1", "contoso.orders.order.cancelled.v1", "contoso.products.stock.return"]);
    }

    [TestCase("{}")]
    [TestCase("{\"status\":\"processing\"}")]
    [TestCase("{\"status\":\"approved\"}")]
    public async Task OrderProcess_InvalidPaymentResponse_FailsWithoutCancelling(string responseJson)
    {
        _payments.Request(HttpMethod.Post, "api/payments/authorizations")
            .WithAnyBody()
            .Respond.With(responseJson, HttpStatusCode.OK, "application/json");

        await using var run = await StartAsync("ORD-5006");

        var result = await run.WaitForCompletionAsync();
        result.AssertFailed().AssertFailureCausedBy<BusinessException>();

        var order = await GetOrderAsync("ORD-5006");
        order.StatusCode.Should().Be(OrderStatus.Placed);
        order.CancelReason.Should().BeNull();
        order.PaymentAuthorizationId.Should().BeNull();
        (await GetOutboxEventTypesAsync("ORD-5006")).Should().BeEmpty();
    }

    [Test]
    public async Task OrderProcess_DispatchOverdue_ContinuesWaiting()
    {
        MockAuthorize("approved", "AUTH-5004");
        MockCapture("AUTH-5004", HttpStatusCode.OK);

        await using var run = await StartAsync("ORD-5004", TimeSpan.FromSeconds(1));

        // The warehouse has not dispatched within the overdue interval; the overdue event is raised and the saga keeps waiting on the same request, so the late reply is still received.
        var requestId = await WaitForShipmentRequestAsync("ORD-5004");
        await WaitForOutboxEventAsync("ORD-5004", "contoso.orders.order.dispatchoverdue");
        await RaiseReplyAsync(run, EventData.CreateReply(CreateReplyContext("ORD-5004", requestId)).WithValue(new DispatchedShipment("TRK-5004")));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(OrderStatus.Dispatched);
        (await GetOrderAsync("ORD-5004")).TrackingNumber.Should().Be("TRK-5004");
    }

    [Test]
    public async Task OrderProcess_CaptureFailed_RaisesEvent()
    {
        MockAuthorize("approved", "AUTH-5005");
        MockCapture("AUTH-5005", HttpStatusCode.BadRequest);

        await using var run = await StartAsync("ORD-5005");

        // The capture fails after dispatch; the goods cannot be un-shipped, so the order stays dispatched and a 'paymentcapturefailed' event is raised for manual intervention.
        var requestId = await WaitForShipmentRequestAsync("ORD-5005");
        await RaiseReplyAsync(run, EventData.CreateReply(CreateReplyContext("ORD-5005", requestId)).WithValue(new DispatchedShipment("TRK-5005")));

        var result = await run.WaitForCompletionAsync();
        result.AssertCompleted();
        result.Output.Should().Be(OrderStatus.Dispatched);
        (await GetOrderAsync("ORD-5005")).StatusCode.Should().Be(OrderStatus.Dispatched);
        (await GetOutboxEventTypesAsync("ORD-5005")).Should().Contain("contoso.orders.order.paymentcapturefailed");
    }

    [Test]
    public async Task OrderProcess_RetriesAfterTransientFailure()
    {
        var attempts = 0;
        await using var run = await Test.DurableTask().ConfigureRegistry(registry => registry.AddOrchestrator<OrderProcessOrchestrator>())
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
            .Activity<DurableInput<string>, string?>(nameof(AuthorizePaymentActivity), (_, _) =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    throw new TransientException();

                return OrderStatus.Cancelled;
            })
            .StartAsync(CreateInput("ORD-9999"));

        var result = await run.WaitForCompletionAsync(TimeSpan.FromSeconds(30));
        result.AssertCompleted();
        result.Output.Should().Be(OrderStatus.Cancelled);
        attempts.Should().Be(2);
    }

    [Test]
    public async Task OrderProcess_BusinessFailure_FailsWithoutRetry()
    {
        var attempts = 0;
        await using var run = await Test.DurableTask().ConfigureRegistry(registry => registry.AddOrchestrator<OrderProcessOrchestrator>())
            .Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName)
            .Activity<DurableInput<string>, string?>(nameof(AuthorizePaymentActivity), string? (TaskActivityContext _, DurableInput<string> _) =>
            {
                Interlocked.Increment(ref attempts);
                throw new BusinessException("The payment gateway rejected the request.");
            })
            .StartAsync(CreateInput("ORD-9999"));

        // A business failure is deterministic; the orchestration fails after a single attempt (it is not retried), leaving the order placed for operational intervention.
        var result = await run.WaitForCompletionAsync();
        result.AssertFailed().AssertFailureCausedBy<BusinessException>();
        attempts.Should().Be(1);
    }

    /// <summary>
    /// Starts the order process saga using the host's registered orchestrator and activities.
    /// </summary>
    /// <remarks>Any previously enqueued outbox events for the order (from an earlier test run) are removed first.</remarks>
    private async Task<DurableTaskTestRun<string?>> StartAsync(string orderId, TimeSpan? dispatchOverdueAfter = null)
    {
        await using (var conn = new SqlConnection(SqlConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new SqlCommand("DELETE FROM [Orders].[Outbox] WHERE [Event] LIKE @key", conn);
            cmd.Parameters.AddWithValue("@key", $"%\"{orderId}\"%");
            await cmd.ExecuteNonQueryAsync();
        }

        return await Test.DurableTask().ConfigureRegistryFromHost().Orchestrator<DurableInput<OrderProcessRequest>, string?>(OrderProcessAdapter.OrchestratorName).StartAsync(CreateInput(orderId, dispatchOverdueAfter));
    }

    /// <summary>
    /// Creates the orchestration input (as the order processing adapter would).
    /// </summary>
    private static DurableInput<OrderProcessRequest> CreateInput(string orderId, TimeSpan? dispatchOverdueAfter = null)
        => new() { Context = new DurableContext { CorrelationId = Guid.NewGuid().ToString() }, Value = new OrderProcessRequest(orderId, dispatchOverdueAfter ?? TimeSpan.FromMinutes(5)) };

    /// <summary>
    /// Mocks the payment gateway authorization response.
    /// </summary>
    private UnitTestEx.Mocking.MockHttpClientRequest MockAuthorize(string status, string authorizationId, string? declineReason = null)
    {
        var request = _payments.Request(HttpMethod.Post, "api/payments/authorizations");
        request.WithAnyBody().Respond.WithJson(new { id = authorizationId, status, declineReason });
        return request;
    }

    /// <summary>
    /// Mocks the payment gateway capture response.
    /// </summary>
    private UnitTestEx.Mocking.MockHttpClientRequest MockCapture(string authorizationId, HttpStatusCode statusCode)
    {
        var request = _payments.Request(HttpMethod.Post, $"api/payments/authorizations/{authorizationId}/capture");
        if (statusCode == HttpStatusCode.OK)
            request.WithAnyBody().Respond.With(HttpStatusCode.OK);
        else
            request.WithAnyBody().Respond.With("{\"title\":\"Capture declined.\",\"status\":400,\"detail\":\"The authorization has expired.\"}", statusCode, "application/problem+json");

        return request;
    }

    /// <summary>
    /// Mocks the payment gateway void response.
    /// </summary>
    private UnitTestEx.Mocking.MockHttpClientRequest MockVoid(string authorizationId)
    {
        var request = _payments.Request(HttpMethod.Post, $"api/payments/authorizations/{authorizationId}/void");
        request.Respond.With(HttpStatusCode.OK);
        return request;
    }

    /// <summary>
    /// Creates the reply context for the <c>shipment.request</c> command (as captured by the warehouse when it deferred its reply).
    /// </summary>
    private static EventReplyContext CreateReplyContext(string orderId, string requestId)
        => new() { ReplyTo = "orders", RequestId = requestId, RequestTitle = "contoso.products.shipment.request.v1", RequestKey = orderId, PartitionKey = orderId };

    /// <summary>
    /// Raises the reply on the awaiting saga instance (as the <c>ShipmentReplySubscriber</c> would; there the instance identifier is the order identifier).
    /// </summary>
    private static async Task RaiseReplyAsync(DurableTaskTestRun<string?> run, EventData reply)
    {
        DurableReply.TryCreate(reply, out var dr).Should().BeTrue();
        (await run.Host.Client.TryRaiseReplyAsync(run.InstanceId, dr!)).Should().BeTrue();
    }

    /// <summary>
    /// Waits for the <c>shipment.request</c> command to be enqueued to the outbox and returns its (request) identifier.
    /// </summary>
    private static Task<string> WaitForShipmentRequestAsync(string orderId) => WaitForOutboxEventAsync(orderId, "contoso.products.shipment.request.v1");

    /// <summary>
    /// Waits for the event to be enqueued to the outbox and returns its identifier.
    /// </summary>
    private static async Task<string> WaitForOutboxEventAsync(string orderId, string type)
    {
        for (var i = 0; i < 100; i++)
        {
            await using var conn = new SqlConnection(SqlConnectionString);
            await conn.OpenAsync();
            await using var cmd = new SqlCommand("SELECT TOP 1 JSON_VALUE([Event], '$.id') FROM [Orders].[Outbox] WHERE JSON_VALUE([Event], '$.type') = @type AND [Event] LIKE @key ORDER BY [OutboxId] DESC", conn);
            cmd.Parameters.AddWithValue("@type", type);
            cmd.Parameters.AddWithValue("@key", $"%\"{orderId}\"%");
            if (await cmd.ExecuteScalarAsync() is string id)
                return id;

            await Task.Delay(100);
        }

        throw new AssertionException($"The '{type}' event for order '{orderId}' was not enqueued to the outbox.");
    }

    /// <summary>
    /// Gets the outbox event types for the order (in enqueue order).
    /// </summary>
    private static async Task<List<string>> GetOutboxEventTypesAsync(string orderId)
    {
        await using var conn = new SqlConnection(SqlConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT JSON_VALUE([Event], '$.type') FROM [Orders].[Outbox] WHERE [Event] LIKE @key ORDER BY [OutboxId]", conn);
        cmd.Parameters.AddWithValue("@key", $"%\"{orderId}\"%");
        await using var dr = await cmd.ExecuteReaderAsync();
        var types = new List<string>();
        while (await dr.ReadAsync())
            types.Add(dr.GetString(0));

        return types;
    }

    /// <summary>
    /// Gets the order.
    /// </summary>
    private async Task<Order> GetOrderAsync(string orderId)
    {
        using var scope = Test.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IOrderService>().GetAsync(orderId)).Should().NotBeNull().And.Subject.As<Order>();
    }
}