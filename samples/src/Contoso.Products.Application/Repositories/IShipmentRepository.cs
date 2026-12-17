namespace Contoso.Products.Application.Repositories;

public interface IShipmentRepository
{
    /// <summary>
    /// Gets the shipment with the specified identifier.
    /// </summary>
    /// <param name="id">The shipment identifier.</param>
    /// <returns>The shipment where found; otherwise, <see langword="null"/>.</returns>
    Task<Contracts.Shipment?> GetAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Gets the shipment with the specified identifier, including its persisted deferred <see cref="EventReplyContext"/> (where any).
    /// </summary>
    /// <param name="id">The shipment identifier.</param>
    /// <returns>The shipment and reply context where found; otherwise, a <see langword="null"/> shipment.</returns>
    Task<(Contracts.Shipment? Shipment, EventReplyContext? ReplyContext)> GetWithReplyContextAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Creates the shipment, persisting the deferred <paramref name="replyContext"/> alongside.
    /// </summary>
    /// <param name="shipment">The shipment.</param>
    /// <param name="replyContext">The deferred <see cref="EventReplyContext"/>; <see langword="null"/> where no reply was requested.</param>
    /// <returns>The created shipment.</returns>
    Task<Contracts.Shipment> CreateAsync(Contracts.Shipment shipment, EventReplyContext? replyContext, CancellationToken ct = default);

    /// <summary>
    /// Updates the shipment, persisting the specified <paramref name="replyContext"/> (replacing any existing).
    /// </summary>
    /// <param name="shipment">The shipment.</param>
    /// <param name="replyContext">The deferred <see cref="EventReplyContext"/>.</param>
    /// <returns>The updated shipment.</returns>
    Task<Contracts.Shipment> UpdateAsync(Contracts.Shipment shipment, EventReplyContext? replyContext, CancellationToken ct = default);

    /// <summary>
    /// Queries the shipments.
    /// </summary>
    /// <param name="query">The <see cref="QueryArgs"/>.</param>
    /// <param name="paging">The <see cref="PagingArgs"/>.</param>
    /// <returns>The resulting shipments.</returns>
    Task<ItemsResult<Contracts.Shipment>> QueryAsync(QueryArgs? query, PagingArgs? paging, CancellationToken ct = default);
}
