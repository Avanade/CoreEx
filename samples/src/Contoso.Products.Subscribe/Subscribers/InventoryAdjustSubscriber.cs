namespace Contoso.Products.Subscribe.Subscribers;

/// <summary>
/// Processes the tracked <c>inventory.adjust</c> command published by the Products API <c>POST /api/inventory/adjust/async</c> endpoint.
/// </summary>
/// <remarks>The <see cref="CoreEx.Database.Operations.DatabaseOperationSubscriberBehavior"/> (registered on the command receiver) claims the operation and runs this handler inside the outermost unit-of-work transaction;
/// the <see cref="IMovementService.AdjustAsync"/> business changes, its outbox events and the operation completion (including the result data) therefore commit or roll back together.
/// This command is only ever published as a tracked operation; an untracked command is dead-lettered before any work is performed (otherwise the adjustment would commit and only then fail when setting the result data).</remarks>
[ScopedService, Subscribe("contoso.products.inventory.adjust.v1")]
public class InventoryAdjustSubscriber(IMovementService service) : SubscribedBase<MovementRequest>
{
    private readonly IMovementService _service = service.ThrowIfNull();

    /// <inheritdoc/>
    protected async override Task<Result> OnReceiveAsync(MovementRequest value, EventData @event, EventSubscriberArgs args, CancellationToken cancellationToken = default)
    {
        // Ensure that the operation is tracked; otherwise, the command was dead-lettered before any work was performed.
        args.EnsureTrackedOperation();

        // Perform the business changes.
        var movements = await _service.AdjustAsync(value, cancellationToken).ConfigureAwait(false);

        // Set the operation result data to the movements that were created.
        return args.SetOperationResultData(movements);
    }
}
