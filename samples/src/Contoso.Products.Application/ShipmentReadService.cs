namespace Contoso.Products.Application;

[ScopedService<IShipmentReadService>]
public class ShipmentReadService(IShipmentRepository repository) : IShipmentReadService
{
    private readonly IShipmentRepository _repository = repository.ThrowIfNull();

    /// <inheritdoc/>
    public Task<Shipment?> GetAsync(string id, CancellationToken ct = default) => _repository.GetAsync(id.ThrowIfNullOrEmpty(), ct);

    /// <inheritdoc/>
    public Task<ItemsResult<Shipment>> QueryAsync(QueryArgs? query, PagingArgs? paging, CancellationToken ct = default) => _repository.QueryAsync(query, paging, ct);
}
