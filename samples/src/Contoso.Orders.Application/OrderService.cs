namespace Contoso.Orders.Application;

[ScopedService<IOrderService>]
public class OrderService(IUnitOfWork unitOfWork, IOrderRepository repository, IOrderProcessAdapter processAdapter) : IOrderService
{
    private readonly IUnitOfWork _unitOfWork = unitOfWork.ThrowIfNull();
    private readonly IOrderRepository _repository = repository.ThrowIfNull();
    private readonly IOrderProcessAdapter _processAdapter = processAdapter.ThrowIfNull();

    /// <inheritdoc/>
    public Task<Order?> GetAsync(string id, CancellationToken ct = default) => _repository.GetAsync(id, ct);

    /// <inheritdoc/>
    public async Task<Order> PlaceAsync(Basket basket, CancellationToken ct = default)
    {
        await BasketValidator.Default.ValidateAndThrowAsync(basket.ThrowIfNull(), ct).ConfigureAwait(false);

        // A redelivered (duplicate) checked-out event is a no-op; the order identity is the basket identity.
        var existing = await _repository.GetAsync(basket.Id!, ct).ConfigureAwait(false);
        if (existing is not null)
            return existing;

        var order = new Order
        {
            Id = basket.Id,
            CustomerId = basket.CustomerId,
            StatusCode = OrderStatus.Placed,
            ShippingAddress = basket.ShippingAddress,
            Total = basket.Pricing!.Total,
            Items = [.. basket.Items!.Select(i => new OrderItem { Id = i.Id, ProductId = i.ProductId, Sku = i.Sku, Text = i.Text, Quantity = i.Quantity, UnitOfMeasureCode = i.UnitOfMeasureCode, UnitPrice = i.UnitPrice, Total = i.Total })]
        };

        // The order, the 'placed' event (for other domains) and the self-addressed 'process' command (which starts the saga) commit atomically via the outbox.
        return await _unitOfWork.TransactionAsync(async tct =>
        {
            var dr = await _repository.CreateAsync(order, tct).ConfigureAwait(false);
            return dr.WhereMutated(v =>
            {
                _unitOfWork.Events.Add(EventData.CreateEventWith(v, "Placed"));
                _unitOfWork.Events.Add(EventData.CreateCommand("orders", "order", "process").WithKey(v.Id!));
            });
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task ProcessAsync(string id, CancellationToken ct = default)
    {
        // A redelivered or late command for an order that no longer exists, or has progressed beyond placed, is ignored.
        var order = await _repository.GetAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        if (order?.StatusCode != OrderStatus.Placed)
            return;

        await _processAdapter.StartAsync(id, ct).ConfigureAwait(false);
    }
}
