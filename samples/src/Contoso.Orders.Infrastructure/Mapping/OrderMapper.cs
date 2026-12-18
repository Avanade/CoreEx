namespace Contoso.Orders.Infrastructure.Mapping;

public class OrderMapper : BiDirectionMapper<Contracts.Order, Persistence.Order, OrderMapper>
{
    protected override Persistence.Order OnMap(Contracts.Order source) => new()
    {
        Id = source.Id!,
        CustomerId = source.CustomerId!,
        StatusCode = source.Status?.Code!,
        ShippingAddress = source.ShippingAddress,
        Total = source.Total,
        PaymentAuthorizationId = source.PaymentAuthorizationId,
        TrackingNumber = source.TrackingNumber,
        CancelReason = source.CancelReason,
        Items = source.Items?.Select(i => MapItem(source.Id!, i)).ToList() ?? []
    };

    protected override Contracts.Order OnMap(Persistence.Order source) => new()
    {
        Id = source.Id,
        CustomerId = source.CustomerId,
        StatusCode = source.StatusCode,
        ShippingAddress = source.ShippingAddress,
        Total = source.Total,
        PaymentAuthorizationId = source.PaymentAuthorizationId,
        TrackingNumber = source.TrackingNumber,
        CancelReason = source.CancelReason,
        Items = source.Items?.Select(i => new Contracts.OrderItem
        {
            Id = i.Id,
            ProductId = i.ProductId,
            Sku = i.Sku,
            Text = i.Text,
            Quantity = i.Quantity,
            UnitOfMeasureCode = i.UnitOfMeasureCode,
            UnitPrice = i.UnitPrice,
            Total = i.Total
        }).ToList() ?? []
    };

    /// <summary>
    /// Maps the contract order item to the persistence order item.
    /// </summary>
    internal static Persistence.OrderItem MapItem(string orderId, Contracts.OrderItem item) => new()
    {
        Id = item.Id!,
        OrderId = orderId,
        ProductId = item.ProductId!,
        Sku = item.Sku,
        Text = item.Text,
        Quantity = item.Quantity,
        UnitOfMeasureCode = item.UnitOfMeasureCode,
        UnitPrice = item.UnitPrice,
        Total = item.Total
    };
}
