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

        Test.Checkpoint("Arrange: Mock this order's payment lifecycle as a stateful gateway scenario so each transition can be verified precisely.");

        var mock = Test.HttpMock("mock-host", "http");
        var payment = await mock.MockPaymentLifecycleAsync(basketId, authorizationId).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("Assert: The Orders saga places the order from 'basket.checkedout', authorizes the payment and requests the shipment from the Products warehouse (deferring its reply).");

        var shipment = await Test.EventuallyAsync(_ => TryGetAsync<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Shipment '{basketId}' was not found.");

        shipment.Items.Should().ContainSingle(i => i.ProductId == 28.ToGuid().ToString());

        var order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Authorized,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.PaymentAuthorizationId.Should().Be(authorizationId);

        Test.Checkpoint("Assert: Read the authorization from the gateway twice; a read must preserve the scenario state, otherwise the later capture (valid only from 'authorized') would not match.");

        (await GetPaymentStatusAsync(authorizationId).ConfigureAwait(false)).Should().Be(PaymentGatewayMock.Authorized);
        (await GetPaymentStatusAsync(authorizationId).ConfigureAwait(false)).Should().Be(PaymentGatewayMock.Authorized);
        (await payment.GetStateAsync().ConfigureAwait(false)).Should().Be(HttpMockState.Named(PaymentGatewayMock.Authorized));

        Test.Checkpoint("Act: The warehouse dispatches the shipment; the deferred reply is published via the Products outbox to the Orders queue and resumes the saga, which captures the payment.");

        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/dispatch", new ShipmentDispatchRequest { TrackingNumber = $"TRK-{basketId}" })
            .AssertOK();

        order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Dispatched,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.TrackingNumber.Should().Be($"TRK-{basketId}");

        await payment.WaitForStateAsync(PaymentGatewayMock.Captured, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        (await GetPaymentStatusAsync(authorizationId).ConfigureAwait(false)).Should().Be(PaymentGatewayMock.Captured);
        (await payment.GetStateAsync().ConfigureAwait(false)).Should().Be(HttpMockState.Named(PaymentGatewayMock.Captured));

        Test.Checkpoint("Assert: The order was dispatched and its payment captured without unmatched mock requests.");
        await mock.AssertNoUnmatchedRequestsAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Orders_Checkout_PaymentCaptureFails_OrderStaysDispatchedAndAlertPublished()
    {
        var basketId = CreateBasket("Ava", "CaptureFailed");
        var authorizationId = $"AUTH-{basketId}";
        var trackingNumber = $"TRK-{basketId}";

        Test.Checkpoint("Arrange: Approve this order's authorization but reject its capture.");

        // Plain stubs, not the lifecycle scenario: this test needs a capture that fails. The authorization matches on this order's reference (amount ignored).
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { id = authorizationId, status = "approved" }).ConfigureAwait(false);
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, $"/api/payments/authorizations/{authorizationId}/capture").WithAnyBody().Respond.WithAsync(HttpStatusCode.BadRequest).ConfigureAwait(false);

        CheckoutBasket(basketId);

        await Test.EventuallyAsync(_ => TryGetAsync<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Checkpoint("Act: Dispatch the shipment and observe the capture-failure alert published by Orders.");
        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/dispatch", new ShipmentDispatchRequest { TrackingNumber = trackingNumber })
            .AssertOK();

        await using var client = new ServiceBusClient(_serviceBusConnectionString, new ServiceBusClientOptions
        {
            RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(1) }
        });

        await Contoso.Customers.Test.Common.ServiceBus.ReceiveEventsAsync(client, [(basketId, "contoso.orders.order.paymentcapturefailed")]).ConfigureAwait(false);

        // The alert follows a real capture attempt that the gateway rejected; the order keeps its dispatched state rather than being cancelled.
        (await Test.HttpMock("mock-host", "http").ReceivedAsync(HttpMethod.Post, $"/api/payments/authorizations/{authorizationId}/capture").ConfigureAwait(false)).Should().BeTrue();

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

        Test.Checkpoint("Arrange: Mock this order's payment lifecycle as a stateful gateway scenario so the void can be verified precisely.");

        var mock = Test.HttpMock("mock-host", "http");
        var payment = await mock.MockPaymentLifecycleAsync(basketId, authorizationId).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("Arrange: Wait until the order is authorized and its warehouse shipment is pending.");

        var order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Authorized,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.PaymentAuthorizationId.Should().Be(authorizationId);

        var shipment = await Test.EventuallyAsync(_ => TryGetAsync<Shipment>(_productsApi, $"/api/shipments/{basketId}"), s => s?.StatusCode == ShipmentStatus.Pending,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Shipment '{basketId}' was not found.");

        shipment.Items.Should().ContainSingle(i => i.ProductId == 28.ToGuid().ToString());

        Test.Checkpoint("Act: The warehouse cancels the shipment; its deferred failure reply resumes the saga, which voids payment and cancels the order.");

        Test.Http<Shipment>(_productsApi)
            .Run(HttpMethod.Post, $"/api/shipments/{basketId}/cancel", new ShipmentCancelRequest { Reason = cancellationReason })
            .AssertOK()
            .Value!.StatusCode.Should().Be(ShipmentStatus.Cancelled);

        var expectedOrderReason = $"Shipment cancelled by the warehouse: {cancellationReason}";
        order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Cancelled,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.CancelReason.Should().Be(expectedOrderReason);

        await payment.WaitForStateAsync(PaymentGatewayMock.Voided, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        (await GetPaymentStatusAsync(authorizationId).ConfigureAwait(false)).Should().Be(PaymentGatewayMock.Voided);

        // A cancelled shipment must never be charged: no capture was attempted at all.
        (await mock.ReceivedAsync(HttpMethod.Post, $"/api/payments/authorizations/{authorizationId}/capture").ConfigureAwait(false)).Should().BeFalse();

        await Test.EventuallyAsync(_ => IsStockReturnedAsync(basketId), returned => returned,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Checkpoint("Assert: The warehouse cancellation voided payment and returned stock without unmatched mock requests.");
        await mock.AssertNoUnmatchedRequestsAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Orders_Checkout_PaymentDeclined_OrderCancelledAndStockReturned()
    {
        var basketId = CreateBasket("Dennis", "Declined");

        Test.Checkpoint("Arrange: Decline this order's payment.");

        // A plain stub, not the lifecycle scenario: a declined authorization returns no id, so there is no lifecycle to model.
        await Test.HttpMock("mock-host", "http").Request(HttpMethod.Post, "/api/payments/authorizations").WithJsonBody(new { reference = basketId, amount = 0m }, "amount").Respond.WithJsonAsync(new { status = "declined", declineReason = "Insufficient funds" }).ConfigureAwait(false);

        CheckoutBasket(basketId);

        Test.Checkpoint("Assert: The Orders saga cancels the order and sends the 'stock.return' command to the Products warehouse; no shipment is requested.");

        var order = await Test.EventuallyAsync(_ => TryGetAsync<Contoso.Orders.Contracts.Order>(_ordersApi, $"/api/orders/{basketId}"), o => o?.StatusCode == Contoso.Orders.Contracts.OrderStatus.Cancelled,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Order '{basketId}' was not found.");

        order.CancelReason.Should().Contain("Insufficient funds");
        order.PaymentAuthorizationId.Should().BeNull();

        await Test.EventuallyAsync(_ => IsStockReturnedAsync(basketId), returned => returned,
            timeout: TimeSpan.FromSeconds(60), interval: TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        Test.Http(_productsApi).Run(HttpMethod.Get, $"/api/shipments/{basketId}").AssertNotFound();

        Test.Checkpoint("Assert: The order was cancelled and the checkout reservation released or reversed.");
    }

    /// <summary>
    /// Creates a customer and a basket containing a stocked product, returning the basket (and therefore order) identifier.
    /// </summary>
    private string CreateBasket(string firstName, string lastName)
    {
        Test.Checkpoint("Arrange: Create a Customer and a Basket containing a stocked Product.");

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
        Test.Checkpoint("Act: Checkout the Basket.");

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
    /// Reads the authorization status from the stubbed payment gateway (a provider-side lookup that must not change the scenario state).
    /// </summary>
    private async Task<string?> GetPaymentStatusAsync(string authorizationId)
        => (await Test.Http<PaymentAuthorization>("mock-host", "http").RunAsync(HttpMethod.Get, $"/api/payments/authorizations/{authorizationId}").ConfigureAwait(false)).AssertOK().Value?.Status;

    /// <summary>
    /// Represents the stubbed payment gateway authorization read model.
    /// </summary>
    private sealed class PaymentAuthorization
    {
        /// <summary>
        /// Gets or sets the authorization identifier.
        /// </summary>
        public string? Id { get; set; }

        /// <summary>
        /// Gets or sets the lifecycle status.
        /// </summary>
        public string? Status { get; set; }
    }
}
