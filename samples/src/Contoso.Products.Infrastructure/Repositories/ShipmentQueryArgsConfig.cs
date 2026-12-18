namespace Contoso.Products.Infrastructure.Repositories;

/// <summary>
/// Provides the <see cref="QueryArgs"/> configuration for <see cref="Contracts.Shipment"/>.
/// </summary>
public class ShipmentQueryArgsConfig : QueryArgsConfig<ShipmentQueryArgsConfig>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShipmentQueryArgsConfig"/> class.
    /// </summary>
    public ShipmentQueryArgsConfig()
    {
        // Configure the query arguments for filtering shipments; typically the warehouse queries the pending shipments.
        WithFilter(filter => filter
            .AddReferenceDataField<Contracts.ShipmentStatus>(nameof(Contracts.Shipment.Status), nameof(Persistence.Shipment.ShipmentStatusCode)));

        // Configure the query arguments for ordering shipments; oldest first so the warehouse works through the backlog in order.
        WithOrderBy(orderby => orderby
            .AddField(nameof(ChangeLog.CreatedOn), c => c.WithDefault())
            .AddField(nameof(Contracts.Shipment.Id), c => c.WithDefault().WithAlwaysInclude()));
    }
}
