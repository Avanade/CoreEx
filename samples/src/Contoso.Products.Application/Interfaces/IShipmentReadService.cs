namespace Contoso.Products.Application.Interfaces;

public interface IShipmentReadService
{
    /// <summary>
    /// Gets the shipment with the specified identifier.
    /// </summary>
    /// <param name="id">The shipment identifier.</param>
    /// <returns>The <see cref="Shipment"/> where found; otherwise, <see langword="null"/>.</returns>
    Task<Shipment?> GetAsync(string id, CancellationToken ct = default);

    /// <summary>
    /// Queries the shipments; for example, those pending dispatch.
    /// </summary>
    /// <param name="query">The <see cref="QueryArgs"/>.</param>
    /// <param name="paging">The <see cref="PagingArgs"/>.</param>
    /// <returns>The resulting shipments.</returns>
    Task<ItemsResult<Shipment>> QueryAsync(QueryArgs? query, PagingArgs? paging, CancellationToken ct = default);
}
