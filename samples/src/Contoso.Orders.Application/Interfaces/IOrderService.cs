namespace Contoso.Orders.Application.Interfaces;

/// <summary>
/// Provides the order placement operations: placement from a checked-out basket, and the start of the order process saga that fulfils it (see <see cref="IOrderFulfilmentService"/>).
/// </summary>
public interface IOrderService
{
    /// <summary>
    /// Gets the order.
    /// </summary>
    Task<Order?> GetAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Places the order from the checked-out <paramref name="basket"/> (the order identifier is the basket identifier); idempotent where already placed.
    /// </summary>
    Task<Order> PlaceAsync(Basket basket, CancellationToken ct = default);

    /// <summary>
    /// Starts the order process saga (see <see cref="Adapters.Processing.IOrderProcessAdapter"/>); ignored where the order no longer exists or is no longer placed.
    /// </summary>
    Task ProcessAsync(string id, CancellationToken ct = default);
}
