namespace Contoso.Test.Aspire;

public partial class E2ETest
{
    private const string DefaultAuthorizationId = "AUTH-E2E";
    private readonly string _ordersApi = "orders-api";

    [Test]
    public async Task Orders_Checkout_PaymentCapturedAfterWarehouseDispatch()
    {
        var basketId = CreateBasket("Olivia", "Ortiz");
        var authorizationId = $"AUTH-{basketId}";

        Test.Checkpoint("Approve this order's payment with its own authorization so the capture can be verified precisely.");

        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { id = authorizationId, status = "approved" }).ConfigureAwait(false);
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, $"/api/payments/authorizations/{authorizationId}/capture").WithAnyBody().Respond.WithAsync(HttpStatusCode.OK).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("The Orders saga places the order from 'basket.checkedout', authorizes the payment and requests the shipment from the Products warehouse (deferring its reply).");

        var shipment = WaitFor(() => TryGet<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            $"Shipment request timed out: ShipmentId='{basketId}'. Expected path: Shopping outbox -> Shopping Relay -> contoso topic/orders subscription -> Orders Subscribe -> Orders Orchestrator -> Orders outbox -> Orders Relay -> contoso-products command queue -> Products Subscribe.");

        shipment.Items.Should().ContainSingle(i => i.ProductId == 28.ToGuid().ToString());

        var order = WaitFor(() => TryGet<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Authorized, $"Order authorization timed out: OrderId='{basketId}'.");
        order.PaymentAuthorizationId.Should().Be(authorizationId);

        Test.Checkpoint("The warehouse dispatches the shipment; the deferred reply is published via the Products outbox to the Orders queue and resumes the saga, which captures the payment.");

        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/dispatch", new ShipmentDispatchRequest { TrackingNumber = $"TRK-{basketId}" })
            .AssertOK();

        order = WaitFor(() => TryGet<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Dispatched,
            $"Order dispatch timed out: OrderId='{basketId}'. Expected path: Products outbox -> Products Relay -> contoso-orders command queue (reply) -> Orders Subscribe -> Durable Task Scheduler -> Orders Orchestrator.");

        order.TrackingNumber.Should().Be($"TRK-{basketId}");

        var api = await Test.HttpMock("mock-host", "http").GetAdminApiAsync().ConfigureAwait(false);
        for (var attempt = 1; !await RequestReceivedAsync(api, $"/api/payments/authorizations/{authorizationId}/capture").ConfigureAwait(false); attempt++)
        {
            if (attempt > 30)
                Assert.Fail($"The payment capture for authorization '{authorizationId}' was not received.");

            Test.Delay(1000, $"Waiting for the payment capture; iteration {attempt}.");
        }

        Test.Checkpoint("The order was dispatched and its payment captured - she'll be right!");
    }

    [Test]
    public async Task Orders_Checkout_PaymentDeclined_OrderCancelledAndStockReturned()
    {
        var basketId = CreateBasket("Dennis", "Declined");

        Test.Checkpoint("Decline this order's payment.");

        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { status = "declined", declineReason = "Insufficient funds" }).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("The Orders saga cancels the order and sends the 'stock.return' command to the Products warehouse; no shipment is requested.");

        var order = WaitFor(() => TryGet<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Cancelled,
            $"Order cancellation timed out: OrderId='{basketId}'. Expected path: Shopping outbox -> Shopping Relay -> contoso topic/orders subscription -> Orders Subscribe -> Orders Orchestrator.");

        order.CancelReason.Should().Contain("Insufficient funds");
        order.PaymentAuthorizationId.Should().BeNull();

        WaitFor(() => IsStockReturned(basketId) ? true : (bool?)null, r => r == true,
            $"Stock return timed out: ReferenceId='{basketId}'. Expected path: Orders outbox -> Orders Relay -> contoso-products command queue -> Products Subscribe.");

        Test.Http(_productsApi).Run(HttpMethod.Get, $"/api/shipments/{basketId}").AssertNotFound();

        Test.Checkpoint("The order was cancelled and its stock returned.");
    }

    /// <summary>
    /// Creates a customer and a basket containing a stocked product, returning the basket (and therefore order) identifier.
    /// </summary>
    private string CreateBasket(string firstName, string lastName)
    {
        Test.Checkpoint("Create a Customer and a Basket containing a stocked Product.");

        var customer = Test.Http<Contoso.Customers.Contracts.Customer>(_customersApi)
            .Run(HttpMethod.Post, "/api/customers", new Contoso.Customers.Contracts.Customer
            {
                FirstName = firstName,
                LastName = lastName,
                Email = $"{firstName}.{lastName}.{Runtime.NewId()[..8]}@example.com".ToLowerInvariant(),
                CustomerTypeCode = "IND",
                ContactMethodCode = "EM",
                ShippingAddress = new Contoso.Customers.Contracts.Address { Street1 = "1 Queen St", City = "Auckland", State = "AUK", PostCode = "1010" }
            }, r => r.WithIdempotencyKey())
            .AssertCreated()
            .Value!;

        var basket = Test.Http<Basket>(_shoppingApi)
            .Run(HttpMethod.Post, $"/api/customers/{customer.Id}/baskets", r => r.WithIdempotencyKey())
            .AssertCreated()
            .Value!;

        Test.Http<Basket>(_shoppingApi)
            .Run(HttpMethod.Post, $"/api/baskets/{basket.Id}/items", new BasketItemAddRequest { ProductId = 28.ToGuid().ToString(), Quantity = 1m }, r => r.WithIdempotencyKey())
            .AssertOK();

        return basket.Id!;
    }

    /// <summary>
    /// Checks out the basket; the order is placed asynchronously from the resulting 'basket.checkedout' event.
    /// </summary>
    private void CheckoutBasket(string basketId)
    {
        Test.Checkpoint("Checkout the Basket.");

        Test.Http<Basket>(_shoppingApi)
            .Run(HttpMethod.Post, $"/api/baskets/{basketId}/checkout")
            .AssertOK()
            .Value!.StatusCode.Should().Be(BasketStatus.CheckedOut);
    }

    /// <summary>
    /// Indicates whether the stock reserved for the reference has been returned (pending reservations cancelled, or confirmed issues reversed).
    /// </summary>
    private bool IsStockReturned(string referenceId)
    {
        var movements = TryGet<Movement[]>(_productsApi, "/api/inventory/movements", $"referenceid eq '{referenceId}'") ?? [];
        if (movements.Length > 0 && movements.All(m => m.StatusCode == MovementStatus.Canceled))
            return true;

        return (TryGet<Movement[]>(_productsApi, "/api/inventory/movements", $"referenceid eq '{referenceId}:return'") ?? []).Length > 0;
    }

    /// <summary>
    /// Gets the value where found (200); otherwise, <c>null</c>.
    /// </summary>
    private T? TryGet<T>(string resourceName, string requestUri, string? query = null) where T : class
    {
        var assertor = Test.Http<T>(resourceName).Run(HttpMethod.Get, requestUri, r => { if (query is not null) r.WithQuery(query); });
        return assertor.Response.StatusCode == HttpStatusCode.OK ? assertor.Value : null;
    }

    /// <summary>
    /// Polls (once per second, for up to 60 attempts) until the value satisfies the predicate; otherwise, fails the test with the message.
    /// </summary>
    private T WaitFor<T>(Func<T?> get, Func<T?, bool> predicate, string failureMessage)
    {
        const int maxAttempts = 60;
        for (var attempt = 1; ; attempt++)
        {
            var value = get();
            if (predicate(value))
                return value!;

            if (attempt >= maxAttempts)
                Assert.Fail($"{failureMessage} (after {maxAttempts} polls; last value: {(value is null ? "none" : System.Text.Json.JsonSerializer.Serialize(value))}).");

            Test.Delay(1000, $"Waiting; iteration {attempt} of {maxAttempts}.");
        }
    }

    /// <summary>
    /// Indicates whether the mock host has received a request for the path.
    /// </summary>
    private static async Task<bool> RequestReceivedAsync(WireMock.Client.IWireMockAdminApi api, string path)
    {
        var requests = await api.GetRequestsAsync().ConfigureAwait(false);
        return requests.Any(r => r.Request?.Path == path);
    }
}
