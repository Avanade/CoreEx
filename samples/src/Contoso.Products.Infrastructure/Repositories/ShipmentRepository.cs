namespace Contoso.Products.Infrastructure.Repositories;

[ScopedService<IShipmentRepository>]
public class ShipmentRepository(ProductsEfDb ef) : IShipmentRepository
{
    private readonly ProductsEfDb _ef = ef.ThrowIfNull();

    /// <inheritdoc/>
    public async Task<Contracts.Shipment?> GetAsync(string id, CancellationToken ct = default) => (await GetWithReplyContextAsync(id, ct).ConfigureAwait(false)).Shipment;

    /// <inheritdoc/>
    public async Task<(Contracts.Shipment? Shipment, EventReplyContext? ReplyContext)> GetWithReplyContextAsync(string id, CancellationToken ct = default)
    {
        var model = await _ef.Shipments.GetAsync(id, ct).ConfigureAwait(false);
        return model is null ? (null, null) : (ShipmentMapper.From.Map(model), model.ReplyContext);
    }

    /// <inheritdoc/>
    public async Task<Contracts.Shipment> CreateAsync(Contracts.Shipment shipment, EventReplyContext? replyContext, CancellationToken ct = default)
    {
        var model = ShipmentMapper.To.Map(shipment.ThrowIfNull());
        model.ReplyContext = replyContext;
        var dr = await _ef.Shipments.CreateAsync(model, ct).ConfigureAwait(false);
        return ShipmentMapper.From.Map(dr.Value);
    }

    /// <inheritdoc/>
    public async Task<Contracts.Shipment> UpdateAsync(Contracts.Shipment shipment, EventReplyContext? replyContext, CancellationToken ct = default)
    {
        var model = ShipmentMapper.To.Map(shipment.ThrowIfNull());
        model.ReplyContext = replyContext;
        var dr = await _ef.Shipments.UpdateAsync(model, ct).ConfigureAwait(false);
        return ShipmentMapper.From.Map(dr.Value);
    }

    /// <inheritdoc/>
    public async Task<ItemsResult<Contracts.Shipment>> QueryAsync(QueryArgs? query, PagingArgs? paging, CancellationToken ct = default)
    {
        var parsed = ShipmentQueryArgsConfig.Default.Parse(query).ThrowOnError();
        return await _ef.Shipments.Query().Where(parsed).OrderBy(parsed).ToMappedItemsResultAsync(s => ShipmentMapper.From.Map(s), paging, cancellationToken: ct).ConfigureAwait(false);
    }
}
