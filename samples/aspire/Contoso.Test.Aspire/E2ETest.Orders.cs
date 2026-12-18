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

        var shipment = await Test.EventuallyAsync(_ => TryGetAsync<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Shipment '{basketId}' was not found.");

        shipment.Items.Should().ContainSingle(i => i.ProductId == 28.ToGuid().ToString());

        var order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Authorized,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.PaymentAuthorizationId.Should().Be(authorizationId);

        Test.Checkpoint("The warehouse dispatches the shipment; the deferred reply is published via the Products outbox to the Orders queue and resumes the saga, which captures the payment.");

        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/dispatch", new ShipmentDispatchRequest { TrackingNumber = $"TRK-{basketId}" })
            .AssertOK();

        order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Dispatched,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.TrackingNumber.Should().Be($"TRK-{basketId}");

        var api = await Test.HttpMock("mock-host", "http").GetAdminApiAsync().ConfigureAwait(false);
        await Test.EventuallyAsync(_ => RequestReceivedAsync(api, $"/api/payments/authorizations/{authorizationId}/capture"), received => received,
            timeout: TimeSpan.FromSeconds(30), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Checkpoint("The order was dispatched and its payment captured - she'll be right!");
    }

    [Test]
    public async Task Orders_Checkout_PaymentCaptureFails_OrderStaysDispatchedAndAlertPublished()
    {
        var basketId = CreateBasket("Ava", "CaptureFailed");
        var authorizationId = $"AUTH-{basketId}";
        var trackingNumber = $"TRK-{basketId}";

        Test.Checkpoint("Approve this order's authorization but reject its capture.");
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { id = authorizationId, status = "approved" }).ConfigureAwait(false);
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, $"/api/payments/authorizations/{authorizationId}/capture").WithAnyBody().Respond.WithAsync(HttpStatusCode.BadRequest).ConfigureAwait(false);

        CheckoutBasket(basketId);

        await Test.EventuallyAsync(_ => TryGetAsync<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Checkpoint("Dispatch the shipment and observe the capture-failure alert published by Orders.");
        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/dispatch", new ShipmentDispatchRequest { TrackingNumber = trackingNumber })
            .AssertOK();

        await using var client = new ServiceBusClient(_serviceBusConnectionString, new ServiceBusClientOptions
        {
            RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(1) }
        });

        await Contoso.Customers.Test.Common.ServiceBus.ReceiveEventsAsync(client, [(basketId, "contoso.orders.order.paymentcapturefailed")]).ConfigureAwait(false);

        var api = await Test.HttpMock("mock-host", "http").GetAdminApiAsync().ConfigureAwait(false);
        (await RequestReceivedAsync(api, $"/api/payments/authorizations/{authorizationId}/capture").ConfigureAwait(false)).Should().BeTrue();

        var order = Test.Http<Contoso.Orders.Contracts.Order>(_ordersApi)
            .Run(HttpMethod.Get, $"/api/orders/{basketId}")
            .AssertOK().Value ?? throw new InvalidOperationException($"Order '{basketId}' was not returned.");

        order.StatusCode.Should().Be(Contoso.Orders.Contracts.OrderStatus.Dispatched);
        order.TrackingNumber.Should().Be(trackingNumber);
        order.PaymentAuthorizationId.Should().Be(authorizationId);
        order.CancelReason.Should().BeNull();
    }

    [Test]
    public async Task Orders_Checkout_WarehouseCancels_PaymentVoidedAndStockReturned()
    {
        var basketId = CreateBasket("Mia", "WarehouseCancel");
        var authorizationId = $"AUTH-{basketId}";
        const string cancellationReason = "Warehouse stock was damaged.";

        Test.Checkpoint("Approve this order's payment with its own authorization so the void can be verified precisely.");

        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { id = authorizationId, status = "approved" }).ConfigureAwait(false);
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, $"/api/payments/authorizations/{authorizationId}/void").WithNoBody().Respond.WithAsync(HttpStatusCode.OK).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("Wait until the order is authorized and its warehouse shipment is pending.");

        var order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Authorized,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.PaymentAuthorizationId.Should().Be(authorizationId);

        var shipment = await Test.EventuallyAsync(_ => TryGetAsync<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Shipment '{basketId}' was not found.");

        shipment.Items.Should().ContainSingle(i => i.ProductId == 28.ToGuid().ToString());

        Test.Checkpoint("The warehouse cancels the shipment; its deferred failure reply resumes the saga, which voids payment and cancels the order.");

        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/cancel", new ShipmentCancelRequest { Reason = cancellationReason })
            .AssertOK()
            .Value!.StatusCode.Should().Be(ShipmentStatus.Cancelled);

        var expectedOrderReason = $"Shipment cancelled by the warehouse: {cancellationReason}";
        order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Cancelled,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.CancelReason.Should().Be(expectedOrderReason);

        var api = await Test.HttpMock("mock-host", "http").GetAdminApiAsync().ConfigureAwait(false);
        await Test.EventuallyAsync(_ => RequestReceivedAsync(api, $"/api/payments/authorizations/{authorizationId}/void"), received => received,
            timeout: TimeSpan.FromSeconds(30), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        (await RequestReceivedAsync(api, $"/api/payments/authorizations/{authorizationId}/capture").ConfigureAwait(false)).Should().BeFalse();

        await Test.EventuallyAsync(_ => IsStockReturnedAsync(basketId), returned => returned,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Checkpoint("The warehouse cancellation was propagated; payment was voided and stock returned.");
    }

    [Test]
    public async Task Orders_Checkout_PaymentDeclined_OrderCancelledAndStockReturned()
    {
        var basketId = CreateBasket("Dennis", "Declined");

        Test.Checkpoint("Decline this order's payment.");

        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { status = "declined", declineReason = "Insufficient funds" }).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("The Orders saga cancels the order and sends the 'stock.return' command to the Products warehouse; no shipment is requested.");

        var order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Cancelled,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.CancelReason.Should().Contain("Insufficient funds");
        order.PaymentAuthorizationId.Should().BeNull();

        await Test.EventuallyAsync(_ => IsStockReturnedAsync(basketId), returned => returned,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Http(_productsApi).Run(HttpMethod.Get, $"/api/shipments/{basketId}").AssertNotFound();

        Test.Checkpoint("The order was cancelled and the checkout reservation released or reversed.");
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
    private async Task<bool> IsStockReturnedAsync(string referenceId)
    {
        var movements = await TryGetAsync<Movement[]>(_productsApi, "/api/inventory/movements", $"referenceid eq '{referenceId}'").ConfigureAwait(false) ?? [];
        if (movements.Length > 0 && movements.All(m => m.StatusCode == MovementStatus.Canceled))
            return true;

        return (await TryGetAsync<Movement[]>(_productsApi, "/api/inventory/movements", $"referenceid eq '{referenceId}:return'").ConfigureAwait(false) ?? []).Length > 0;
    }

    /// <summary>
    /// Gets the value where found (200); returns <see langword="null"/> for a not-found response and fails on other unsuccessful responses.
    /// </summary>
    private async Task<T?> TryGetAsync<T>(string resourceName, string requestUri, string? query = null) where T : class
    {
        var assertor = await Test.Http<T>(resourceName).RunAsync(HttpMethod.Get, requestUri, r => { if (query is not null) r.WithQuery(query); }).ConfigureAwait(false);
        if (assertor.Response.StatusCode == HttpStatusCode.NotFound)
            return null;

        assertor.AssertOK();
        return assertor.Value;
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
