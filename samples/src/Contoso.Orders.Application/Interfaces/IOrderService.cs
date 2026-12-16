namespace Contoso.Orders.Application.Interfaces;

public interface IOrderService
{
    Task<Contracts.Order?> GetAsync(string id, CancellationToken ct = default);

    Task<Contracts.Order> CreateAsync(Contracts.Order order, CancellationToken ct = default);

    Task<Contracts.Order> UpdateAsync(Contracts.Order order, CancellationToken ct = default);

    Task DeleteAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Submits the pending order for processing; idempotent where already submitted.
    /// </summary>
    Task<Contracts.Order> SubmitAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Starts processing the submitted order (see <see cref="Adapters.Processing.IOrderProcessAdapter"/>); ignored where the order no longer exists or is no longer submitted.
    /// </summary>
    Task ProcessAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Confirms the submitted order; idempotent where already confirmed.
    /// </summary>
    Task<Contracts.Order> ConfirmAsync(string id, CancellationToken ct = default);
}
