namespace Contoso.Products.Application;

[ScopedService<IMovementService>]
public class MovementService(IUnitOfWork unitOfWork, IProductRepository productRepository, IMovementRepository movementRepository) : IMovementService
{
    private readonly IUnitOfWork _unitOfWork = unitOfWork.ThrowIfNull();
    private readonly IProductRepository _productRepository = productRepository.ThrowIfNull();
    private readonly IMovementRepository _movementRepository = movementRepository.ThrowIfNull();

    /// <inheritdoc/>
    public async Task<List<Movement>> CreateReservationAsync(MovementRequest request, CancellationToken ct = default)
    {
        // Validate the request
        var vr = await new MovementRequestValidator(productRepository).ValidateAsync(request, ct).ConfigureAwait(false);
        vr.ThrowOnError();

        // Build up the list of movements to create for the reservation.
        var movements = new List<Movement>();
        foreach (var product in request.Products!.Where(kv => kv.Value.Quantity > 0))
        {
            movements.Add(new Movement
            {
                ReferenceId = request.Id,
                Kind = MovementKind.Issue,
                Status = MovementStatus.Pending,
                ProductId = product.Key,
                Quantity = product.Value.Quantity * -1,
                UnitOfMeasure = product.Value.UnitOfMeasure
            });
        }

        // Exit early if there are no movements to create (e.g. all products had a quantity of 0).
        if (movements.Count == 0)
            return movements;

        // Adjust the inventory levels, create the reservations, and emit the events in a unit-of-work transaction.
        await _unitOfWork.TransactionAsync(async tct =>
        {
            // Adjust inventory levels and persist movements.
            movements = await _movementRepository.CreateAsync(movements, tct).ConfigureAwait(false);

            // Emit events for the movements that were created.
            _unitOfWork.Events.Add(EventData.CreateEventsWith(movements, nameof(MovementStatus.Pending), ConfigureEvent));
        }, ct).ConfigureAwait(false);

        return movements;
    }

    /// <inheritdoc/>
    public Task<List<Movement>> ConfirmReservationAsync(string referenceId, CancellationToken ct = default) => _unitOfWork.TransactionAsync(async tct =>
    {
        // Confirm all movements for the specified reservation.
        var movements = await _movementRepository.ConfirmAsync(referenceId, tct).ConfigureAwait(false);
        if (movements.Count == 0)
            throw new NotFoundException().WithKey(referenceId).WithErrorCode("pending-reservation-not-found");

        // Emit events for the movements that were confirmed.
        _unitOfWork.Events.Add(EventData.CreateEventsWith(movements, nameof(MovementStatus.Confirmed), ConfigureEvent));

        return movements;
    }, ct);

    /// <inheritdoc/>
    public Task<List<Movement>> CancelReservationAsync(string referenceId, CancellationToken ct = default) => _unitOfWork.TransactionAsync(async tct =>
    {
        // Cancel all movements for the specified reservation.
        var movements = await _movementRepository.CancelAsync(referenceId, tct).ConfigureAwait(false);
        if (movements.Count == 0)
            throw new NotFoundException().WithKey(referenceId).WithErrorCode("pending-reservation-not-found");

        // Emit events for the movements that were canceled.
        _unitOfWork.Events.Add(EventData.CreateEventsWith(movements, nameof(MovementStatus.Canceled), ConfigureEvent));

        return movements;
    }, ct);

    /// <inheritdoc/>
    public async Task<List<Movement>> AdjustAsync(MovementRequest request, CancellationToken ct = default)
    {
        // Validate the request
        var vr = await new MovementRequestValidator(productRepository).ValidateAsync(request, ct).ConfigureAwait(false);
        vr.ThrowOnError();

        // Build up the list of movements to create for the reservation.
        var movements = new List<Movement>();
        foreach (var product in request.Products!.Where(kv => kv.Value.Quantity > 0))
        {
            movements.Add(new Movement
            {
                ReferenceId = request.Id,
                Kind = MovementKind.Adjust,
                Status = MovementStatus.Confirmed,
                ProductId = product.Key,
                Quantity = product.Value.Quantity,
                UnitOfMeasure = product.Value.UnitOfMeasure
            });
        }

        // Exit early if there are no movements to create (e.g. all products had a quantity of 0).
        if (movements.Count == 0)
            return movements;

        // Adjust the inventory levels, and emit the events in a unit-of-work transaction.
        await _unitOfWork.TransactionAsync(async tct =>
        {
            // Adjust inventory levels and persist movements.
            movements = await _movementRepository.CreateAsync(movements, tct).ConfigureAwait(false);

            // Emit events for the movements that were created.
            _unitOfWork.Events.Add(EventData.CreateEventsWith(movements, nameof(MovementStatus.Confirmed), ConfigureEvent));
        }, ct).ConfigureAwait(false);

        return movements;
    }

    /// <inheritdoc/>
    public Task<List<Movement>> ReturnStockAsync(string referenceId, CancellationToken ct = default) => _unitOfWork.TransactionAsync(async tct =>
    {
        // A still-pending reservation (its confirmation command not yet processed) is cancelled, which returns the stock; the late confirmation then finds nothing to confirm and completes.
        var movements = await _movementRepository.CancelAsync(referenceId.ThrowIfNullOrEmpty(), tct).ConfigureAwait(false);
        if (movements.Count > 0)
        {
            _unitOfWork.Events.Add(EventData.CreateEventsWith(movements, nameof(MovementStatus.Canceled), ConfigureEvent));
            return movements;
        }

        // Idempotent: where the stock has already been returned there is nothing further to do.
        var returnReferenceId = IMovementService.GetReturnReferenceId(referenceId);
        if ((await _movementRepository.GetAsync(returnReferenceId, tct).ConfigureAwait(false)).Length > 0)
            return [];

        // Reverse the confirmed issues with receipt movements.
        var issued = await _movementRepository.GetAsync(referenceId, tct).ConfigureAwait(false);
        movements = [.. issued.Where(m => m.KindCode == MovementKind.Issue && m.StatusCode == MovementStatus.Confirmed).Select(m => new Movement
        {
            ReferenceId = returnReferenceId,
            Kind = MovementKind.Receive,
            Status = MovementStatus.Confirmed,
            ProductId = m.ProductId,
            Quantity = -m.Quantity,
            UnitOfMeasure = m.UnitOfMeasure
        })];

        if (movements.Count == 0)
            return movements;

        movements = await _movementRepository.CreateAsync(movements, tct).ConfigureAwait(false);
        _unitOfWork.Events.Add(EventData.CreateEventsWith(movements, nameof(MovementStatus.Confirmed), ConfigureEvent));
        return movements;
    }, ct);

    /// <summary>
    /// Configure the event name for the specified movement and event data. This is used to emit different events for issue, receive, and adjust movements, which can be useful for event subscribers that want to handle them differently.
    /// </summary>
    private static void ConfigureEvent(Movement m, EventData ed)
    {
        var extra = m.Kind!.Code switch
        {
            MovementKind.Issue => nameof(MovementKind.Issue),
            MovementKind.Receive => nameof(MovementKind.Receive),
            _ => nameof(MovementKind.Adjust)
        };

        ed.Entity += $".{extra}";
        ed.WithPartitionKey(m.ProductId);   // Partition events by product identifier to ensure ordering of events for the same product.
    }
}