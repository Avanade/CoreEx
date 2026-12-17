namespace Contoso.Orders.Application;

[ScopedService<IOrderService>]
public class OrderService(IUnitOfWork unitOfWork, IOrderRepository repository, IOrderProcessAdapter processAdapter) : IOrderService
{
    private readonly IUnitOfWork _unitOfWork = unitOfWork.ThrowIfNull();
    private readonly IOrderRepository _repository = repository.ThrowIfNull();
    private readonly IOrderProcessAdapter _processAdapter = processAdapter.ThrowIfNull();

    public Task<Order?> GetAsync(string id, CancellationToken ct = default) => _repository.GetAsync(id, ct);

    public async Task<Order> CreateAsync(Order order, CancellationToken ct = default)
    {
        order.ThrowIfNull();

        // The status is server-managed; a new order is always pending.
        order.StatusCode = OrderStatus.Pending;
        await OrderValidator.Default.ValidateAndThrowAsync(order, ct).ConfigureAwait(false);

        await IdentifierGenerator.Current.AssignIdentifierAsync(order).ConfigureAwait(false);

        return await _unitOfWork.TransactionAsync(async tct =>
        {
            var dr = await _repository.CreateAsync(order, tct).ConfigureAwait(false);
            return dr.WhereMutated(v => _unitOfWork.Events.Add(EventData.CreateEventWith(v, EventAction.Created)));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Order> UpdateAsync(Order order, CancellationToken ct = default)
    {
        order.ThrowIfNull();
        order.Id.ThrowIfNullOrEmpty();

        var current = await _repository.GetAsync(order.Id, ct).ConfigureAwait(false);
        NotFoundException.ThrowIfDefault(current);
        if (current.StatusCode != OrderStatus.Pending)
            throw new BusinessException("Order cannot be updated as it is no longer pending.");

        // The status is server-managed (changed only by the order lifecycle operations); retain the current value.
        order.StatusCode = current.StatusCode;
        await OrderValidator.Default.ValidateAndThrowAsync(order, ct).ConfigureAwait(false);

        return await _unitOfWork.TransactionAsync(async tct =>
        {
            var dr = await _repository.UpdateAsync(order, tct).ConfigureAwait(false);
            return dr.WhereMutated(v => _unitOfWork.Events.Add(EventData.CreateEventWith(v, EventAction.Updated)));
        }, ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        var order = await _repository.GetAsync(id, ct).ConfigureAwait(false);
        if (order is null)
            return;

        if (order.StatusCode != OrderStatus.Pending)
            throw new BusinessException("Order cannot be deleted as it is no longer pending.");

        await _unitOfWork.TransactionAsync(async tct =>
        {
            var dr = await _repository.DeleteAsync(id, tct).ConfigureAwait(false);
            dr.WhereMutated(() => _unitOfWork.Events.Add(EventData.CreateEvent<Order>(EventAction.Deleted).WithKey(id)));
        }, ct).ConfigureAwait(false);
    }

    public async Task<Order> SubmitAsync(string id, CancellationToken ct = default)
    {
        var order = await _repository.GetAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        NotFoundException.ThrowIfDefault(order);

        if (order.StatusCode == OrderStatus.Submitted)
            return order;

        if (order.StatusCode != OrderStatus.Pending)
            throw new BusinessException("Order cannot be submitted as it is not pending.");

        order.StatusCode = OrderStatus.Submitted;

        // The status change, the 'submitted' event (for other domains) and the self-addressed 'process' command (which starts the orchestration) commit atomically via the outbox.
        return await _unitOfWork.TransactionAsync(async tct =>
        {
            var dr = await _repository.UpdateAsync(order, tct).ConfigureAwait(false);
            return dr.WhereMutated(v =>
            {
                _unitOfWork.Events.Add(EventData.CreateEventWith(v, "Submitted"));
                _unitOfWork.Events.Add(EventData.CreateCommand("orders", "order", "process").WithKey(id));
            });
        }, ct).ConfigureAwait(false);
    }

    public async Task ProcessAsync(string id, CancellationToken ct = default)
    {
        // A redelivered or late command for an order that no longer exists, or has progressed beyond submitted, is ignored.
        var order = await _repository.GetAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        if (order?.StatusCode != OrderStatus.Submitted)
            return;

        await _processAdapter.StartAsync(id, ct).ConfigureAwait(false);
    }

    public async Task<Order> ConfirmAsync(string id, CancellationToken ct = default)
    {
        var order = await _repository.GetAsync(id.ThrowIfNullOrEmpty(), ct).ConfigureAwait(false);
        NotFoundException.ThrowIfDefault(order);

        if (order.StatusCode == OrderStatus.Confirmed)
            return order;

        if (order.StatusCode != OrderStatus.Submitted)
            throw new BusinessException("Order cannot be confirmed as it is not submitted.");

        order.StatusCode = OrderStatus.Confirmed;

        return await _unitOfWork.TransactionAsync(async tct =>
        {
            var dr = await _repository.UpdateAsync(order, tct).ConfigureAwait(false);
            return dr.WhereMutated(v => _unitOfWork.Events.Add(EventData.CreateEventWith(v, "Confirmed")));
        }, ct).ConfigureAwait(false);
    }
}
